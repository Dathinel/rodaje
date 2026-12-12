namespace Rodaje.App.Services.Agents;

internal sealed class AgentCliOutput : IDisposable
{
    public AgentCliOutput() => throw new PlatformNotSupportedException("--cli no disponible en este sistema.");
    public void Dispose() { }
}
