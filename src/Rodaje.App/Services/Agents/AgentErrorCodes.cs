namespace Rodaje.App.Services.Agents;

/// <summary>
/// Códigos de error de la API de agentes (docs/api-agentes.md). Viajan por el protocolo de módulos, que solo admite
/// minúsculas ASCII, dígitos, '.' y '-': nada de acentos ni guiones bajos.
/// </summary>
internal static class AgentErrorCodes
{
    public const string Unauthenticated = "sin-autenticar";
    public const string UnknownOrder = "orden-desconocida";
    public const string Arguments = "argumentos";
    public const string NotPossible = "no-se-pudo";
    public const string Busy = "ocupado";
    public const string InRoom = "en-sala";
    public const string ProjectChanged = "proyecto-cambiado";
    public const string OutsideFolder = "fuera-de-carpeta";
    public const string NeedsConfirmation = "requiere-confirmacion";
    public const string NotSimulable = "no-simulable";
    public const string TimedOut = "tiempo-agotado";
    public const string Unavailable = "no-disponible";
    public const string Internal = "interno";

    public static readonly IReadOnlyList<string> All =
    [
        Unauthenticated, UnknownOrder, Arguments, NotPossible, Busy, InRoom, ProjectChanged, OutsideFolder,
        NeedsConfirmation, NotSimulable, TimedOut, Unavailable, Internal,
    ];
}

/// <summary>Una orden que no se hizo: <paramref name="code"/> es de <see cref="AgentErrorCodes"/> y el mensaje es para personas.</summary>
internal sealed class AgentException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
