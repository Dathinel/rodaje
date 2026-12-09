using System.Text.Json.Nodes;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static JsonObject ProjectInfo(AgentRunContext ctx) => new()
    {
        ["nombre"] = ctx.Session.ProjectName,
        ["ruta"] = ctx.Session.FilePath is { } path ? ctx.Paths.Authorize(path) : null,
        ["modificado"] = ctx.Session.IsDirty,
    };

    private static JsonObject MediaInfo(AgentRunContext ctx, MediaRef media) => new()
    {
        ["id"] = media.Id, ["ruta"] = ctx.Paths.Authorize(media.Path), ["duracion"] = media.Duration.ToSeconds(),
    };

    private static string KindName(AgentOrderKind kind) => kind switch
    {
        AgentOrderKind.Query => "consulta",
        AgentOrderKind.Edit => "edición",
        _ => "acción",
    };

    private static AgentOrder StateOrder() => new("estado", AgentOrderKind.Query, "Describe el proyecto y la sesión.", "—")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            Sequence sequence = ctx.Session.Sequence;
            return Task.FromResult(new JsonObject
            {
                ["proyecto"] = ProjectInfo(ctx),
                ["secuencia"] = new JsonObject
                {
                    ["id"] = sequence.Id, ["ancho"] = sequence.Width, ["alto"] = sequence.Height,
                    ["fps"] = sequence.FrameRate.ToDouble(), ["duracion"] = sequence.Duration.ToSeconds(),
                },
                ["puedeDeshacer"] = ctx.Session.History.CanUndo, ["puedeRehacer"] = ctx.Session.History.CanRedo,
                ["ocupado"] = ctx.Session.IsBusy, ["apiVersion"] = ApiVersion,
            });
        },
    };

    private static AgentOrder SequenceOrder() => new("secuencia", AgentOrderKind.Query, "Enumera pistas, clips, efectos, transiciones y medios.", "—")
    {
        Run = (ctx, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            var tracks = new JsonArray();
            foreach (Track track in ctx.Session.Sequence.AllTracks)
            {
                var clips = new JsonArray();
                foreach (Clip clip in track.Clips)
                {
                    var effects = new JsonArray();
                    foreach (EffectInstance effect in clip.Effects)
                    {
                        effects.Add((JsonNode)new JsonObject { ["id"] = effect.Id, ["tipo"] = effect.Type });
                    }

                    clips.Add((JsonNode)new JsonObject
                    {
                        ["id"] = clip.Id, ["medio"] = clip.MediaId, ["inicio"] = clip.Start.ToSeconds(),
                        ["fin"] = clip.End.ToSeconds(), ["efectos"] = effects,
                    });
                }

                var transitions = new JsonArray();
                foreach (TransitionInstance transition in track.Transitions)
                {
                    transitions.Add((JsonNode)new JsonObject
                    {
                        ["id"] = transition.Id, ["tipo"] = transition.Type, ["desde"] = transition.From,
                        ["hasta"] = transition.To, ["duracion"] = transition.Duration.ToSeconds(),
                    });
                }

                tracks.Add((JsonNode)new JsonObject
                {
                    ["id"] = track.Id, ["tipo"] = track.Kind == TrackKind.Video ? "video" : "audio",
                    ["clips"] = clips, ["transiciones"] = transitions,
                });
            }

            var media = new JsonArray();
            foreach (MediaRef item in ctx.Session.Project.Media)
            {
                media.Add((JsonNode)MediaInfo(ctx, item));
            }

            return Task.FromResult(new JsonObject { ["pistas"] = tracks, ["medios"] = media });
        },
    };

    private static AgentOrder OrdersOrder() => new("ordenes", AgentOrderKind.Query, "Lista las órdenes disponibles.", "—")
    {
        Run = (_, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            var orders = new JsonArray();
            foreach (AgentOrder order in Orders)
            {
                orders.Add((JsonNode)new JsonObject
                {
                    ["nombre"] = order.Name, ["clase"] = KindName(order.Kind), ["resumen"] = order.Summary, ["argumentos"] = order.Arguments,
                });
            }

            return Task.FromResult(new JsonObject { ["ordenes"] = orders });
        },
    };
}
