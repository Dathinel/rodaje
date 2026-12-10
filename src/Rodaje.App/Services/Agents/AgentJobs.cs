using System.Globalization;
using System.Text.Json.Nodes;
using Rodaje.App.Services.Crashes;

namespace Rodaje.App.Services.Agents;

/// <summary>Una exportación activa y los últimos veinte resultados de esta sesión.</summary>
internal sealed partial class AgentJobs(Action<string, string>? note = null) : IAsyncDisposable
{
    private static long _nextId;
    private readonly Lock _lock = new();
    private readonly List<Entry> _finished = [];
    private Lease? _current;
    private Entry? _running;
    private bool _closed;

    public void CheckAvailable()
    {
        lock (_lock)
        {
            if (_closed) throw new OperationCanceledException("La ventana se está cerrando.");
            if (_current is not null) throw new AgentException(AgentErrorCodes.Busy, "Hay una exportación en curso.");
        }
    }

    public Lease Begin(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            CheckAvailable();
            _current = new Lease(this, cancellationToken);
            _current.AttachRequest();
            return _current;
        }
    }

    public string Start(Lease lease, JsonObject path, Func<CancellationToken, Task<JsonObject>> work, Func<double> progress)
    {
        var entry = new Entry("t" + Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture), path, progress);
        lock (_lock) _running = entry;
        UiTask.Run(Task.Run(RunAsync));
        return entry.Id;

        async Task RunAsync()
        {
            string state = "terminado";
            JsonObject? result = null;
            Exception? failure = null;
            try
            {
                result = await work(lease.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { state = "cancelado"; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                state = "fallido";
                failure = ex;
            }
            finally
            {
                lock (_lock)
                {
                    entry.Fraction = state == "terminado" ? 1 : entry.Progress!();
                    entry.Progress = null; // No conservar el exportador ni su copia del proyecto.
                    entry.State = state;
                    entry.Result = result;
                    _running = null;
                    _finished.Add(entry);
                    if (_finished.Count > 20) _finished.RemoveAt(0);
                    JsonObject record = Describe(entry);
                    if (failure is not null) record["detalle"] = failure.ToString();
                    note?.Invoke("trabajo.fin", record.ToJsonString());
                    lease.Dispose();
                }
            }
        }
    }

    public JsonObject State(string id)
    {
        lock (_lock) return Describe(Find(id));
    }

    public JsonObject List()
    {
        lock (_lock)
        {
            JsonArray jobs = [];
            foreach (Entry entry in _finished) jobs.Add((JsonNode)Describe(entry));
            if (_running is { } running) jobs.Add((JsonNode)Describe(running));
            return new JsonObject { ["trabajos"] = jobs };
        }
    }

    public async Task<JsonObject> CancelAsync(string id)
    {
        Lease lease;
        lock (_lock)
        {
            Entry entry = Find(id);
            if (entry.State != "en-curso") throw new AgentException(AgentErrorCodes.NotPossible, "El trabajo ya acabó.");
            lease = _current!;
            lease.Stop.Cancel();
        }
        await lease.Completion.Task.ConfigureAwait(false);
        return State(id);
    }

    /// <summary>Si hay una exportación en curso (para avisar antes de cerrar la ventana).</summary>
    public bool IsRunning
    {
        get { lock (_lock) return _current is not null; }
    }

    /// <summary>Si ya se pidió cancelar la exportación en curso (para las pruebas).</summary>
    internal bool CancelRequested
    {
        get { lock (_lock) return _current?.Stop.IsCancellationRequested == true; }
    }

    /// <summary>Cancela la exportación en curso sin cerrar el registro: la puerta se apagó o cambió de carpetas.</summary>
    public void CancelRunning()
    {
        lock (_lock) _current?.Stop.Cancel();
    }

    public Task WaitAsync()
    {
        lock (_lock) return _current?.Completion.Task ?? Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        lock (_lock)
        {
            _closed = true;
            _current?.Stop.Cancel();
            return _current?.Completion.Task ?? Task.CompletedTask;
        }
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    private Entry Find(string id) => (_running?.Id == id ? _running : _finished.Find(e => e.Id == id))
        ?? throw new AgentException(AgentErrorCodes.Arguments, $"No existe el trabajo «{id}».");

    private static JsonObject Describe(Entry entry)
    {
        JsonObject result = (JsonObject)entry.Path.DeepClone();
        result["trabajo"] = entry.Id;
        result["estado"] = entry.State;
        result["progreso"] = entry.State == "en-curso" ? entry.Progress!() : entry.Fraction;
        if (entry.State == "terminado")
        {
            result["cuadros"] = entry.Result!["cuadros"]!.DeepClone();
            result["duracion"] = entry.Result["duracion"]!.DeepClone();
        }
        if (entry.State == "fallido") result["mensaje"] = "No se pudo terminar la exportación. El detalle está en el registro de agentes.";
        return result;
    }

    private sealed class Entry(string id, JsonObject path, Func<double> progress)
    {
        public string Id { get; } = id;
        public JsonObject Path { get; } = (JsonObject)path.DeepClone();
        public Func<double>? Progress { get; set; } = progress;
        public string State { get; set; } = "en-curso";
        public double Fraction { get; set; }
        public JsonObject? Result { get; set; }
    }

    internal sealed partial class Lease(AgentJobs owner, CancellationToken cancellationToken) : IDisposable
    {
        public CancellationTokenSource Stop { get; } = new();
        private CancellationTokenRegistration _request;
        public CancellationToken Token => Stop.Token;
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void AttachRequest() => _request = cancellationToken.Register(Stop.Cancel);
        public void DetachRequest() => _request.Dispose();

        public void Dispose()
        {
            lock (owner._lock)
            {
                if (!ReferenceEquals(owner._current, this)) return;
                owner._current = null;
                _request.Dispose();
                Stop.Dispose();
                Completion.TrySetResult();
            }
        }
    }
}
