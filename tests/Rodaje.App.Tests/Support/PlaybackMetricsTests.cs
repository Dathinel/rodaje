using System.Diagnostics;
using Rodaje.App.Diagnostics;

namespace Rodaje.App.Tests.Support;

public sealed class PlaybackMetricsTests
{
    [Fact]
    public void Ordinary_editing_keeps_startup_milestones_without_accumulating_per_frame_or_edit_samples()
    {
        var metrics = new Metrics();
        metrics.Milestone("primer_cuadro");
        for (int i = 1; i <= 10_000; i++)
        {
            metrics.Presented(true, i, 16, 1, 1);
            metrics.GpuCompose(4);
            metrics.EditToPresent(12, 2);
            metrics.Note("detalle");
        }

        string report = metrics.Report([]);
        Assert.True(metrics.HasMilestone("primer_cuadro"));
        Assert.Contains("arranque.primer_cuadro_ms", report, StringComparison.Ordinal);
        Assert.DoesNotContain("n=", report, StringComparison.Ordinal);
        Assert.DoesNotContain("detalle", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagnostics_split_the_longest_refresh_and_exclude_pause_reset_and_frozen_frames()
    {
        var metrics = new Metrics { RecordSamples = true };
        long second = Stopwatch.Frequency;
        metrics.Presented(true, second, 1, 1, 1);
        metrics.Presented(true, 2 * second, 999, 1, 1);
        metrics.ResetSteadyState();
        metrics.Presented(true, 3 * second, 20, 2, 1);
        metrics.Presented(false, 4 * second, 13, 2, 2);
        metrics.Presented(true, 5 * second, 47, 1, 1);
        metrics.Presented(true, 5 * second + second / 20, 44, 2, 3);
        metrics.Presented(true, 5 * second + second / 16, 9, 1, 1);
        metrics.FreezeSteadyState();
        metrics.Presented(true, 6 * second, 10, 2, 4);
        metrics.EditToPresent(3, 1);

        string report = metrics.Report([]);
        Assert.Contains("presentacion.intervalo_ms: n=2", report, StringComparison.Ordinal);
        Assert.Contains("n.º 1, total 50.00, espera 44.00, tick 2.00, dibujo 3.00", report, StringComparison.Ordinal);
        Assert.Contains("10.0/2.0/4.0", report, StringComparison.Ordinal);
        Assert.Contains("edicion.deslizador_a_present_ms: n=1", report, StringComparison.Ordinal);
    }
}
