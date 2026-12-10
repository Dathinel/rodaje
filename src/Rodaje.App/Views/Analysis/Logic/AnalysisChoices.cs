namespace Rodaje.App.Views.Analysis;

internal sealed record RhythmChoices(bool Markers = true, bool Cut = false, bool Fit = false, int EveryIndex = 2)
{
    public bool EveryEnabled => Cut || Fit;

    public bool CanApply(int beats) => beats > 0 && (Markers || Cut || Fit);
}

internal static class AnalysisChoices
{
    public static string NoSilence(bool useVad) => useVad
        ? "No se encontró ningún silencio con estos ajustes: acorta el silencio mínimo o reduce el margen."
        : "No se encontró ningún silencio con estos ajustes: sube el umbral o acorta el silencio mínimo.";
}
