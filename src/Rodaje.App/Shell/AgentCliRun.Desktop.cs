using Rodaje.App.Services.Agents;

namespace Rodaje.App.Shell;

internal static class AgentCliRun
{
    public static Task RunAsync(MainWindow window, AgentCli.BackgroundRun run)
    {
        Program.ExitCode = AgentCli.Failure(run.Output, run.Error, 2, "uso", "--cli no disponible en este sistema.");
        window.Close();
        return Task.CompletedTask;
    }
}
