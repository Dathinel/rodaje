using Rodaje.Packages;

namespace Rodaje.App.Services.Agents;

/// <summary>
/// Las carpetas que la persona autorizó para los agentes. Una ruta vale si es completa y cae dentro de una de ellas sin
/// pasar por un enlace ni una unión; nada de rutas relativas, de dispositivo ni flujos alternativos.
/// </summary>
internal sealed class AgentPaths(IEnumerable<string> folders) : IAgentPaths
{
    private readonly string[] _folders = [.. folders.Where(f => !string.IsNullOrWhiteSpace(f) && Path.IsPathFullyQualified(f)).Select(Path.GetFullPath)];

    public string Authorize(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.StartsWith(@"\\.\", StringComparison.Ordinal) || (path.Length > 2 && path.IndexOf(':', 2) >= 0))
        {
            throw new AgentException(AgentErrorCodes.Arguments, "La ruta tiene que ser completa (por ejemplo, C:\\Videos\\clip.mp4).");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new AgentException(AgentErrorCodes.Arguments, "La ruta no es válida.");
        }

        if (_folders.Any(folder => SafePaths.IsInside(full, folder)))
        {
            return full;
        }

        throw new AgentException(AgentErrorCodes.OutsideFolder, $"«{full}» no está en una carpeta autorizada para agentes. Autorízala en Preferencias › Agentes o, sin Rodaje abierto, con --carpeta.");
    }
}
