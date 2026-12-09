using Rodaje.App.Services.Inspector;
using Rodaje.App.Services.Settings;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder TransitionOrder() => new("transicion.poner", AgentOrderKind.Edit, "Pone una transición al final del clip.",
        "`clip` (corte sin hueco al final de ese clip), `duracion?` (al menos un cuadro), `tipo?` (también actualizan una transición existente)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "duracion", "tipo");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            if (args.TryGetProperty("duracion", out _) && SourceSeconds(args, "duracion") < Time.FromFrames(1, ctx.Sequence.FrameRate))
            {
                throw ArgumentsError("La duración de la transición debe ser de al menos un cuadro.");
            }

            Time? duration = OptionalSeconds(args, "duracion", ctx.Sequence);
            string? type = OptionalText(args, "tipo");
            if (type is not null && EffectRegistry.Find(type) is not { IsTransition: true })
            {
                throw ArgumentsError($"No existe el tipo de transición «{type}».");
            }

            TransitionPreferences defaults = ctx.Settings.Transitions;
            var preferences = new TransitionPreferences
            {
                Reference = defaults.Reference, AudioReference = defaults.AudioReference,
                Seconds = duration?.ToSeconds() ?? defaults.Seconds, Alignment = defaults.Alignment,
                Curve = defaults.Curve, Ease = defaults.Ease,
            };
            return new SequenceEditCommand("Poner transición", ctx.SequenceId, edit =>
            {
                Track track = edit.Sequence.FindClip(clip.Id)!.Value.Track;
                int index = track.Clips.FindIndex(c => c.Id == clip.Id);
                if (index + 1 >= track.Clips.Count || track.Clips[index + 1].Start != track.Clips[index].End)
                {
                    throw new EditException("Una transición va entre dos clips seguidos, sin hueco entre ellos.");
                }

                TransitionInstance? before = track.TransitionFrom(clip.Id)?.Clone();
                IReadOnlyList<string> created;
                if (type is null && before is not null)
                {
                    created = [before.Id]; // Sin «tipo» una transición que ya existe conserva el suyo.
                }
                else if (type is null)
                {
                    SequenceEditCommand command = DefaultTransition.Build(ctx.SequenceId, [clip.Id], preferences, edit.Ids);
                    command.Apply(edit.Project);
                    created = command.CreatedIds;
                }
                else if (before is null)
                {
                    created = [TransitionEdits.AddTransition(edit, clip.Id, type, duration)];
                }
                else
                {
                    TransitionEdits.SetType(edit, before.Id, type);
                    created = [before.Id];
                }

                if (before is not null)
                {
                    if (duration is { } length)
                    {
                        TransitionEdits.SetDuration(edit, before.Id, length);
                    }

                    if (SequenceSnapshot.TransitionStateEquals(before, track.TransitionFrom(clip.Id)!))
                    {
                        throw new EditException("La transición ya tiene los valores pedidos.");
                    }
                }

                return created;
            }, ctx.Ids);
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
        "`clip`, `efecto` (id), `parametro`, `valor` (acotado a los límites del parámetro), `t?` (con `t` pone un keyframe; sin `t`, si ya está animado, lo pone al inicio del clip)")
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
