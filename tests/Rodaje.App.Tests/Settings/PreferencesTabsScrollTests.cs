using System.Xml.Linq;
using Rodaje.App.Services.Settings;

namespace Rodaje.App.Tests.Settings;

/// <summary>R5 del repaso del 19-nov: en una ventana de 1440×900, Rendimiento no mostraba el tope de GB ni «Borrar el render en caché».</summary>
public sealed class PreferencesTabsScrollTests
{
    [Fact]
    public void EveryTabWithManyControlsScrolls()
    {
        string path = Path.Combine(RepositoryRoot(), "src", "Rodaje.App", "Views", "Preferences", "PreferencesView.xaml");
        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement pages = XDocument.Load(path).Descendants(ui + "Grid").Single(g => (string?)g.Attribute(x + "Name") == "Pages");
        XElement[] sections = [.. pages.Elements()];
        Assert.Equal(PreferenceSections.All.Select(s => s.Name), sections.Select(s => (string?)s.Attribute("AutomationProperties.Name")));
        Assert.All(sections, section => Assert.Equal(ui + "ScrollViewer", section.Name));
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Rodaje.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("No encuentro Rodaje.slnx subiendo desde las pruebas.");
    }
}
