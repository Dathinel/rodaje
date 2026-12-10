using System.Text.Json;
using Rodaje.App.Services.Crashes;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Collab;

/// <summary>El directo con el que un invitado pregunta por medios que no venían en el manifiesto de su entrada.</summary>
internal static class ManifestMessages
{
    public const string Ask = "pedir-medios";
    public const int MaxIds = 200;

    public static JsonElement MakeAsk(IEnumerable<string> mediaIds) => ShareMessages.Make(Ask, w =>
    {
        w.WriteStartArray("ids");
        foreach (string id in mediaIds.Take(MaxIds))
        {
            w.WriteStringValue(id);
        }

        w.WriteEndArray();
    });

    /// <summary>Los ids pedidos; lo que no sea un id corto se descarta.</summary>
    public static HashSet<string> ReadIds(JsonElement message)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        if (message.TryGetProperty("ids", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in list.EnumerateArray().Take(MaxIds))
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 and <= 64 } id)
                {
                    ids.Add(id);
                }
            }
        }

        return ids;
    }
}

/// <summary>
/// El lado de quien hospeda: el manifiesto que viaja con el proyecto es el de la entrada, así que un medio importado
/// después con la sala abierta no estaba en él y el invitado no podía pedir ni su copia ligera ni su original. Cuando un
/// invitado pregunta por esos medios (por id, nunca por ruta), se le contesta con su tamaño y su huella, con el mismo
/// mensaje <see cref="MediaManifest.Type"/> de la entrada. Los que este equipo no tiene no van en la respuesta.
/// </summary>
public sealed partial class ManifestShareHost : IDisposable
{
    /// <summary>Preguntas de un mismo miembro esperando turno; las de más se ignoran (solo llega ahí quien inunda).</summary>
    internal const int MaxQueuedPerMember = 8;

    private readonly RoomService _room;
    private readonly Func<Task<List<MediaRef>>> _media;
    private readonly Func<MediaRef, string> _resolvePath;
    private readonly MediaManifestBuilder _builder;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _token;
    private readonly Dictionary<string, int> _queued = new(StringComparer.Ordinal);

    /// <param name="media">Una copia de los medios del proyecto abierto, tomada en el hilo de la interfaz.</param>
    public ManifestShareHost(RoomService room, Func<Task<List<MediaRef>>> media, Func<MediaRef, string> resolvePath, MediaManifestBuilder builder)
    {
        _room = room;
        _media = media;
        _resolvePath = resolvePath;
        _builder = builder;
        _token = _stop.Token;
        room.DirectReceived += OnDirect;
    }

    public void Dispose()
    {
        _room.DirectReceived -= OnDirect;
        _stop.Cancel();
        _stop.Dispose();
    }

    private void OnDirect(string from, JsonElement message)
    {
        if (ShareMessages.Type(message) != ManifestMessages.Ask || _room.State is not { IsHost: true, Phase: RoomPhase.Hosting })
        {
            return;
        }

        HashSet<string> ids = ManifestMessages.ReadIds(message);
        if (ids.Count == 0)
        {
            return;
        }

        lock (_queued)
        {
            int waiting = _queued.GetValueOrDefault(from);
            if (waiting >= MaxQueuedPerMember)
            {
                return;
            }

            _queued[from] = waiting + 1;
        }

        UiTask.Run(Task.Run(() => ServeAsync(from, ids)));
    }

    private async Task ServeAsync(string to, HashSet<string> ids)
    {
        try
        {
            await _one.WaitAsync(_token).ConfigureAwait(false);
            try
            {
                List<MediaRef> wanted = [.. (await _media().ConfigureAwait(false)).Where(m => ids.Contains(m.Id))];
                IReadOnlyList<MediaManifestEntry> entries = await _builder.BuildAsync(wanted, _resolvePath, null, _token).ConfigureAwait(false);
                if (entries.Count > 0)
                {
                    await DirectShare.TrySendAsync(_room, MediaManifest.ToJson(entries), to, _token).ConfigureAwait(false);
                }
            }
            finally
            {
                _one.Release();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sin respuesta, el invitado sigue como estaba: ese medio no se puede pedir todavía.
        }
        finally
        {
            lock (_queued)
            {
                if (_queued.GetValueOrDefault(to) <= 1)
                {
                    _queued.Remove(to);
                }
                else
                {
                    _queued[to]--;
                }
            }
        }
    }
}
