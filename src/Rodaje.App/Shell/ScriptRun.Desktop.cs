namespace Rodaje.App.Shell;

internal static class ScriptRun
{
    public static Task RunAsync(MainWindow window, string scriptPath)
    {
        Program.WriteCrash("guion: no-disponible; este modo solo está en Windows.");
        Program.ExitCode = 1;
        window.Close();
        return Task.CompletedTask;
    }
}
