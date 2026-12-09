using System.Text.Json.Nodes;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder ImportOrder() => new("medios.importar", AgentOrderKind.Action, "Importa archivos a la biblioteca.", "`rutas[]`")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "rutas");
            string[] paths = [.. Texts(args, "rutas").Select(ctx.Paths.Authorize)];
            ImportResult imported = await ctx.Session.ImportMediaAsync(paths, ct);
            var media = new JsonArray();
            foreach (string id in imported.MediaIds)
            {
                media.Add((JsonNode)MediaInfo(ctx, FindMedia(ctx.Session.Project, id)));
            }

            var skipped = new JsonArray();
            foreach (SkippedMedia item in imported.Skipped)
            {
                skipped.Add((JsonNode)new JsonObject { ["ruta"] = ctx.Paths.Authorize(item.Path), ["motivo"] = item.Reason });
            }

            return new JsonObject { ["medios"] = media, ["omitidos"] = skipped };
        },
    };

    private static AgentOrder RemoveMediaOrder() => new("medios.quitar", AgentOrderKind.Action, "Quita de la biblioteca un medio que no se usa.", "`medio`")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args, "medio");
            MediaRef media = FindMedia(ctx.Session.Project, Text(args, "medio"));
            if (!ctx.Confirmed)
            {
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, "Confirma que quieres quitar el medio de la biblioteca.");
            }

            ct.ThrowIfCancellationRequested();
            Completed(ctx.Session.Execute(new RemoveMediaCommand(media.Id)), "No se pudo quitar el medio; comprueba que ningún clip lo use.");
            return Task.FromResult(new JsonObject());
        },
    };
}
