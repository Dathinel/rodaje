using Rodaje.Core.Model;

namespace Rodaje.App.Views.Timeline;

/// <summary>El rango de Mayús+clic: los clips de una pista entre el último pulsado (ancla) y el de ahora.</summary>
public static class ClipRange
{
    /// <summary>
    /// Los clips de la pista de <paramref name="clickedId"/> desde el ancla hasta él, los dos incluidos y en el orden de la
    /// pista; <c>null</c> si no hay ancla, ya no existe o está en otra pista (Mayús+clic vale entonces por un clic normal).
    /// </summary>
    public static IReadOnlyList<string>? Between(Sequence sequence, string? anchorId, string clickedId)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        if (anchorId is null || sequence.FindClip(clickedId) is not { } clicked)
        {
            return null;
        }

        List<Clip> clips = clicked.Track.Clips;
        int anchor = clips.FindIndex(c => c.Id == anchorId);
        if (anchor < 0)
        {
            return null;
        }

        int end = clips.IndexOf(clicked.Clip);
        int first = Math.Min(anchor, end);
        return [.. clips.Skip(first).Take(Math.Abs(anchor - end) + 1).Select(c => c.Id)];
    }

    /// <summary>
    /// El ancla tras pulsar <paramref name="clickedId"/>: Mayús+clic con rango extiende sin moverla, como en cualquier
    /// lista; cualquier otro clic (también Mayús+clic en otra pista, que vale por uno normal) la lleva al pulsado.
    /// </summary>
    public static string AnchorAfter(Sequence sequence, string? anchorId, string clickedId, bool shift) =>
        shift && Between(sequence, anchorId, clickedId) is not null ? anchorId! : clickedId;
}
