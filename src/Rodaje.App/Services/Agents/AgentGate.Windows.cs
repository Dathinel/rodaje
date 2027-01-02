using Rodaje.App.Services.Crashes;
using System.Globalization;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.App.Services.Settings;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Services.Agents;

/// <summary>
/// La puerta para agentes (D-068): una tubería con nombre, solo del usuario actual, que habla el protocolo de módulos con
/// los papeles invertidos (la app atiende, el agente llama). Solo existe si <see cref="AppSettings.AgentGate"/> está
/// activo. El nombre y el token quedan en <c>&lt;datos&gt;\agentes\puerta-&lt;pid&gt;.json</c>, que solo lee el usuario y
/// desaparece con el proceso.
/// </summary>
internal sealed class AgentGate : IAsyncDisposable
{
    public const string PipePrefix = AgentCli.PipePrefix;
    private const int MaxConnections = 8;

    // Tras negar una llamada, lo justo para que salga la respuesta antes de cortar.
    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(250);

    private static readonly ModuleInfo Info = new("rodaje-agentes", AgentCatalog.ApiVersion.ToString(CultureInfo.InvariantCulture), "Rodaje",
    [
        new FunctionInfo("autenticar", "Autenticar", Cancellable: false, ReportsProgress: false),
        new FunctionInfo("ordenes", "Órdenes", Cancellable: false, ReportsProgress: false),
        new FunctionInfo("consultar", "Consultar", ReportsProgress: false),
        new FunctionInfo("ejecutar", "Ejecutar", ReportsProgress: false),
    ]);

    private readonly AgentDispatcher _dispatcher;
    private readonly byte[] _token;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots = new(MaxConnections);
    private readonly FileStream _discovery;
    private readonly Task _accepting;
    private readonly List<Task> _serving = []; // Solo la toca AcceptAsync; al cerrar se lee cuando esa ya terminó.
    private int _disposed;

    private AgentGate(AgentDispatcher dispatcher, string dataRoot)
    {
        _dispatcher = dispatcher;
        Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        _token = Encoding.UTF8.GetBytes(Token);
        PipeName = PipePrefix + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        DiscoveryPath = Path.Combine(dataRoot, "agentes", $"puerta-{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}.json");
        // La primera instancia existe antes de publicar el nombre: quien lo lee ya puede conectarse.
        NamedPipeServerStream first = Listen();
        try
        {
            _discovery = Publish();
        }
        catch
        {
            first.Dispose();
            throw;
        }

        _accepting = Task.Run(() => AcceptAsync(first));
    }

    public string PipeName { get; }

    /// <summary>El token de esta puerta. Nunca va a un registro.</summary>
    public string Token { get; }

    public string DiscoveryPath { get; }

    public TimeSpan AuthTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Abre la puerta si la persona la activó; si no, devuelve <c>null</c> sin crear tubería ni archivo. Es la única
    /// entrada: nadie más crea una <see cref="AgentGate"/>.
    /// </summary>
    /// <exception cref="IOException">No se pudo escribir el registro de auditoría o el archivo de la puerta.</exception>
    public static AgentGate? Open(
        AppSettings settings, EditorSession session, Action<Action> post, string dataRoot, Func<string, Task<bool>>? askPerson = null,
        IReadOnlyList<AgentOrder>? orders = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.AgentGate)
        {
            return null;
        }

        AgentAudit audit = new(dataRoot);
        if (!audit.Write("puerta.abrir", null, false, "ok"))
        {
            throw new IOException("No se puede escribir el registro de agentes: la puerta no se abre sin él.");
        }

        AgentDispatcher dispatcher = new(session, settings, new AgentPaths(settings.AgentFolders), post, orders ?? AgentCatalog.Orders, audit) { AskPerson = askPerson };
        return new AgentGate(dispatcher, dataRoot);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _accepting.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        // Las conexiones canceladas terminan antes de soltar lo que usan (RunAsync las espera 2 s como mucho) y así ninguna
        // lanza otro trabajo después. Su fallo ya lo informó UiTask.
        await Task.WhenAll(_serving).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Un trabajo lanzado por esta puerta no sigue escribiendo cuando se apaga o cambian sus carpetas.
        _dispatcher.Jobs.CancelRunning();
        await _discovery.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
        _slots.Dispose();
    }

    private NamedPipeServerStream Listen() => new(
        PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private FileStream Publish()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DiscoveryPath)!);
        SecurityIdentifier user = WindowsIdentity.GetCurrent().User ?? throw new IOException("No se pudo saber qué usuario abre la puerta.");
        FileSecurity onlyUser = new();
        onlyUser.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        onlyUser.SetOwner(user);
        onlyUser.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        File.Delete(DiscoveryPath);
        FileStream file = new FileInfo(DiscoveryPath).Create(
            FileMode.CreateNew, FileSystemRights.FullControl, FileShare.Read | FileShare.Delete, 4096, FileOptions.DeleteOnClose, onlyUser);
        JsonObject content = new()
        {
            ["apiVersion"] = AgentCatalog.ApiVersion,
            ["pid"] = Environment.ProcessId,
            ["tuberia"] = PipeName,
            ["token"] = Token,
        };
        file.Write(Encoding.UTF8.GetBytes(content.ToJsonString()));
        file.Flush(flushToDisk: true);
        return file;
    }

    private async Task AcceptAsync(NamedPipeServerStream first)
    {
        NamedPipeServerStream? pipe = first;
        try
        {
            while (true)
            {
                await _slots.WaitAsync(_stop.Token).ConfigureAwait(false);
                try
                {
                    pipe ??= Listen();
                    await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // Un cliente que conecta y cuelga rompe esa instancia, no la puerta: se escucha otra vez.
                    if (pipe is not null)
                    {
                        await pipe.DisposeAsync().ConfigureAwait(false);
                        pipe = null;
                    }

                    _slots.Release();
                    await Task.Delay(100, _stop.Token).ConfigureAwait(false);
                    continue;
                }

                _serving.RemoveAll(static t => t.IsCompleted);
                _serving.Add(ServeAsync(pipe));
                UiTask.Run(_serving[^1]);
                pipe = null;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException)
        {
        }
        finally
        {
            if (pipe is not null)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using CancellationTokenSource connection = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        Session state = new();
        ModuleHost host = new(Info);
        host.Register("autenticar", (call, _) =>
        {
            if (state.Denied || !TokenMatches(call.Parameters))
            {
                throw Deny(connection, state, "El token no vale.");
            }

            state.Authenticated = true;
            return ValueTask.FromResult(Output(new JsonObject { ["apiVersion"] = AgentCatalog.ApiVersion }));
        });
        host.Register("ordenes", (_, _) =>
        {
            if (!state.Authenticated)
            {
                throw Deny(connection, state, "Falta autenticar.");
            }

            JsonArray list = [];
            foreach (AgentOrder order in _dispatcher.Orders)
            {
                list.Add((JsonNode)new JsonObject
                {
                    ["nombre"] = order.Name,
                    ["clase"] = order.Kind switch { AgentOrderKind.Query => "consulta", AgentOrderKind.Edit => "edicion", _ => "accion" },
                    ["resumen"] = order.Summary,
                    ["argumentos"] = order.Arguments,
                });
            }

            return ValueTask.FromResult(Output(new JsonObject { ["apiVersion"] = AgentCatalog.ApiVersion, ["ordenes"] = list }));
        });
        host.Register("consultar", (call, cancel) => CallAsync(call, cancel, query: true));
        host.Register("ejecutar", (call, cancel) => CallAsync(call, cancel, query: false));
        UiTask.Run(RequireAuthAsync());

        async Task RequireAuthAsync()
        {
            try
            {
                await Task.Delay(AuthTimeout, connection.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return; // La conexión terminó antes del plazo.
            }

            if (!state.Authenticated)
            {
                Cut(connection, TimeSpan.Zero);
            }
        }

        try
        {
            await host.RunAsync(pipe, connection.Token).ConfigureAwait(false);
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            try
            {
                _slots.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        async ValueTask<ModuleOutput> CallAsync(ModuleCall call, CancellationToken cancel, bool query)
        {
            if (!state.Authenticated)
            {
                throw Deny(connection, state, "Falta autenticar.");
            }

            JsonElement p = call.Parameters ?? default;
            string? name = Text(p, query ? "que" : "orden");
            try
            {
                if (name is null)
                {
                    throw new AgentException(AgentErrorCodes.Arguments, query ? "Falta «que»." : "Falta «orden».");
                }

                ValidateParameters(p, query);
                if (query && _dispatcher.Orders.FirstOrDefault(o => o.Name == name) is { Kind: not AgentOrderKind.Query })
                {
                    throw new AgentException(AgentErrorCodes.Arguments, $"«{name}» no es una consulta: va por «ejecutar».");
                }

                JsonElement? arguments = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("args", out JsonElement a) ? a : null;
                return Output(await _dispatcher.ExecuteAsync(
                    name, arguments, simulate: !query && Flag(p, "simular"), confirm: !query && Flag(p, "confirmar"), project: Text(p, "proyecto"), cancel).ConfigureAwait(false));
            }
            catch (AgentException ex)
            {
                throw new ModuleException(ex.Code, ex.Message);
            }
        }
    }

    private bool TokenMatches(JsonElement? parameters) =>
        Text(parameters ?? default, "token") is { } given && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), _token);

    private ModuleException Deny(CancellationTokenSource connection, Session state, string message)
    {
        if (!state.Denied)
        {
            _dispatcher.Note("puerta.negada", AgentErrorCodes.Unauthenticated);
        }

        // Una conexión negada no vuelve a valer, aunque después mande el token bueno.
        state.Denied = true;
        Cut(connection, CloseDelay);
        return new ModuleException(AgentErrorCodes.Unauthenticated, message);
    }

    private static void Cut(CancellationTokenSource connection, TimeSpan delay)
    {
        try
        {
            connection.CancelAfter(delay);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static string? Text(JsonElement parameters, string name) =>
        parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // Una simulación mal escrita no debe convertirse en una edición real. El cliente 1.0.6
    // envía null en las dos banderas cuando no se pidieron, de ahí esa excepción.
    private static void ValidateParameters(JsonElement parameters, bool query)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (JsonProperty property in parameters.EnumerateObject())
        {
            bool valid = property.Name switch
            {
                "args" => property.Value.ValueKind == JsonValueKind.Object,
                "proyecto" => property.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(property.Value.GetString()),
                "simular" or "confirmar" => !query && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null,
                _ => property.Name == (query ? "que" : "orden"),
            };
            if (!valid || !seen.Add(property.Name))
            {
                throw new AgentException(AgentErrorCodes.Arguments, "La petición contiene un campo repetido, desconocido o de tipo incorrecto.");
            }
        }
    }

    private static bool Flag(JsonElement parameters, string name) =>
        parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    private static ModuleOutput Output(JsonObject value)
    {
        using JsonDocument document = JsonDocument.Parse(value.ToJsonString());
        return new ModuleOutput(document.RootElement.Clone());
    }

    private sealed class Session
    {
        private volatile bool _authenticated;

        private volatile bool _denied;

        public bool Authenticated
        {
            get => _authenticated && !_denied;
            set => _authenticated = value;
        }

        public bool Denied
        {
            get => _denied;
            set => _denied = value;
        }
    }
}
