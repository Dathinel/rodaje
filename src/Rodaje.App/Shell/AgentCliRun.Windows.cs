using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Views.Inspector;

namespace Rodaje.App.Shell;

internal static class AgentCliRun
{
    public static async Task RunAsync(MainWindow window, AgentCli.BackgroundRun run)
    {
        Program.ExitCode = 3;
        AgentDispatcher? dispatcher = null;
        try
        {
            List<string> folders = [.. run.Options.Folders];
            if (run.Options.Project is { } project) folders.Add(Path.GetDirectoryName(project)!);
            var audit = new AgentAudit(AppDataPaths.Root);
            if (!audit.Write("cli.iniciar", null, false, "ok"))
            {
                // Como la puerta: sin registro no se atiende a ningún agente (sale «interno»).
                throw new IOException("No se puede escribir el registro de agentes.");
            }

            dispatcher = new AgentDispatcher(window.Session, window.Settings, new AgentPaths(folders),
                action =>
                {
                    if (!window.DispatcherQueue.RunLater(action)) throw new InvalidOperationException("La ventana se está cerrando.");
                }, AgentCatalog.Orders, audit);
            if (run.Options.Project is { } path)
            {
                // La apertura correcta se audita, pero solo los errores producen una línea adicional.
                try
                {
                    using var arguments = System.Text.Json.JsonDocument.Parse(new JsonObject { ["ruta"] = path }.ToJsonString());
                    await dispatcher.ExecuteAsync("proyecto.abrir", arguments.RootElement);
                }
                catch (AgentException ex)
                {
                    Program.ExitCode = AgentCli.Failure(run.Output, run.Error, 1, ex.Code, ex.Message);
                    return;
                }
            }
            Program.ExitCode = await AgentCli.RunOrdersAsync(run.Options, run.Input,
                order => AgentCli.ExecuteLocalAsync(dispatcher, order, run.Output, run.Error),
                (code, name, message) => AgentCli.Failure(run.Output, run.Error, code, name, message));
        }
#pragma warning disable CA1031 // Cualquier fallo debe informar por JSON y cerrar el proceso.
        catch (Exception)
#pragma warning restore CA1031
        {
            Program.ExitCode = AgentCli.InternalFailure(run.Output, run.Error);
        }
        finally
        {
            if (dispatcher is not null) await dispatcher.Jobs.WaitAsync();
            window.Close();
        }
    }
}
