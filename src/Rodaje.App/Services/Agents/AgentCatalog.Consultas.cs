using System.Text.Json.Nodes;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static string? VisiblePath(AgentRunContext ctx, string path)
    {
        try
        {
            return ctx.Paths.Authorize(path);
        }
        catch (AgentException)
        {
            return null;
        }
    }

    private static JsonObject PathInfo(AgentRunContext ctx, string path)
    {
        string? visible = VisiblePath(ctx, path);
        var result = new JsonObject { ["ruta"] = visible };
        if (visible is null)
        {
            result["nombre"] = Path.GetFileName(path);
        }

        return result;
    }

    private static JsonObject ProjectInfo(AgentRunContext ctx)
    {
        JsonObject result = ctx.Session.FilePath is { } path ? PathInfo(ctx, path) : new JsonObject { ["ruta"] = null };
        if (!result.ContainsKey("nombre"))
        {
            result["nombre"] = ctx.Session.ProjectName;
        }

        result["id"] = ctx.Session.Project.Id;
        result["modificado"] = ctx.Session.IsDirty;
        return result;
    }

    private static JsonObject MediaInfo(AgentRunContext ctx, MediaRef media)
    {
        JsonObject result = PathInfo(ctx, media.Path);
        result["id"] = media.Id;
        result["duracion"] = media.Duration.ToSeconds();
        return result;
    }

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

    // JSON no tiene infinito: un límite abierto va como null.
    private static JsonValue? Bound(double value) => double.IsFinite(value) ? JsonValue.Create(value) : null;

    private static AgentOrder EffectsOrder() => new("efectos", AgentOrderKind.Query, "Lista los efectos y transiciones con sus parámetros.", "—")
    {
        Run = (_, args, ct) =>
        {
            CheckArguments(args);
            ct.ThrowIfCancellationRequested();
            var effects = new JsonArray();
            foreach (Rodaje.Core.Effects.EffectDefinition effect in Rodaje.Core.Effects.EffectRegistry.All)
            {
                var parameters = new JsonArray();
                foreach (Rodaje.Core.Effects.ParameterDefinition parameter in effect.Parameters)
                {
                    parameters.Add((JsonNode)new JsonObject
                    {
                        ["nombre"] = parameter.Name, ["defecto"] = parameter.DefaultValue, ["minimo"] = Bound(parameter.Minimum),
                        ["maximo"] = Bound(parameter.Maximum), ["animable"] = parameter.Animatable,
                    });
                }

                effects.Add((JsonNode)new JsonObject { ["tipo"] = effect.Type, ["transicion"] = effect.IsTransition, ["parametros"] = parameters });
            }

            return Task.FromResult(new JsonObject { ["efectos"] = effects });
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
