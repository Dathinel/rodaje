using Rodaje.App.Services.Packages;
using Rodaje.App.Views.Plugins.Logic;
using Rodaje.Packages;

namespace Rodaje.App.Tests.Packages;

public sealed class PluginGuideTests
{
    private static readonly PackageCatalog Catalog = PackageService.LoadBundledCatalog();

    private static PluginGuide Guide(CatalogEntry source) =>
        new(new PluginEntry(source.Id, source.Kind, source.Name, source.Description, source.Repository, source.Apps, null, source), false, 0);

    [Fact]
    public void ElCatalogoEnteroOrientaInclusoSinConexion()
    {
        Assert.NotEmpty(Catalog.Entries);
        foreach (CatalogEntry entry in Catalog.Entries)
        {
            PluginGuide guide = Guide(entry);
            Assert.NotEmpty(guide.Location);
            Assert.True(guide.Matches(PluginFilter.Available, PluginGuide.Words(entry.Id)));
            Assert.False(guide.Matches(PluginFilter.Installed, []));
            Assert.False(guide.Matches(PluginFilter.Updates, []));
            Assert.False(guide.Matches(PluginFilter.MissingModels, []));
        }
    }

    [Theory]
    [InlineData("  Quitar   RUIDO ", "modulo-audio-ia")]
    [InlineData("subtitular", "modulo-subtitulos")]
    [InlineData("tipografia", "rodaje-fuentes")]
    [InlineData("narración", "modulo-voz")]
    [InlineData("quitar fondo", "modulo-vision")]
    [InlineData("raw revelar", "modulo-raw")]
    [InlineData("traducir pista", "modulo-traducir")]
    [InlineData("h265", "rodaje-codificadores-gpl")]
    public void EncuentraUnaTareaSinSaberElNombre(string text, string id)
    {
        var words = PluginGuide.Words(text);
        Assert.Equal(id, Assert.Single(Catalog.Entries, c => Guide(c).Matches(PluginFilter.All, words)).Id);
    }

    [Fact]
    public void LosPaquetesLocalesSeEncuentranPorElementoAutorYLicencia()
    {
        var manifest = new PackageManifest
        {
            FormatVersion = 1, Id = "sonidos-locales", Version = PackageVersion.Parse("1.0.0"), Kind = PackageKind.Content, Name = "Mi paquete",
            Author = "María", License = "CC0-1.0", Apps = ["rodaje"], Items = [new("paso-1", ItemKind.Sound, "Pisada en mármol")],
        };
        var package = new InstalledPackage(manifest, "c", PackageOrigin.Installed);
        var guide = new PluginGuide(new(manifest.Id, manifest.Kind, manifest.Name, "", null, manifest.Apps, package, null), false, 0);
        Assert.True(guide.Matches(PluginFilter.Installed, PluginGuide.Words("CC0 maria MARMOL")));
        Assert.False(guide.Matches(PluginFilter.Available, []));
        Assert.False(guide.Matches(PluginFilter.All, PluginGuide.Words("pisada pasto")));
    }

    [Fact]
    public void ActualizarYCompletarLosModelosNoSeExcluyen()
    {
        var manifest = new PackageManifest
        {
            FormatVersion = 1, Id = "modulo-voz", Version = PackageVersion.Parse("1.1.1"), Kind = PackageKind.Module, Name = "Voz",
            Author = "Equipo", License = "MIT", Apps = ["rodaje"], Module = new("sintesis.exe", 1, ["sintetizar"]),
        };
        var package = new InstalledPackage(manifest, "c", PackageOrigin.Bundled);
        var guide = new PluginGuide(new(manifest.Id, manifest.Kind, manifest.Name, "", null, manifest.Apps, package, null), true, 80);
        Assert.True(guide.Matches(PluginFilter.Updates, PluginGuide.Words("sintetizar")));
        Assert.True(guide.Matches(PluginFilter.MissingModels, PluginGuide.Words("leer")));
        Assert.False(guide.Matches(PluginFilter.MissingModels, PluginGuide.Words("fondo")));
    }
}
