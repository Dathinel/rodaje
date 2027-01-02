using Dathinel.Sala;
using System.Text;
using System.Text.Json;
using Rodaje.App.Services.Crashes;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Collab;

public sealed partial class CollabEngine
{
    private CollabJournal? _journal;
    private JournalState? _restore;
    private readonly HashSet<string> _accepted = new(StringComparer.Ordinal);
    private readonly Queue<string> _acceptedOrder = new();
    private readonly List<JournalEntry> _branch = [];
    private readonly List<JournalEntry> _separated = [];
    private readonly HashSet<string> _sendingSeparated = new(StringComparer.Ordinal);
    private readonly HashSet<string> _resendSeparated = new(StringComparer.Ordinal);
    private readonly List<string> _recoveryHosts = [];
    internal const int MaxSeparatedPerAuthor = 256;
    internal const int MaxSeparatedBytes = 64 * 1024 * 1024;
    // Con los separados (la mitad del registro como mucho) deja sitio a los pendientes y a los que no entraron.
    internal const int MaxBranch = CollabJournal.MaxEntries / 4;
    internal const int MaxLiveTrail = 1024;
    // Bajo _m. Los estados por los que pasó lo vivo en esta sala (sus huellas), para reconocer tras un cierre inesperado un archivo guardado antes.
    private readonly Queue<string> _liveTrail = new();
    private string? _liveTrailLast;
    private long _separatedBytes;
    // Bajo _m. Durante la separación se soltó algún paso propio confirmado por el tope de _branch.
    private bool _branchTrimmed;
    private long? _separation;
    private bool _superseded;
    private int _recovering;
    private bool _persistenceFailed;
    private bool _journalBlocked;
    private bool _recoveryReady;
    private bool _persistRetryScheduled;
    // Bajo _m. Acuses de lo recibido que aún no está en disco: los manda el reintento que consigue guardarlo.
    private readonly HashSet<(string Type, string Id, string To)> _owedAcks = [];
    // Bajo _m. Un guardado fallido dejó entregas sin mandar.
    private bool _deliveriesHeld;

    public UnsettledChanges Unsettled { get; } = new();
    public event Action? UnsettledChanged;

    /// <summary>Solo para las pruebas: si no es nulo, sustituye el guardado del registro en <see cref="Persist"/>.</summary>
    internal Func<JournalState, bool>? SaveJournal { get; set; }

    /// <summary>Permite retener o perder un envío de recuperación en las pruebas del transporte.</summary>
    internal Func<JsonElement, string, CancellationToken, Task>? SendRecoveryForTests { get; set; }

    /// <summary>Las pruebas pueden adelantar las esperas de un fallo de disco prolongado.</summary>
    internal Func<int, CancellationToken, Task> WaitForJournalRetry { get; set; } = Task.Delay;

    // Bajo _m. Los pendientes nunca se recortan para cumplir el tope: se deja de enviar si no caben.
    private bool Persist()
    {
        if (_journalBlocked) return false;
        if (_journal is null && SaveJournal is null) return true;
        List<JournalEntry> entries = [.. _pending.Where(p => !p.Confirmed).Select(p => new JournalEntry("pending", p.Patch)),
            .. Unsettled.Items.Select(i => new JournalEntry("unsettled", i.Patch, Reason: i.Reason)),
            .. _branch.Where(e => e.Patch.Author == _room.State.MyKey), .. _separated];
        // Lo vivo tal como queda tras este paso (lo confirmado con lo propio sin respuesta encima), sin esperar a la interfaz.
        SharedState confirmed = SharedState.Capture(_mirror);
        string? liveHash = _baseline is null ? null : Projected(confirmed).Hash;
        if (liveHash is not null && liveHash != _liveTrailLast && Volatile.Read(ref _disposed) == 0)
        {
            _liveTrail.Enqueue(_liveTrailLast = liveHash);
            if (_liveTrail.Count > MaxLiveTrail) _liveTrail.Dequeue();
        }
        JournalState state = new(_seq, ProjectWire.ToJson(confirmed, _mirrorVersions), _separation, _acceptedOrder.ToArray(), entries, _recoveryHosts, liveHash, _liveTrail.ToArray());
        bool saved = SaveJournal?.Invoke(state) ?? _journal!.Save(state);
        if (!saved && !_persistenceFailed)
            _ = _ui(() => _notice("No se pudo guardar el registro de la sala. Los cambios pendientes se enviarán cuando se pueda guardar. Conserva el proyecto abierto y comprueba el espacio y los permisos de su carpeta.", true));
        // La escritura puede recuperarse por el temporizador, por otro cambio o al volver la conexión. En cualquiera de
        // esos casos vuelven a salir todos los pasos retenidos, sin depender de que alguien haga otra edición.
        if (saved && _persistenceFailed && Volatile.Read(ref _disposed) == 0)
            _outbox.Writer.TryWrite(true);
        _persistenceFailed = !saved;
        if (!saved && !_persistRetryScheduled && Volatile.Read(ref _disposed) == 0)
        {
            _persistRetryScheduled = true;
            UiTask.Run(RetryPersistAsync());
        }
        return saved;
    }

    // Bajo _m. Lo confirmado con los pasos propios sin respuesta encima: lo vivo en cuanto la interfaz se pone al día.
    private SharedState Projected(SharedState? confirmed = null)
    {
        if (!_pending.Any(p => !p.Confirmed)) return confirmed ?? SharedState.Capture(_mirror);
        Project target = _mirror.Clone();
        ElementVersions versions = _mirrorVersions.Clone();
        foreach (Pending p in _pending)
            if (!p.Confirmed) _ = PatchApply.TryApply(target, versions, p.Patch);
        return SharedState.Capture(target);
    }

    // Un guardado que falló se reintenta solo con pausas crecientes: Windows retiene el archivo un instante (antivirus,
    // índice de búsqueda) y sin reintento el cambio quedaba solo en memoria hasta que otro disparo volviera a guardar.
    private async Task RetryPersistAsync()
    {
        try
        {
            CancellationToken stop = _stopToken;
            // El límite es para la pausa. Si el disco tarda más en recuperarse, no se abandona el lote.
            for (int wait = 250; ; wait = Math.Min(8000, wait * 2))
            {
                await WaitForJournalRetry(wait, stop).ConfigureAwait(false);
                (string Type, string Id, string To)[] owed;
                bool held;
                lock (_m)
                {
                    // Un cambio posterior pudo guardarlo ya. Se libera el turno bajo el mismo candado para que un
                    // fallo inmediatamente posterior pueda programar su propio reintento.
                    if (_persistenceFailed && !_journalBlocked && Volatile.Read(ref _disposed) == 0 && !Persist()) continue;
                    _persistRetryScheduled = false;
                    if (_persistenceFailed || Volatile.Read(ref _disposed) != 0) return;
                    owed = [.. _owedAcks];
                    _owedAcks.Clear();
                    held = _deliveriesHeld;
                }
                // Lo que se calló por el fallo sale ahora. Antes esperaba a la siguiente reconexión: quien mandó un cambio
                // separado lo conservaba sin acuse y el autor no lo recibía.
                if (held) UiTask.Run(SendSeparatedAsync());
                foreach ((string type, string id, string to) in owed)
                {
                    await SendRecoveryControlAsync(type, id, to).ConfigureAwait(false);
                    // Sala admite 20 mensajes por segundo de un invitado y echa a quien insiste: una ráfaga no sale de golpe.
                    if (!_room.State.IsHost) await Task.Delay(60, stop).ConfigureAwait(false);
                }
                return;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // El motor se cerró durante la espera.
        }
    }

    private void RememberAccepted(string id)
    {
        if (!_accepted.Add(id)) return;
        _acceptedOrder.Enqueue(id);
        if (_acceptedOrder.Count > 8192) _accepted.Remove(_acceptedOrder.Dequeue());
    }

    private void RestoreJournal()
    {
        lock (_m)
        {
            JournalState? saved = _restore;
            _restore = null;
            if (saved is not null)
            {
                foreach (string host in saved.RecoveryHosts ?? []) RememberRecoveryHost(host);
                ProjectParseResult snapshot = ProjectWire.TryParse(saved.Snapshot);
                if (snapshot.Project?.Id != _mirror.Id)
                {
                    _notice("El registro pertenece a otro proyecto. Conserva una copia del proyecto anterior y usa otra carpeta para esta sala antes de enviar cambios.", true);
                    _journalBlocked = true;
                    return;
                }
                // El registro es de esta misma copia: lo que guardó como confirmado ya está dentro de lo confirmado de ahora.
                bool sameCopy = (_room.State.IsHost || saved.Seq == _seq) && SharedState.Capture(snapshot.Project!).Hash == SharedState.Capture(_mirror).Hash;
                if (sameCopy)
                    foreach (string id in saved.Accepted) RememberAccepted(id);
                _separation = saved.Separation is { } separation ? Math.Min(separation, _seq) : null;
                foreach (JournalEntry entry in saved.Entries)
                {
                    if (entry.Kind == "separated")
                    {
                        AddSeparated(entry.Patch);
                        continue;
                    }
                    Patch patch = entry.Patch with { Author = _room.State.MyKey };
                    if (entry.Kind == "unsettled") Unsettled.Add(patch, entry.Reason);
                    else if (entry.Kind == "branch")
                    {
                        // En la misma copia, que el elemento se haya vuelto a editar no significa que el paso se perdiera.
                        if (!sameCopy && !IsReflected(patch))
                            Unsettled.Add(patch, "Este cambio quedó confirmado en otra copia de la sala y no está en la copia actual. Puedes conservarlo como uno nuevo o descartarlo.");
                        else _branch.Add(entry with { Patch = patch, Seq = Math.Min(entry.Seq, _seq) });
                    }
                    else if (!_accepted.Contains(patch.Id))
                    {
                        if (IsReflected(patch)) { RememberAccepted(patch.Id); continue; }
                        SharedState before = SharedState.Capture(_live);
                        PatchResult result = PatchApply.TryApply(_live, _liveVersions, patch);
                        if (!result.IsAccepted)
                        {
                            Unsettled.Add(patch, "La sala cambió mientras estabas fuera. Puedes conservar este cambio como uno nuevo o descartarlo.");
                            continue;
                        }
                        Pending pending = new(patch, before, SharedState.Capture(_live), patch.Description, false, false)
                        { Keys = PatchReservations.Required(patch, before) };
                        _pending.Add(pending);
                    }
                }
                _baseline = SharedState.Capture(_live);
                _liveChanged();
                UnsettledChanged?.Invoke();
            }
            if (Persist() && _pending.Count > 0) _outbox.Writer.TryWrite(true);
            _recoveryReady = true;
        }
        OnRoomChanged(_room.State);
    }

    private bool IsReflected(Patch patch)
    {
        SharedState confirmed = SharedState.Capture(_mirror);
        if (patch.Ops.Count == 0) return false;
        foreach (PatchOp op in patch.Ops)
        {
            if (_mirrorVersions.Get(op.Key) <= op.BaseVersion) return false;
            bool exists = confirmed.Elements.TryGetValue(op.Key, out ElementState? element);
            if (op.IsDelete)
            {
                if (exists) return false;
            }
            else if (element is null || element.Parent != op.Parent || element.Content != op.Content) return false;
        }
        return patch.Orders.All(o => confirmed.Orders.TryGetValue(o.Container, out IReadOnlyList<string>? ids) && ids.SequenceEqual(o.Ids));
    }

    private void OnRoomChanged(RoomState state)
    {
        if (state.Phase is not (RoomPhase.Hosting or RoomPhase.Connected)) return;
        bool roleChanged;
        lock (_m)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            roleChanged = _historyRole != state.MyRole;
            _historyRole = state.MyRole;
            string? host = state.Members.FirstOrDefault(m => m.IsHost)?.Key;
            if (host is not null && RememberRecoveryHost(host) && _recoveryReady) Persist();
            // Sala conserva y reenvía las cargas que ya tienen id de transporte. Solo salen aquí las aún no enviadas.
            if (_pending.Any(p => !p.Confirmed && !p.Attempted)) _outbox.Writer.TryWrite(true);
        }
        if (roleChanged) _ = _ui(() => HistoryStateChanged?.Invoke());
        UiTask.Run(SendSeparatedAsync());
        if (!state.IsHost && _recoveryReady) UiTask.Run(SendRecoveryControlAsync("cambios-separados-listo", null, _room.HostKey));
    }

    private bool RememberRecoveryHost(string key)
    {
        if (_recoveryHosts.Contains(key)) return false;
        _recoveryHosts.Add(key);
        if (_recoveryHosts.Count > 16) _recoveryHosts.RemoveAt(0);
        return true;
    }

    internal void OnConnectionLost()
    {
        lock (_m)
        {
            // Se conserva el primer corte: ante Superada se ofrece recuperar de más antes que perder cambios.
            _separation ??= _seq;
            Persist();
        }
    }

    internal async Task HandleSupersededAsync()
    {
        List<JournalEntry> branch;
        lock (_m)
        {
            _superseded = true;
            branch = [.. _branch.Where(e => e.Seq > (_separation ?? _seq))];
            if (_branchTrimmed)
                _ = _ui(() => _notice("Durante el corte se confirmaron más cambios tuyos de los que se guardan. Los más antiguos no están en «Cambios que no entraron». Conserva una copia del proyecto anterior para recuperarlos.", true));
            foreach (JournalEntry entry in branch.Where(e => e.Patch.Author == _room.State.MyKey))
                Unsettled.Add(entry.Patch, "Otra copia de la sala quedó al mando durante el corte. Este cambio quedó en la copia anterior. Vuelve a entrar y elige conservarlo como uno nuevo o descartarlo.");
            foreach (Pending pending in _pending.Where(p => !p.Confirmed))
                Unsettled.Add(pending.Patch, "El cambio seguía sin respuesta cuando otra copia de la sala quedó al mando. Vuelve a entrar para conservarlo como uno nuevo o descartarlo.");
            foreach (JournalEntry entry in branch.Where(e => e.Patch.Author != _room.State.MyKey))
                AddSeparated(entry.Patch);
            _pending.Clear();
            _branch.Clear();
            _branchTrimmed = false;
            if (!Persist()) _notice("No se pudo guardar «Cambios que no entraron». Conserva el proyecto abierto y comprueba el espacio y los permisos antes de cerrar.", true);
        }
        _ = _ui(() => UnsettledChanged?.Invoke());
        await SendSeparatedAsync().ConfigureAwait(false);
    }

    // Bajo _m. La cola conserva su orden de llegada, también al restaurar el registro.
    private void AddSeparated(Patch patch)
    {
        if (_separated.Any(e => e.Patch.Id == patch.Id)) return;
        _separated.Add(new JournalEntry("separated", patch));
        _separatedBytes += SeparatedBytes(patch);
        bool trimmed = false;
        while (_separated.Count(e => e.Patch.Author == patch.Author) > MaxSeparatedPerAuthor)
        {
            Trim(_separated.First(e => e.Patch.Author == patch.Author));
        }
        while (_separatedBytes > MaxSeparatedBytes || _separated.Count > CollabJournal.MaxEntries / 2)
        {
            Trim(_separated[0]);
        }
        if (trimmed) _ = _ui(() => _notice("Se alcanzó el límite de cambios separados sin entregar. Se descartaron los más antiguos. Conserva una copia del proyecto anterior para recuperarlos.", true));

        void Trim(JournalEntry entry)
        {
            RemoveSeparated(entry);
            // Lo que no llegó a guardarse no se acusa: quien lo mandó todavía lo tiene.
            _owedAcks.RemoveWhere(a => a.Id == entry.Patch.Id);
            trimmed = true;
        }
    }

    private static int SeparatedBytes(Patch patch) => Encoding.UTF8.GetByteCount(PatchWire.ToJson(patch)) + 128;

    private void RemoveSeparated(JournalEntry entry)
    {
        _separated.Remove(entry);
        _separatedBytes -= SeparatedBytes(entry.Patch);
    }

    internal async Task SendSeparatedAsync()
    {
        List<JournalEntry> deliveries;
        lock (_m)
        {
            RoomState state = _room.State;
            // Cerrado el motor, otro puede estar usando ya esta carpeta: guardar aquí pisaría su registro.
            if (Volatile.Read(ref _disposed) != 0 || !_recoveryReady || state.Phase is not (RoomPhase.Hosting or RoomPhase.Connected) || _separated.Count == 0) return;
            _deliveriesHeld = !Persist();
            if (_deliveriesHeld) return;
            deliveries = [];
            foreach (JournalEntry entry in _separated.Where(e => !state.IsHost || state.Members.Any(m => m.Key == e.Patch.Author && m.Online)))
            {
                if (_sendingSeparated.Add(entry.Patch.Id)) deliveries.Add(entry);
                else _resendSeparated.Add(entry.Patch.Id);
            }
        }
        foreach (JournalEntry entry in deliveries)
        {
            bool resend;
            do
            {
                try
                {
                    using MemoryStream stream = new();
                    using (Utf8JsonWriter writer = new(stream))
                    {
                        writer.WriteStartObject();
                        writer.WriteString("tipo", "cambio-separado");
                        writer.WritePropertyName("patch");
                        writer.WriteRawValue(PatchWire.ToJson(entry.Patch));
                        writer.WriteEndObject();
                    }
                    using JsonDocument message = JsonDocument.Parse(stream.ToArray(), new JsonDocumentOptions { MaxDepth = WireLimits.Default.MaxDepth + 4 });
                    string target = _room.State.IsHost ? entry.Patch.Author : _room.HostKey;
                    await (SendRecoveryForTests?.Invoke(message.RootElement, target, _stopToken)
                        ?? _room.SendDirectAsync(message.RootElement, target, _stopToken)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is CollabException or OperationCanceledException)
                {
                    // Se conserva hasta el acuse; el próximo cambio de conexión vuelve a intentarlo.
                }
                finally
                {
                    lock (_m)
                    {
                        // La reconexión pudo pedirlo otra vez mientras este envío usaba la conexión que se cerraba.
                        // Se repite solo este cambio: relanzar todos encadena reenvíos entre sí sin fin.
                        resend = _resendSeparated.Remove(entry.Patch.Id) && _separated.Any(e => e.Patch.Id == entry.Patch.Id);
                        if (!resend) _sendingSeparated.Remove(entry.Patch.Id);
                    }
                }
            }
            while (resend);
        }
    }

    internal void OnRecoveryDirect(string from, JsonElement message)
    {
        if (!_recoveryReady || message.ValueKind != JsonValueKind.Object) return;
        string json = message.GetRawText();
        if (json.Length > WireLimits.Default.MaxPatchBytes + 1024 || Encoding.UTF8.GetByteCount(json) > WireLimits.Default.MaxPatchBytes + 1024) return;
        HashSet<string> fields = new(StringComparer.Ordinal);
        if (message.EnumerateObject().Any(p => !fields.Add(p.Name))
            || !message.TryGetProperty("tipo", out JsonElement type) || type.ValueKind != JsonValueKind.String) return;
        string? kind = type.GetString();
        RoomState state = _room.State;
        if (kind == "cambios-separados-listo")
        {
            if (fields.Count == 1 && state.IsHost && state.Members.Any(m => m.Key == from && m.Online)) UiTask.Run(SendSeparatedAsync());
            return;
        }
        bool custody = kind == "cambio-separado-guardado";
        if (kind == "cambio-separado-recibido" || custody)
        {
            if ((custody ? state.IsHost || from != _room.HostKey : !state.IsHost)
                || fields.Count != 2 || !message.TryGetProperty("id", out JsonElement id)
                || id.ValueKind != JsonValueKind.String || !Guid.TryParse(id.GetString(), out _)) return;
            lock (_m)
            {
                JournalEntry? entry = _separated.FirstOrDefault(e => e.Patch.Id == id.GetString() && (custody || e.Patch.Author == from));
                if (entry is null) return;
                // Sin reponerla si el guardado falla: el acuse no se repite y la entrega repuesta se quedaba para
                // siempre (y volvía a mandarse aunque el autor ya la hubiera resuelto). El reintento de Persist la quita.
                RemoveSeparated(entry);
                Persist();
            }
            return;
        }
        if (kind != "cambio-separado" || fields.Count != 2
            || !message.TryGetProperty("patch", out JsonElement data) || data.ValueKind != JsonValueKind.Object) return;
        bool relay;
        lock (_m) relay = state.IsHost && _recoveryHosts.Contains(from)
            && state.Members.Any(m => m.Key == from && m.Online && m.Role == Rol.Editar);
        if (!relay && from != _room.HostKey) return;
        Patch? patch = PatchWire.TryParse(data.GetRawText()).Patch;
        if (patch is null || !Guid.TryParse(patch.Id, out _) || !CollabJournal.IsMemberKey(patch.Author)) return;
        if (relay && patch.Author != state.MyKey)
        {
            lock (_m)
            {
                JournalEntry? existing = _separated.FirstOrDefault(e => e.Patch.Id == patch.Id);
                if (existing is not null && PatchWire.ToJson(existing.Patch) != PatchWire.ToJson(patch)) return;
                AddSeparated(patch);
                _deliveriesHeld = true;
                if (!PersistOwing("cambio-separado-guardado", patch.Id, from)) return;
            }
            UiTask.Run(SendRecoveryControlAsync("cambio-separado-guardado", patch.Id, from));
            UiTask.Run(SendSeparatedAsync());
            return;
        }
        if (patch.Author != state.MyKey) return;
        string received = relay ? "cambio-separado-guardado" : "cambio-separado-recibido";
        bool saved;
        lock (_m)
        {
            Unsettled.Add(patch, "Otra copia de la sala quedó al mando. Este cambio quedó en la copia anterior. Vuelve a entrar para conservarlo como uno nuevo o descartarlo.");
            saved = PersistOwing(received, patch.Id, from);
        }
        _ = _ui(() => UnsettledChanged?.Invoke());
        // Sin acuse hasta que el registro lo tenga: quien lo mandó conserva su copia mientras tanto.
        if (!saved) return;
        UiTask.Run(SendRecoveryControlAsync(received, patch.Id, from));
    }

    // Bajo _m. Se apunta antes de guardar, por si el reintento termina antes de volver aquí.
    private bool PersistOwing(string type, string id, string to)
    {
        _owedAcks.Add((type, id, to));
        if (!Persist()) return false;
        _owedAcks.Remove((type, id, to));
        return true;
    }

    private async Task SendRecoveryControlAsync(string type, string? id, string target)
    {
        try
        {
            JsonElement message = ShareMessages.Make(type, id is null ? null : w => w.WriteString("id", id));
            await _room.SendDirectAsync(message, target, _stopToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CollabException or OperationCanceledException)
        {
            // Un reenvío se deduplica en Unsettled y vuelve a acusarse incluso si ya estaba guardado.
        }
    }

    private void SaveUnsettled(Patch patch, string reason)
    {
        lock (_m)
        {
            if (!Unsettled.Add(patch, reason)) return;
            Persist();
        }
        UnsettledChanged?.Invoke();
    }

    /// <summary>Solo desde ui. Descarta el paso guardado, sin cambiar el proyecto de la sala.</summary>
    public void DiscardUnsettled(string id)
    {
        lock (_m)
        {
            UnsettledChange? item = Unsettled.Items.FirstOrDefault(i => i.Id == id);
            if (item is null || !Unsettled.Remove(id)) return;
            if (!Persist()) { Unsettled.Add(item.Patch, item.Reason); return; }
        }
        UnsettledChanged?.Invoke();
    }

    /// <summary>Solo desde ui. Propone una copia nueva; el original se retira únicamente al quedar registrada la propuesta.</summary>
    public bool KeepUnsettled(string id)
    {
        if (_room.State.MyRole != Rol.Editar || !_room.State.InRoom || _superseded) return false;
        UnsettledChange? item = Unsettled.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return false;
        Patch? patch = UnsettledRecovery.Create(item.Patch, _live, _liveVersions, Header(item.Description), _room.Reservations);
        if (patch is null)
        {
            _notice("Este cambio no se pudo montar como una copia nueva. Sigue guardado en «Cambios que no entraron»; puedes rehacerlo manualmente o descartarlo.", true);
            return false;
        }
        if (patch.IsEmpty)
        {
            lock (_m)
            {
                Unsettled.Remove(id);
                if (!Persist()) { Unsettled.Add(item.Patch, item.Reason); return false; }
            }
            UnsettledChanged?.Invoke();
            return true;
        }
        SharedState before = SharedState.Capture(_live);
        lock (_m)
        {
            // Se sustituye la propuesta antigua por la nueva en una sola escritura. Hasta que quede en disco
            // nadie la ve ni la puede enviar. Si falla, se puede volver a pulsar «Conservar» sin crear dos copias.
            if (!Unsettled.Remove(id)) return false;
            Pending pending = new(patch, before, before, item.Description, false, false);
            _pending.Add(pending);
            bool saved = Persist();
            if (!saved || !PatchApply.TryApply(_live, _liveVersions, patch).IsAccepted)
            {
                _pending.Remove(pending);
                Unsettled.Add(item.Patch, item.Reason);
                if (saved) Persist();
                return false;
            }
            pending.After = _baseline = SharedState.Capture(_live);
            pending.Keys = PatchReservations.Required(patch, before);
            _outbox.Writer.TryWrite(true);
        }
        HistoryStateChanged?.Invoke();
        _liveChanged();
        UnsettledChanged?.Invoke();
        return true;
    }

    private void ConfirmDuplicate(Patch patch)
    {
        lock (_m)
        {
            Pending? pending = _pending.FirstOrDefault(p => p.Patch.Id == patch.Id);
            if (pending is null) return;
            _pending.Remove(pending);
            Done(pending);
            Persist();
        }
        // Una carga repetida se confirma sin volver a aplicar el efecto sobre lo vivo.
    }

    private void OnSnapshotNeeded(long epoch)
    {
        if (Interlocked.CompareExchange(ref _recovering, 1, 0) != 0) return;
        UiTask.Run(RecoverSnapshotAsync(epoch));
    }

    private async Task RecoverSnapshotAsync(long epoch)
    {
        try
        {
            ReceivedProject received = await ProjectShareGuest.ReceiveAsync(_room, _room.RoomFolder, cancellationToken: _stopToken).ConfigureAwait(false);
            if (epoch != _room.Epoch) throw new CollabException("La sala volvió a cambiar de anfitrión. Vuelve a entrar para recibir la copia actual.");
            bool ready = false;
            await _ui(() =>
            {
                lock (_m)
                {
                    _mirror = received.Project;
                    _mirrorVersions = received.Versions.Clone();
                    _seq = received.Seq;
                    _deferred.Clear();
                    if (!ResetToConfirmed()) return;
                    foreach (Pending pending in _pending.ToArray())
                    {
                        if (IsReflected(pending.Patch)) { _pending.Remove(pending); Done(pending); continue; }
                        // Conserva el parche exacto y su id: no se rebasa silenciosamente una edición antigua.
                        if (!PatchApply.TryApply(_live, _liveVersions, pending.Patch).IsAccepted)
                        {
                            Unsettled.Add(pending.Patch, "La copia actual cambió mientras estabas fuera. Puedes conservar tu cambio como uno nuevo o descartarlo.");
                            _pending.Remove(pending);
                        }
                    }
                    _baseline = SharedState.Capture(_live);
                    ready = Persist();
                }
                _liveChanged();
                UnsettledChanged?.Invoke();
            }).ConfigureAwait(false);
            if (!ready) throw new CollabException("No se pudo guardar la copia actual de la sala. Comprueba la carpeta del proyecto y vuelve a entrar.");
            await _room.ConfirmSnapshotAsync(epoch, received.Seq, _stopToken).ConfigureAwait(false);
            OnRoomChanged(_room.State);
        }
        catch (Exception ex) when (ex is CollabException or OperationCanceledException or IOException)
        {
            if (ex is not OperationCanceledException)
                await _ui(() => _notice("No se pudo recibir la copia actual de la sala. Tus cambios siguen guardados aquí. Vuelve a entrar para reintentarlo.", true)).ConfigureAwait(false);
        }
        finally { Interlocked.Exchange(ref _recovering, 0); }
    }
}
