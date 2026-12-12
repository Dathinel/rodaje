namespace Rodaje.App.Services.Settings;

public sealed partial class AppSettings
{
    /// <summary>La puerta para agentes de IA (D-068). Apagada por defecto: sin esto la app no abre ninguna tubería.</summary>
    public bool AgentGate { get; set; }

    /// <summary>Carpetas que un agente puede leer y escribir. Vacía: ninguna.</summary>
    public List<string> AgentFolders { get; set; } = [];

    private void NormalizeAgents() => AgentFolders = [.. (AgentFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f))];
}
