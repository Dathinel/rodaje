using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Voice;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Settings;

public class RememberedChoicesTests
{
    [Fact]
    public void OldSettingsKeepDefaults()
    {
        using var dir = new TempDirectory();
        string path = dir.File(SettingsStore.FileName);
        File.WriteAllText(path, "{\"version\":4}");
        var store = new SettingsStore(path);
        Assert.Null(store.Load());
        Assert.Equal("auto", store.Current.SubtitleLanguage);
        Assert.Equal("en", store.Current.TranslationTarget);
        Assert.Null(store.Current.VoiceOverDevice);
        Assert.True(store.Current.VoiceOverMuteTarget);
        Assert.Equal(new VoiceSettings(""), store.Current.Voice.ToSettings(""));
        Assert.Equal(0, store.Current.ViewerZoom);
        Assert.Null(store.Current.LastSubtitleExportFolder);
        Assert.Null(store.Current.LastTimelineExportFolder);
        Assert.Equal("otio", store.Current.LastTimelineExportFormat);
    }

    [Fact]
    public void ChoicesSurviveReloadWithoutTheScript()
    {
        using var dir = new TempDirectory();
        string path = dir.File(SettingsStore.FileName);
        var store = new SettingsStore(path);
        var voice = new VoiceSettings("guion privado", "es", "otra-voz", 1.5, -2, 0.8, 0.3);
        store.Current.SubtitleLanguage = "es";
        store.Current.TranslationTarget = "fr";
        store.Current.VoiceOverDevice = "microfono-ausente";
        store.Current.VoiceOverMuteTarget = false;
        store.Current.Voice.CopyFrom(voice);
        store.Current.ViewerZoom = 1;
        Assert.True(store.SaveIfChanged());
        Assert.False(store.SaveIfChanged());
        Assert.DoesNotContain("guion privado", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.DoesNotContain("\"text\"", File.ReadAllText(path), StringComparison.Ordinal);

        var loaded = new SettingsStore(path);
        Assert.Null(loaded.Load());
        Assert.Equal("es", loaded.Current.SubtitleLanguage);
        Assert.Equal("fr", loaded.Current.TranslationTarget);
        Assert.Equal("microfono-ausente", loaded.Current.VoiceOverDevice);
        Assert.False(loaded.Current.VoiceOverMuteTarget);
        Assert.Equal(voice with { Text = "" }, loaded.Current.Voice.ToSettings(""));
        Assert.Equal(1, loaded.Current.ViewerZoom);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.5, 0.5)]
    [InlineData(1, 1)]
    [InlineData(-1, 0)]
    [InlineData(0.75, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    public void ZoomOnlyAcceptsTheThreeChoices(double value, double expected)
    {
        var settings = new AppSettings { ViewerZoom = value };
        settings.Normalize();
        Assert.Equal(expected, settings.ViewerZoom);
    }

    [Fact]
    public void VoiceValuesFitTheDialogRanges()
    {
        var preferences = new VoicePreferences { Speed = double.NaN, Pitch = 100, SentencePause = 9, CommaPause = -1 };
        preferences.Normalize();
        Assert.Equal(new VoiceSettings("", Pitch: 6, SentencePause: 2, CommaPause: 0), preferences.ToSettings(""));
    }
}
