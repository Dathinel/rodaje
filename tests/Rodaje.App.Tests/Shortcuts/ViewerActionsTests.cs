using Rodaje.App.Services.Shortcuts;

namespace Rodaje.App.Tests.Shortcuts;

public class ViewerActionsTests
{
    [Theory]
    [InlineData(PlayerShortcuts.Scopes)]
    [InlineData(PlayerShortcuts.Compare)]
    [InlineData(PlayerShortcuts.SafeAreas)]
    public void ViewerActionsCanBeAssignedWithoutFactoryConflicts(string id)
    {
        ShortcutRegistry registry = ShortcutCatalog.CreateRegistry(ShortcutPreset.Rodaje);
        Assert.NotNull(registry.Find(id));
        Assert.Empty(registry.GetKeys(id));
        KeyChord chord = KeyChord.Parse("Ctrl+Alt+F12");
        registry.Rebind(id, chord);
        Assert.Equal(id, registry.FindAction(chord));
        Assert.Equal(chord.ToString(), registry.GetKeyText(id));
        Assert.Empty(registry.FindConflicts());
    }
}
