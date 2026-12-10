using System.Text.Json.Nodes;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder JobStateOrder() => new("trabajo.estado", AgentOrderKind.Query, "Consulta una exportación.", "`id`")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args, "id");
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(JobInfo(ctx, ctx.Jobs.State(Text(args, "id"))));
        },
    };

    private static AgentOrder JobsOrder() => new("trabajos", AgentOrderKind.Query, "Lista las exportaciones por orden de creación.", "—")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            JsonObject result = ctx.Jobs.List();
            foreach (JsonNode? item in result["trabajos"]!.AsArray()) JobInfo(ctx, item!.AsObject());
            return Task.FromResult(result);
        },
    };

    private static AgentOrder CancelJobOrder() => new("trabajo.cancelar", AgentOrderKind.Action, "Cancela una exportación en curso.", "`id`")
    {
        Run = CancelJobAsync,
    };

    private static async Task<JsonObject> CancelJobAsync(AgentRunContext ctx, System.Text.Json.JsonElement args, CancellationToken ct)
    {
        CheckArguments(args, "id");
        ct.ThrowIfCancellationRequested();
        return JobInfo(ctx, await ctx.Jobs.CancelAsync(Text(args, "id")));
    }

    private static JsonObject JobInfo(AgentRunContext ctx, JsonObject result)
    {
        if ((string?)result["ruta"] is { } path)
        {
            JsonObject visible = PathInfo(ctx, path);
            result["ruta"] = visible["ruta"]?.DeepClone();
            if (visible["nombre"] is { } name) result["nombre"] = name.DeepClone();
        }
        return result;
    }
}
