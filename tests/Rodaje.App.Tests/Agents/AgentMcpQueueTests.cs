using System.Text.Json.Nodes;
using Rodaje.App.Services.Agents;

namespace Rodaje.App.Tests.Agents;

[CollectionDefinition("Memoria MCP", DisableParallelization = true)]
public sealed class McpMemoryGroup;

[Collection("Memoria MCP")]
public sealed class AgentMcpQueueTests
{
    [Fact]
    public async Task Cancelar_512_pedidos_libera_sus_argumentos_antes_de_terminar_el_activo()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long retained = 0;
        long before = GC.GetTotalMemory(true);
        IEnumerable<string> Lines()
        {
            yield return """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}""";
            yield return """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"estado"}}""";
            for (int id = 2; id < 514; id++)
            {
                yield return new JsonObject
                {
                    ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call",
                    ["params"] = new JsonObject { ["name"] = "estado", ["arguments"] = new JsonObject { ["carga"] = new string('x', 32768) } },
                }.ToJsonString();
                yield return """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":ID}}""".Replace("ID", id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            }
        }
        using var input = new GeneratedReader(Lines(), () =>
        {
            retained = GC.GetTotalMemory(true) - before;
            release.TrySetResult();
        });
        using var output = new StringWriter();
        int invoked = 0;
        await AgentMcp.RunAsync(input, output, async (_, _) =>
        {
            Interlocked.Increment(ref invoked);
            await release.Task;
            return new JsonObject();
        }, false);
        Assert.Equal(1, invoked);
        Assert.InRange(retained, long.MinValue, 8L << 20);
    }

    private sealed class GeneratedReader(IEnumerable<string> lines, Action onEnd) : TextReader
    {
        private readonly IEnumerator<string> _lines = lines.GetEnumerator();
        private string _current = "";
        private int _position;
        public override int Read()
        {
            if (_position == _current.Length)
            {
                if (!_lines.MoveNext()) { onEnd(); return -1; }
                _current = _lines.Current + "\n";
                _position = 0;
            }
            return _current[_position++];
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) _lines.Dispose();
            base.Dispose(disposing);
        }
    }
}
