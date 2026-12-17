using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCli
{
    // Una conexión por lote o servidor MCP. El editor puede arrancar después del servidor,
    // pero una sesión conectada nunca cambia de editor ni repite una orden tras un corte.
    private sealed class Remote(string root, int? pid, TimeSpan? pingInterval, TimeSpan? silenceTimeout, TimeSpan? connectTimeout)
        : IAsyncDisposable
    {
        private NamedPipeClientStream? _pipe;
        private ModuleClient? _client;
        private List<Instance> _instances = [];
        private readonly HashSet<string> _queries = new(StringComparer.Ordinal);

        public async Task ConnectAsync()
        {
            try
            {
                _instances = Discover(root);
                Instance? selected = pid is { } target ? _instances.Find(i => i.Pid == target) : _instances.FirstOrDefault();
                if ((pid is not null && selected is null) || (pid is null && _instances.Count > 1))
                {
                    throw new AgentException("elige-instancia", "Elige un pid de --cli --instancias con --instancia.");
                }

                if (selected is null)
                {
                    throw new AgentException("sin-puerta", "Abre Rodaje y activa la puerta en Preferencias › Agentes.");
                }

                var pipe = new NamedPipeClientStream(".", selected.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                ModuleClient? client = null;
                try
                {
                    using CancellationTokenSource connect = new(connectTimeout ?? TimeSpan.FromSeconds(10));
                    await pipe.ConnectAsync(connect.Token).ConfigureAwait(false);
                    client = await ModuleClient.ConnectAsync(pipe, cancellationToken: connect.Token).ConfigureAwait(false);
                    await client.InvokeAsync("autenticar", Element(new JsonObject { ["token"] = selected.Token }))
                        .WaitAsync(connect.Token).ConfigureAwait(false);
                    ModuleResult catalog = await client.InvokeAsync("ordenes").WaitAsync(connect.Token).ConfigureAwait(false);
                    ReadCatalog(catalog);
                    _pipe = pipe;
                    _client = client;
                }
                catch
                {
                    pipe.Dispose();
                    if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ModuleException or OperationCanceledException
                or TimeoutException or System.ComponentModel.Win32Exception)
            {
                // Ni los mensajes de transporte ni las rutas de descubrimiento deben revelar el token.
                throw new AgentException("sin-puerta", "No se pudo comunicar con la puerta de Rodaje.");
            }
        }

        private void ReadCatalog(ModuleResult catalog)
        {
            if (catalog.Value is not { ValueKind: JsonValueKind.Object } value ||
                !value.TryGetProperty("ordenes", out JsonElement orders) || orders.ValueKind != JsonValueKind.Array)
            {
                throw new ClientException();
            }

            _queries.Clear();
            foreach (JsonElement order in orders.EnumerateArray())
            {
                if (order.ValueKind != JsonValueKind.Object ||
                    !order.TryGetProperty("clase", out JsonElement kind) || kind.ValueKind != JsonValueKind.String ||
                    !order.TryGetProperty("nombre", out JsonElement name) || name.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(name.GetString()))
                {
                    throw new ClientException();
                }

                if (kind.GetString() == "consulta") _queries.Add(name.GetString()!);
            }
        }

        public async Task<JsonObject> InvokeAsync(JsonObject order, CancellationToken cancellationToken)
        {
            if (_client is null) await ConnectAsync().ConfigureAwait(false);
            ModuleClient client = _client!;
            bool query = _queries.Contains(order["orden"]!.GetValue<string>());
            if (query && order["simular"]?.GetValue<bool>() == true)
            {
                throw new AgentException("no-simulable", "Solo se pueden simular órdenes de edición.");
            }

            JsonObject parameters = Parameters(order, query);
            if (client.Completion.IsCompleted)
            {
                throw new AgentException("sin-puerta", "La puerta se cerró antes de enviar la orden. Vuelve a conectar el cliente.");
            }

            ModuleResult result;
            try
            {
                Task<ModuleResult> call = client.InvokeAsync(query ? "consultar" : "ejecutar", Element(parameters), cancellationToken: cancellationToken);
                try
                {
                    result = await AwaitResponse(client, call, pingInterval ?? TimeSpan.FromSeconds(5),
                        silenceTimeout ?? TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ModuleCallException || (ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
                {
                    throw;
                }
                catch
                {
                    // Cerrar también desbloquea una escritura o una llamada que sigue pendiente.
                    _pipe!.Dispose();
                    try { await call.ConfigureAwait(false); } catch (Exception) { }
                    throw;
                }
            }
            catch (ModuleCallException ex)
            {
                throw new AgentException(Redact(ex.Code), Redact(ex.Message));
            }
            catch (Exception ex) when (ex is IOException or ModuleException or OperationCanceledException or TimeoutException)
            {
                throw new AgentException("conexion-perdida", "Se perdió la conexión con Rodaje; no se sabe si se aplicó la orden. Consulta estado antes de repetirla.");
            }

            return result.Value is { } response ? JsonNode.Parse(Redact(response.GetRawText()))!.AsObject() : new JsonObject();
        }

        private string Redact(string text)
        {
            foreach (Instance instance in _instances)
            {
                text = text.Replace(instance.Token, "[token oculto]", StringComparison.Ordinal);
            }

            return text;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_client is not null) await _client.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _pipe?.Dispose();
            }
        }
    }
}
