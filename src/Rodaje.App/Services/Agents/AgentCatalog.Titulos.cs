using System.Text.Json;
using Rodaje.App.Services.Titles;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder TitleOrder() => new("titulo.insertar", AgentOrderKind.Edit, "Inserta un título con texto y estilo.",
        "`texto`, `t`, `duracion`, `estilo?` (el mismo JSON que `TextStyle` en el `.rodaje`)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "texto", "t", "duracion", "estilo");
            TextStyle? style = null;
            if (args.TryGetProperty("estilo", out JsonElement element))
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    throw ArgumentsError("«estilo» debe ser un objeto TextStyle del formato .rodaje.");
                }

                try
                {
                    style = element.Deserialize(ProjectJsonContext.Default.TextStyle);
                }
                catch (JsonException)
                {
                    throw ArgumentsError("«estilo» no es un TextStyle válido del formato .rodaje.");
                }
            }

            return Edits.InsertTitle(ctx.SequenceId, Seconds(args, "t", ctx.Sequence), Seconds(args, "duracion", ctx.Sequence),
                TitleStyles.NewTitle(style, Text(args, "texto")), ids: ctx.Ids);
        },
    };
}
