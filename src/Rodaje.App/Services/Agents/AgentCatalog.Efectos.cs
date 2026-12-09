using Rodaje.App.Services.Inspector;
using Rodaje.App.Services.Settings;
using Rodaje.Core.Commands;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder TransitionOrder() => new("transicion.poner", AgentOrderKind.Edit, "Pone una transición al final del clip.",
        "`clip` (al final de ese clip), `duracion?`, `tipo?`")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "duracion", "tipo");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            Time? duration = OptionalSeconds(args, "duracion", ctx.Sequence);
            string? type = OptionalText(args, "tipo");
            if (type is not null)
            {
                if (EffectRegistry.Find(type) is not { IsTransition: true })
                {
                    throw ArgumentsError($"No existe el tipo de transición «{type}».");
                }

                return Edits.AddTransition(ctx.SequenceId, clip.Id, type, duration, ctx.Ids);
            }

            TransitionPreferences defaults = ctx.Settings.Transitions;
            var preferences = new TransitionPreferences
            {
                Reference = defaults.Reference, AudioReference = defaults.AudioReference,
                Seconds = duration?.ToSeconds() ?? defaults.Seconds, Alignment = defaults.Alignment,
                Curve = defaults.Curve, Ease = defaults.Ease,
            };
            return DefaultTransition.Build(ctx.SequenceId, [clip.Id], preferences, ctx.Ids);
        },
    };

    private static AgentOrder AddEffectOrder() => new("efecto.anadir", AgentOrderKind.Edit, "Añade un efecto del registro a un clip.",
        "`clip`, `efecto` (tipo del registro)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "efecto");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            string type = Text(args, "efecto");
            if (EffectRegistry.Find(type) is not { IsTransition: false })
            {
                throw ArgumentsError($"No existe el tipo de efecto «{type}».");
            }

            return Edits.AddEffect(ctx.SequenceId, clip.Id, type, ids: ctx.Ids);
        },
    };

    private static AgentOrder ParameterOrder() => new("efecto.parametro", AgentOrderKind.Edit, "Cambia un parámetro o pone un keyframe.",
        "`clip`, `efecto` (id), `parametro`, `valor`, `t?` (con `t` pone un keyframe)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "efecto", "parametro", "valor", "t");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            string id = Text(args, "efecto");
            EffectInstance effect = clip.Effects.Find(e => e.Id == id) ?? throw ArgumentsError($"No existe el efecto «{id}» en el clip.");
            string parameter = Text(args, "parametro");
            if (EffectRegistry.Find(effect.Type)?.FindParameter(parameter) is null)
            {
                throw ArgumentsError($"No existe el parámetro «{parameter}» en el efecto.");
            }

            double value = Number(args, "valor");
            Time? at = OptionalSeconds(args, "t", ctx.Sequence);
            return at is { } t
                ? Edits.SetKeyframe(ctx.SequenceId, clip.Id, id, parameter, clip.ToEffectTime(t), value, ids: ctx.Ids)
                : Edits.SetParameter(ctx.SequenceId, clip.Id, id, parameter, value, clip.ToEffectTime(clip.Start), ids: ctx.Ids);
        },
    };
}
