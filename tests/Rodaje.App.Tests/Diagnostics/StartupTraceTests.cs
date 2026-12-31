using Rodaje.App.Diagnostics;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Diagnostics;

public sealed class StartupTraceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Un_registro_que_no_se_puede_escribir_cierra_con_error(bool blockedFile)
    {
        using var dir = new TempDirectory();
        string path = dir.File("no-existe/arranque.txt");
        using FileStream? held = blockedFile ? File.Open(dir.File("bloqueado.txt"), FileMode.Create, FileAccess.Write, FileShare.None) : null;
        if (held is not null) path = held.Name;
        var metrics = new Metrics();
        metrics.Milestone("interfaz_usable");
        bool closed = false;
        int exitCode = 0;

        await StartupTrace.FinishProbeAsync(metrics, path, false, () => null, () => closed = true, code => exitCode = code);

        Assert.True(closed);
        Assert.Equal(1, exitCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task El_sondeo_escribe_y_cierra_con_el_estado_del_motor(bool failed)
    {
        using var dir = new TempDirectory();
        string path = dir.File("arranque.txt");
        var metrics = new Metrics();
        metrics.Milestone("interfaz_usable");
        bool closed = false;
        int exitCode = 0;
        await StartupTrace.FinishProbeAsync(metrics, path, false, () => failed ? "falló el motor" : null, () => closed = true, code => exitCode = code);
        Assert.True(closed);
        Assert.Equal(failed ? 1 : 0, exitCode);
        Assert.Contains("interfaz_usable", File.ReadAllText(path), StringComparison.Ordinal);
        if (failed) Assert.Contains("error: falló el motor", File.ReadAllText(path), StringComparison.Ordinal);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task El_primer_cuadro_es_obligatorio_solo_si_se_pide(bool frame)
    {
        using var dir = new TempDirectory();
        var metrics = new Metrics();
        metrics.Milestone("interfaz_usable");
        if (frame) metrics.Milestone("primer_cuadro");
        int exitCode = 0;
        bool closed = false;
        await StartupTrace.FinishProbeAsync(metrics, dir.File("arranque.txt"), true, () => null,
            () => closed = true, code => exitCode = code);
        Assert.True(closed);
        Assert.Equal(frame ? 0 : 1, exitCode);
    }
}
