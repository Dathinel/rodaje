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
                Completed(ctx.Session.Execute(new RenameProjectCommand(name)), "No se pudo poner el nombre del proyecto.");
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
            Completed(await ctx.Session.OpenProjectAsync(path, project => AuthorizeProjectPaths(project, ctx.Paths)), "No se pudo abrir el proyecto.");
            return new JsonObject { ["proyecto"] = ProjectInfo(ctx) };
        },
    };

    private static AgentOrder SaveProjectOrder() => new("proyecto.guardar", AgentOrderKind.Action, "Guarda el proyecto en un archivo.",
        "`ruta?` (obligatoria si el proyecto no tiene archivo)")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "ruta");
            string path = OptionalText(args, "ruta") ?? ctx.Session.FilePath
                ?? throw ArgumentsError("Falta «ruta»: el proyecto todavía no tiene archivo.");
            path = ctx.Paths.Authorize(ProjectPaths.WithProjectExtension(ctx.Paths.Authorize(path)));
            ct.ThrowIfCancellationRequested();
            Completed(await ctx.Session.SaveAsAsync(path), "No se pudo guardar el proyecto.");
            return new JsonObject { ["ruta"] = ctx.Paths.Authorize(ctx.Session.FilePath!) };
        },
    };
}
