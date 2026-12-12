using Rodaje.App.Views.Analysis;

namespace Rodaje.App.Tests.Analysis;

public class AnalysisChoicesTests
{
    [Theory]
    [InlineData(true, false, false, true, false)]
    [InlineData(false, true, false, true, true)]
    [InlineData(false, false, true, true, true)]
    [InlineData(false, false, false, false, false)]
    public void RhythmRequiresAnActionAndOnlyUsesTheIntervalForEdits(bool markers, bool cut, bool fit, bool apply, bool interval)
    {
        var choices = new RhythmChoices(markers, cut, fit);
        Assert.Equal(apply, choices.CanApply(8));
        Assert.False(choices.CanApply(0));
        Assert.Equal(interval, choices.EveryEnabled);
    }

    [Fact]
    public void VadDoesNotSuggestAnUnavailableThreshold()
    {
        Assert.DoesNotContain("umbral", AnalysisChoices.NoSilence(true), StringComparison.Ordinal);
        Assert.Contains("umbral", AnalysisChoices.NoSilence(false), StringComparison.Ordinal);
        Assert.Contains("silencio mínimo", AnalysisChoices.NoSilence(true), StringComparison.Ordinal);
    }
}
