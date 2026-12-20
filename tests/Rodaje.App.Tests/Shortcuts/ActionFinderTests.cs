using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Shortcuts;

namespace Rodaje.App.Tests.Shortcuts;

public sealed class ActionFinderTests
{
    [Theory]
    [InlineData("  exportar  ", ActionIds.Export)]
    [InlineData("CTRL+I", ActionIds.Import)]
    [InlineData("cache GPU", "view.preferences.performance")]
    [InlineData("proxies", "view.preferences.performance")]
    [InlineData("proxy", "view.preferences.performance")]
    [InlineData("escala acento", "view.preferences.personalization")]
    [InlineData("relieve suave en los controles", "view.preferences.personalization")]
    [InlineData("marcadores regiones", ShellShortcuts.MarkersPanel)]
    [InlineData("transcripcion", ShellShortcuts.TranscriptPanel)]
    [InlineData("MCP", "view.preferences.agents")]
    [InlineData("rele originales", "view.preferences.collaboration")]
    [InlineData("autoguardado", "view.preferences.general")]
    [InlineData("renderizar vídeo", ActionIds.Export)]
    [InlineData("cámara lenta", ActionIds.SlowDown)]
    [InlineData("split", ActionIds.Split)]
    [InlineData("tijeras", ActionIds.BladeTool)]
    [InlineData("título", ActionIds.AddText)]
    [InlineData("anidar", TimelineShortcuts.CreateCompound)]
    [InlineData("poner marca", ActionIds.AddMarker)]
    [InlineData("transcribir", ShellShortcuts.TranscriptPanel)]
    [InlineData("reversa", ActionIds.Reverse)]
    [InlineData("mute", TimelineShortcuts.MuteTrack)]
    [InlineData("render caché", TimelineShortcuts.RenderCache)]
    public void EncuentraPorNombreDescripcionOTecla(string query, string id)
    {
        Assert.Equal(id, ActionFinder.Find(ShortcutCatalog.CreateRegistry(), query, [])[0].Id);
    }

    public static IEnumerable<object[]> Acciones => ShortcutCatalog.All
        .Where(a => a.Id != ShellShortcuts.FindAction)
        .Select(a => new object[] { a.Id });

    [Theory]
    [MemberData(nameof(Acciones))]
    public void CadaAccionSeEncuentraPorSuNombreEnLosTresEstilos(string id)
    {
        foreach (ShortcutPreset preset in Enum.GetValues<ShortcutPreset>())
        {
            var registry = ShortcutCatalog.CreateRegistry(preset);
            var action = registry.Find(id)!;
            Assert.Contains(action, ActionFinder.Find(registry, action.Label, []));
        }
    }

    [Fact]
    public void NoSeLanzaASiMismoNiEligeUnComandoAlNoEncontrarNada()
    {
        ShortcutRegistry registry = ShortcutCatalog.CreateRegistry();
        Assert.DoesNotContain(ActionFinder.Find(registry, "buscar", []), a => a.Id == ShellShortcuts.FindAction);
        Assert.Empty(ActionFinder.Find(registry, "zz-orden-inexistente", []));
    }

    [Fact]
    public void LasRecientesNoSeRepitenNiSeMezclanConLaConsulta()
    {
        List<string> recent = [];
        foreach (var section in PreferenceSections.All) ActionFinder.Remember(recent, section.Id);
        ActionFinder.Remember(recent, ActionIds.Import);
        ActionFinder.Remember(recent, ActionIds.Export);
        ActionFinder.Remember(recent, ActionIds.Import);
        Assert.Equal(5, recent.Count);
        ShortcutRegistry registry = ShortcutCatalog.CreateRegistry();
        var rows = ActionFinder.Find(registry, "  ", recent);
        Assert.Equal(ActionIds.Import, rows[0].Id);
        Assert.Equal(ActionIds.Export, rows[1].Id);
        Assert.Equal(rows.Count, rows.Select(a => a.Id).Distinct().Count());
        Assert.DoesNotContain(ActionFinder.Find(registry, "contraste", recent), a => a.Id == ActionIds.Import);
    }

    [Fact]
    public void LosTresEstilosAbrenElBuscadorYSusTeclasSePuedenCambiar()
    {
        foreach (ShortcutPreset preset in Enum.GetValues<ShortcutPreset>())
        {
            ShortcutRegistry registry = ShortcutCatalog.CreateRegistry(preset);
            Assert.Equal(ShellShortcuts.FindAction, registry.FindAction(KeyChord.Parse("Ctrl+Mayús+P")));
            registry.Rebind(ActionIds.Export, KeyChord.Parse("Ctrl+Alt+Mayús+E"));
            Assert.Equal(ActionIds.Export, Assert.Single(ActionFinder.Find(registry, "Ctrl+Alt+Mayús+E", [])).Id);
        }
    }

    [Fact]
    public void LasFijadasVanAntesDeLasRecientesSinAlterarUnaBusqueda()
    {
        var finder = new ActionFinder(ShortcutCatalog.CreateRegistry());
        string[] pinned = [ActionIds.Export, ActionIds.GoToTime, ActionIds.Import];
        string[] recent = [ActionIds.GoToTime, ActionIds.Undo, ActionIds.Export];
        var all = finder.Find("", recent, pinned);
        Assert.Equal([.. pinned, ActionIds.Undo], all.Take(4).Select(row => row.Id));
        Assert.Distinct(all.Select(row => row.Id));
        Assert.Equal(ActionIds.Split, finder.Find("split", recent, pinned)[0].Id);
        Assert.Equal(ActionIds.Import, finder.Find("Ctrl+I", recent, pinned)[0].Id);
        Assert.Empty(finder.Find("zz-inexistente", recent, pinned));
        Assert.Equal(ActionIds.Undo, finder.Find(null, [ActionIds.Undo], [])[0].Id);
    }

    [Fact]
    public void ElIndiceRespetaLaTeclaRealYElPerfilQueSeAbreDespues()
    {
        var registry = ShortcutCatalog.CreateRegistry();
        var finder = new ActionFinder(registry);
        Assert.Equal(ActionIds.Import, Assert.Single(finder.Find("CTRL+I", [], [])).Id);
        registry.Rebind(ActionIds.Import, KeyChord.Parse("Ctrl+Alt+Mayús+I"), replacing: KeyChord.Parse("Ctrl+I"));
        var reopened = new ActionFinder(registry);
        Assert.DoesNotContain(reopened.Find("Ctrl+I", [], []), a => a.Id == ActionIds.Import);
        Assert.Equal(ActionIds.Import, Assert.Single(reopened.Find("Ctrl+Alt+Mayús+I", [], [])).Id);
    }
}
