using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Packages;
using Rodaje.Packages.Content;

namespace Rodaje.App.Services.MotionTemplates;

/// <summary>La clase de plantilla la decide el documento validado, no el texto arrastrado.</summary>
public static class TemplateDrops
{
    /// <summary>Leer fuera de la interfaz una sola vez al entrar en la línea de tiempo.</summary>
    public static Task<MotionTemplateEntry?> ReadAsync(PackageScan installed, string? reference)
    {
        ArgumentNullException.ThrowIfNull(installed);
        return !PackageReference.TryParse(reference ?? "", out PackageReference? parsed)
            || installed.Find(parsed.PackageId)?.Manifest.FindItem(parsed.ItemId, ItemKind.MotionTemplate) is null
            ? Task.FromResult<MotionTemplateEntry?>(null)
            : Task.Run(() => MotionTemplateCatalog.Find(installed, reference));
    }

    /// <summary>Solo una transición de plantilla se puede aplicar al corte entre dos clips.</summary>
    public static string? TransitionReference(MotionTemplateEntry? entry) =>
        entry is { Kind: TemplateKind.Transition } ? entry.Reference : null;

    /// <summary>El efecto va al clip de video bajo el puntero, aunque haya otro seleccionado.</summary>
    public static Clip? EffectTarget(Track? track, Time at) =>
        track is { Kind: TrackKind.Video, Locked: false, Role: null } ? track.ClipAt(at) : null;

    /// <summary>El título cabe si la pista tiene libre toda su duración.</summary>
    public static bool FitsIn(Track? track, Time at, double durationSeconds)
    {
        if (track is null)
        {
            return false;
        }

        Time end = at + Time.FromSeconds(durationSeconds);
        return !track.Clips.Exists(c => c.Start < end && c.End > at);
    }
}
