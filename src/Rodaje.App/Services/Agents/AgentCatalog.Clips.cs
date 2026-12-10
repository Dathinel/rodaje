using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder AppendOrder() => new("clip.anadir", AgentOrderKind.Edit, "Añade un medio al final.",
        "`medio`, `entrada?`, `salida?` (segundos del origen; `salida` no pasa de la duración del medio)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "medio", "entrada", "salida");
            MediaRef media = FindMedia(ctx.Project, Text(args, "medio"));
            // Ajustados al cuadro, para que los cortes de la secuencia caigan en la rejilla; el final del medio no suele caer.
            Time? from = OptionalSeconds(args, "entrada", ctx.Sequence);
            Time to = OptionalSeconds(args, "salida", ctx.Sequence)
                ?? (media.IsStillImage ? Time.FromSeconds(ctx.Settings.StillImageDurationSeconds).SnapToFrame(ctx.Sequence.FrameRate) : media.Duration);
            if (!media.IsStillImage && to > media.Duration && to - media.Duration < Time.FromFrames(1, ctx.Sequence.FrameRate))
            {
                to = media.Duration;
            }
            if (to - (from ?? Time.Zero) < Time.FromFrames(1, ctx.Sequence.FrameRate)
                || (!media.IsStillImage && ((from ?? Time.Zero) >= media.Duration || to > media.Duration)))
            {
                throw ArgumentsError("La entrada y la salida deben delimitar un tramo del medio de al menos un cuadro.");
            }

            return EditorSession.BuildAppendToTimeline(ctx.Project, ctx.SequenceId, media.Id, from, to, ctx.Settings.LinkedAudioTracks, ctx.Ids)
                ?? throw new AgentException(AgentErrorCodes.NotPossible, "La secuencia no tiene una pista para este medio.");
        },
    };

    private static AgentOrder SplitOrder() => new("clip.cortar", AgentOrderKind.Edit, "Corta un clip en el instante indicado.", "`clip`, `t`")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "t");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            return Edits.Split(ctx.SequenceId, clip.Id, Seconds(args, "t", ctx.Sequence), ctx.Ids);
        },
    };

    private static AgentOrder TrimOrder() => new("clip.recortar", AgentOrderKind.Edit, "Cambia los bordes de un clip.",
        "`clip`, `inicio?`, `fin?` (al menos uno)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "inicio", "fin");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            Time? start = OptionalSeconds(args, "inicio", ctx.Sequence);
            Time? end = OptionalSeconds(args, "fin", ctx.Sequence);
            if (start is null && end is null)
            {
                throw ArgumentsError("Indica al menos «inicio» o «fin».");
            }

            var commands = new List<ICommand>();
            if (start is { } a)
            {
                commands.Add(Edits.Trim(ctx.SequenceId, clip.Id, TrimEdge.In, a - clip.Start, ctx.Ids));
            }

            if (end is { } b)
            {
                commands.Add(Edits.Trim(ctx.SequenceId, clip.Id, TrimEdge.Out, b - clip.End, ctx.Ids));
            }

            // Al desplazar ambos bordes hacia delante, alargar primero evita un recorte intermedio vacío.
            if (start >= clip.End && end > clip.End)
            {
                commands.Reverse();
            }

            return new CompositeCommand("Recortar clip", commands);
        },
    };

    private static AgentOrder MoveOrder() => new("clip.mover", AgentOrderKind.Edit, "Mueve un clip a un instante y una pista.", "`clip`, `t`, `pista?`")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clip", "t", "pista");
            Clip clip = FindClip(ctx, Text(args, "clip"));
            string? track = OptionalText(args, "pista");
            if (track is not null && !ctx.Sequence.AllTracks.Any(t => t.Id == track))
            {
                throw ArgumentsError($"No existe la pista «{track}».");
            }

            return Edits.Move(ctx.SequenceId, clip.Id, Seconds(args, "t", ctx.Sequence), track, ids: ctx.Ids);
        },
    };

    private static AgentOrder DeleteOrder() => new("clip.borrar", AgentOrderKind.Edit, "Quita clips dejando o cerrando el hueco.",
        "`clips[]` (no vacío, sin repetidos), `ripple` (obligatorio: `true` cierra el hueco)")
    {
        Build = (ctx, args) =>
        {
            CheckArguments(args, "clips", "ripple");
            string[] clips = Texts(args, "clips");
            if (clips.Length == 0 || clips.Distinct(StringComparer.Ordinal).Count() != clips.Length)
            {
                throw ArgumentsError("«clips» debe contener al menos un id y no repetir ninguno.");
            }

            foreach (string id in clips)
            {
                FindClip(ctx, id);
            }

            return Boolean(args, "ripple") ? Edits.RippleDelete(ctx.SequenceId, clips, ids: ctx.Ids) : Edits.Lift(ctx.SequenceId, clips, ctx.Ids);
        },
    };
}
