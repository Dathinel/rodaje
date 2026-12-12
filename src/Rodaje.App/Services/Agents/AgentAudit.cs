using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rodaje.App.Services.Agents;

/// <summary>
/// El registro de lo que hizo un agente: una línea JSON por llamada en <c>&lt;datos&gt;\agentes\registro.jsonl</c>. El token
/// de la puerta no pasa nunca por aquí.
/// </summary>
internal sealed class AgentAudit(string dataRoot)
{
    private const int MaxArguments = 4096;
    private readonly Lock _lock = new();

    public string FilePath { get; } = Path.Combine(dataRoot, "agentes", "registro.jsonl");

    /// <returns><c>false</c> si no se pudo escribir.</returns>
    public bool Write(string order, JsonElement? arguments, bool simulated, string result, JsonNode? created = null)
    {
        string raw = arguments?.GetRawText() ?? "";
        JsonObject line = new()
        {
            ["hora"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            ["orden"] = order,
            ["args"] = raw.Length > MaxArguments ? raw[..MaxArguments] + "…" : raw,
            ["simulado"] = simulated,
            ["resultado"] = result,
        };
        if (created is not null)
        {
            line["creados"] = created.DeepClone();
        }

        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                // shortcut: el registro crece sin tope; rotarlo cuando alguien llegue a los cientos de MB.
                File.AppendAllText(FilePath, line.ToJsonString() + "\n");
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
