using System.Text.Json.Nodes;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder UndoOrder() => new("deshacer", AgentOrderKind.Action, "Deshace el último paso del agente.", "—")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            string? description = ctx.Session.History.UndoDescription;
            if (description?.StartsWith("Agente · ", StringComparison.Ordinal) != true)
            {
                throw new AgentException(AgentErrorCodes.NotPossible, "El último paso no pertenece al agente.");
            }

            Completed(ctx.Session.Undo(), "No se pudo deshacer el paso.");
            return Task.FromResult(new JsonObject { ["descripcion"] = description });
        },
    };

    private static AgentOrder RedoOrder() => new("rehacer", AgentOrderKind.Action, "Rehace el último paso deshecho.", "—")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            string? description = ctx.Session.History.RedoDescription;
            Completed(ctx.Session.Redo(), "No hay un paso que se pueda rehacer.");
            return Task.FromResult(new JsonObject { ["descripcion"] = description });
        },
    };
}
