using Rodaje.App.Services.Shortcuts;

namespace Rodaje.App.Tests.Transcription;

public sealed class TranscriptMenuTests
{
    [Theory]
    [InlineData(TranscriptShortcuts.Delete, "Supr")]
    [InlineData(TranscriptShortcuts.Lift, "Retroceso")]
    [InlineData(TranscriptShortcuts.Cut, "Ctrl+X")]
    [InlineData(TranscriptShortcuts.Paste, "Ctrl+V")]
    [InlineData(TranscriptShortcuts.AssignSpeaker + "9", "Alt+9")]
    public void MenuLabelsUseThePanelKeyCatalog(string action, string key) =>
        Assert.Equal("Acción · " + key, TranscriptShortcuts.MenuLabel("Acción", action));

    [Fact]
    public void SpeakersBeyondNineHaveNoInventedShortcut() =>
        Assert.Equal("Hablante 10", TranscriptShortcuts.MenuLabel("Hablante 10", TranscriptShortcuts.AssignSpeaker + "10"));
}
