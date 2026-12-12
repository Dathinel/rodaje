namespace Rodaje.App.Views.Library;

/// <summary>El menú conserva la selección si se abre sobre uno de sus medios; si no, usa solo el pulsado.</summary>
public static class LibrarySelection
{
    public static List<string> TargetIds(IEnumerable<string> selectedIds, string? targetId)
    {
        ArgumentNullException.ThrowIfNull(selectedIds);
        List<string> ids = [.. selectedIds.Distinct(StringComparer.Ordinal)];
        return targetId is not null && !ids.Contains(targetId) ? [targetId] : ids;
    }
}
