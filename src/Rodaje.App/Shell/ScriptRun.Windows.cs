using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Views.Inspector;
using Rodaje.Media;

namespace Rodaje.App.Shell;

internal static class ScriptRun
{
    public static async Task RunAsync(MainWindow window, string scriptPath)
    {
        Program.ExitCode = 2;
        string root = AppDataPaths.Root;
        StreamWriter? log = null;
        AgentDispatcher? dispatcher = null;
        try
        {
            Directory.CreateDirectory(root);
            log = new StreamWriter(Path.Combine(root, "guion.txt")) { AutoFlush = true };
            string media = Path.GetFullPath(EnvironmentVariables.Read("RODAJE_GUION_MEDIOS")
                ?? Path.GetDirectoryName(AppOptions.FindTestClip() ?? throw new FileNotFoundException("No se encontró el clip de prueba en TestResults/media-cache; indica RODAJE_GUION_MEDIOS."))!);
            string output = Path.GetFullPath(EnvironmentVariables.Read("RODAJE_GUION_SALIDA") ?? Path.Combine(root, "salida"));
            Directory.CreateDirectory(output);
            dispatcher = new AgentDispatcher(window.Session, window.Settings, new AgentPaths([media, output]),
                action =>
                {
                    if (!window.DispatcherQueue.RunLater(action)) throw new InvalidOperationException("La ventana se está cerrando.");
                }, AgentCatalog.Orders, new AgentAudit(root));
            using var reader = File.OpenText(scriptPath);
            AgentScriptReport report = await new AgentScript(dispatcher, media, output).RunAsync(reader, step => log.WriteLine(step.ToString()));
            Program.ExitCode = report.ExitCode;
        }
#pragma warning disable CA1031 // El guion informa cualquier excepción y cierra con 2.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log?.WriteLine("0\tguion\tinterno\t" + ex.Message.Replace('\r', ' ').Replace('\n', ' '));
            Program.WriteCrash("guion: " + ex);
            Program.ExitCode = 2;
        }
        finally
        {
            try
            {
                if (dispatcher is not null)
                {
                    var sequence = await dispatcher.ExecuteAsync("secuencia");
                    File.WriteAllText(Path.Combine(root, "estado-final.json"), AgentScript.NormalizeIds(sequence).ToJsonString());
                }
            }
#pragma warning disable CA1031 // También el fallo al guardar debe cerrar la app.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Program.WriteCrash("guion: estado final: " + ex);
                Program.ExitCode = 2;
            }

            try
            {
                log?.Dispose();
            }
            finally
            {
                window.Close();
            }
        }
    }
}
