using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Shell;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Shell;

public sealed class DiagnosticCleanupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Un_informe_que_no_se_puede_escribir_no_interrumpe_el_cierre(bool locked)
    {
        using var dir = new TempDirectory();
        using FileStream? held = locked ? File.Open(dir.File("bloqueado.txt"), FileMode.Create, FileAccess.Write, FileShare.None) : null;
        Assert.False(MeasurementRun.WriteReport(held?.Name ?? dir.File("no-existe/medidas.txt"), "medidas"));
        Assert.True(MeasurementRun.WriteReport(dir.File("medidas.txt"), "medidas\néxito"));
        Assert.Equal("medidas\néxito", File.ReadAllText(dir.File("medidas.txt")));
    }

    [Fact]
    public async Task Una_captura_fallida_restaura_los_atajos_y_la_pasada_siguiente()
    {
        using var dir = new TempDirectory();
        var registry = ShortcutCatalog.CreateRegistry();
        var store = new ShortcutStore(dir.File(ShortcutStore.FileName));
        registry.Changed += (_, _) => store.Save(registry);
        var chord = new KeyChord(0x4A, KeyModifiers.Control | KeyModifiers.Shift);
        await Assert.ThrowsAsync<IOException>(() => SelfTestRun.RestoreShortcutsAfterAsync(registry, () =>
        {
            registry.Rebind(ActionIds.AddMarker, chord);
            throw new IOException("Falló la captura.");
        }));
        Assert.Null(registry.FindOwner(chord));
        var reloaded = ShortcutCatalog.CreateRegistry();
        Assert.Null(store.Load(reloaded));
        Assert.Null(reloaded.FindOwner(chord));
    }
}
