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
            Completed(imported.MediaIds.Count > 0 || imported.Skipped.Count > 0, "No se importó ningún medio: se canceló la importación o cambió el proyecto.");
            var media = new JsonArray();
            foreach (string id in imported.MediaIds)
            {
                media.Add((JsonNode)MediaInfo(ctx, FindMedia(ctx.Session.Project, id)));
            }

            var skipped = new JsonArray();
            foreach (SkippedMedia item in imported.Skipped)
            {
                JsonObject info = PathInfo(ctx, item.Path);
                // El diagnóstico del lector puede incluir rutas internas de FFmpeg o del sistema.
                info["motivo"] = "No se pudo leer el archivo o incorporarlo al proyecto.";
                skipped.Add((JsonNode)info);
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
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, $"Quitar «{Path.GetFileName(media.Name)}» de la biblioteca.");
            }

            ct.ThrowIfCancellationRequested();
            Completed(ctx.Session.ExecuteForResult(new RemoveMediaCommand(media.Id)));
            return Task.FromResult(new JsonObject());
        },
    };
}
