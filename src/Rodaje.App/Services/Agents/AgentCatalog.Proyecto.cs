using System.Text.Json.Nodes;
using Rodaje.Core.Commands;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    // Estas llamadas no deben llegar al diálogo de cambios sin guardar de la sesión interactiva.
    private static void CanReplaceProject(EditorSession session)
    {
        if (session.IsDirty)
        {
            throw new AgentException(AgentErrorCodes.NotPossible, "Guarda los cambios antes de reemplazar el proyecto.");
        }
    }

    private static AgentOrder NewProjectOrder() => new("proyecto.nuevo", AgentOrderKind.Action, "Crea un proyecto vacío.", "`nombre?`")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "nombre");
            string? name = OptionalText(args, "nombre");
            if (name is not null && string.IsNullOrWhiteSpace(name))
            {
                throw ArgumentsError("«nombre» no puede quedar vacío.");
            }

            ct.ThrowIfCancellationRequested();
            CanReplaceProject(ctx.Session);
            Completed(await ctx.Session.NewProjectAsync(), "No se pudo crear el proyecto.");
            if (name is not null)
            {
                var step = new RenameProjectCommand(name);
                Completed(ctx.Session.ExecuteForResult(step));
                ctx.OwnStep?.Invoke(step);
            }

            return new JsonObject { ["proyecto"] = ProjectInfo(ctx) };
        },
    };

    private static AgentOrder OpenProjectOrder() => new("proyecto.abrir", AgentOrderKind.Action, "Abre un archivo de proyecto.", "`ruta`")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "ruta");
            string path = ctx.Paths.Authorize(Text(args, "ruta"));
            ct.ThrowIfCancellationRequested();
            CanReplaceProject(ctx.Session);
            var original = ctx.Session.Project;
            Completed(await ctx.Session.OpenProjectAsync(path, project =>
            {
                // Durante la lectura se puede editar, abrir una sala o cancelar la orden.
                ct.ThrowIfCancellationRequested();
                AgentDispatcher.EnsureWritable(ctx.Session);
                if (!ReferenceEquals(original, ctx.Session.Project))
                    throw new AgentException(AgentErrorCodes.ProjectChanged, "El proyecto abierto cambió durante la lectura.");
                CanReplaceProject(ctx.Session);
                AuthorizeProjectPaths(project, ctx.Paths);
                ct.ThrowIfCancellationRequested();
            }), "No se pudo abrir el proyecto.");
            return new JsonObject { ["proyecto"] = ProjectInfo(ctx) };
        },
    };

    private static AgentOrder SaveProjectOrder() => new("proyecto.guardar", AgentOrderKind.Action, "Guarda el proyecto en un archivo.",
        "`ruta?` (obligatoria si el proyecto no tiene archivo)")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "ruta");
            string? requested = OptionalText(args, "ruta");
            string path = requested ?? ctx.Session.FilePath
                ?? throw ArgumentsError("Falta «ruta»: el proyecto todavía no tiene archivo.");
            if (requested is null && VisiblePath(ctx, path) is null)
            {
                throw new AgentException(AgentErrorCodes.OutsideFolder, "El archivo del proyecto no está en una carpeta autorizada para agentes.");
            }

            path = ctx.Paths.Authorize(ProjectPaths.WithProjectExtension(ctx.Paths.Authorize(path)));
            bool sameFile = string.Equals(path, ctx.Session.FilePath, StringComparison.OrdinalIgnoreCase);
            if (sameFile && !ctx.Confirmed && await ctx.Session.ChangedOnDiskAsync())
            {
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, "El proyecto cambió en disco desde que se abrió o guardó; confirma para reemplazarlo.");
            }
            if (File.Exists(path) && !string.Equals(path, ctx.Session.FilePath, StringComparison.OrdinalIgnoreCase) && !ctx.Confirmed)
            {
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, $"Reemplazar el archivo «{path}».");
            }

            if (!string.Equals(path, ctx.Session.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                AuthorizeProjectPaths(ctx.Session.Project.Clone(), ctx.Paths); // Validar la copia no altera el proyecto vivo si se rechaza una ruta.
            }

            ct.ThrowIfCancellationRequested();
            bool saved = await (sameFile && ctx.Confirmed ? ctx.Session.SaveOverAsync() : ctx.Session.SaveAsAsync(path));
            if (!saved && sameFile && !ctx.Confirmed && await ctx.Session.ChangedOnDiskAsync())
            {
                // Cambió entre la comprobación y la escritura: la sesión no lo pisó.
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, "El proyecto cambió en disco desde que se abrió o guardó; confirma para reemplazarlo.");
            }

            Completed(saved, "No se pudo guardar el proyecto.");
            return PathInfo(ctx, ctx.Session.FilePath!);
        },
    };
}
