using Rodaje.Export;

namespace Rodaje.App.Views.Export;

internal static class ExportFeedback
{
    public static double? Fraction(int active, double? actionProgress, ExportProgress? export) => active == 1
        ? actionProgress ?? (export is { State: ExportJobState.Encoding } progress ? progress.Fraction : null)
        : null;

    public static bool ConfirmCancel(bool started, ExportProgress progress) =>
        started && !progress.State.IsFinished() && progress.Elapsed > TimeSpan.FromMinutes(1);

    public static string QueueNote(bool paused, int active) => paused
        ? "La cola está en pausa: esta exportación esperará hasta que la reanudes en Trabajos."
        : active > 0 ? "Hay otra exportación en curso: esta esperará su turno." : "";
}
