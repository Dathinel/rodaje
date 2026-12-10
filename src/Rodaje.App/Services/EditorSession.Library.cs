using Rodaje.Core.Commands;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services;

public sealed partial class EditorSession
{
    /// <summary>Quita solo medios sin uso en ninguna secuencia; todos juntos se deshacen en un paso.</summary>
    public void RemoveUnusedMedia(IEnumerable<string> mediaIds)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(mediaIds);
        HashSet<string> used = Project.Sequences.SelectMany(s => s.AllTracks).SelectMany(t => t.Clips)
            .Select(c => c.MediaId).ToHashSet(StringComparer.Ordinal);
        List<string> ids = [.. mediaIds.Distinct(StringComparer.Ordinal).Where(id => Project.FindMedia(id) is not null)];
        int skipped = ids.Count(used.Contains);
        BeginGesture("Quitar medios del proyecto");
        try
        {
            foreach (string id in ids.Where(id => !used.Contains(id)))
            {
                Execute(new RemoveMediaCommand(id));
            }
        }
        finally
        {
            EndGesture();
        }

        if (skipped > 0)
        {
            Notify(NotificationSeverity.Informational, "Medios en uso",
                skipped == 1 ? "Se conservó un medio porque está en uso." : $"Se conservaron {skipped} medios porque están en uso.");
        }
    }

    /// <summary>Añade las fichas en su orden, conservando los tramos de los subclips, en un paso.</summary>
    public void AppendMedia(IEnumerable<(string MediaId, Time? In, Time? Out)> items)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(items);
        BeginGesture("Añadir medios a la línea de tiempo");
        try
        {
            foreach ((string id, Time? start, Time? end) in items)
            {
                AppendToTimeline(id, start, end);
            }
        }
        finally
        {
            EndGesture();
        }
    }
}
