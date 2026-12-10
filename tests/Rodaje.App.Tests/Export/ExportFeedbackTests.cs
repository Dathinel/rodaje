using Rodaje.App.Views.Export;
using Rodaje.Export;

namespace Rodaje.App.Tests.Export;

public sealed class ExportFeedbackTests
{
    private static ExportProgress Progress(ExportJobState state, int seconds = 61) =>
        new(state, 42, 100, 238, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(65), 0);

    [Fact]
    public void OneEncodingJobShowsItsFractionAndMixedWorkStaysIndeterminate()
    {
        Assert.Equal(0.42, ExportFeedback.Fraction(1, null, Progress(ExportJobState.Encoding)));
        Assert.Equal(0.3, ExportFeedback.Fraction(1, 0.3, null));
        Assert.Null(ExportFeedback.Fraction(2, 0.3, Progress(ExportJobState.Encoding)));
        Assert.Null(ExportFeedback.Fraction(0, null, null));
        Assert.Null(ExportFeedback.Fraction(1, null, Progress(ExportJobState.Queued)));
        Assert.Null(ExportFeedback.Fraction(1, null, Progress(ExportJobState.Preparing)));
    }

    [Theory]
    [InlineData(true, ExportJobState.Encoding, 61, true)]
    [InlineData(true, ExportJobState.Encoding, 60, false)]
    [InlineData(false, ExportJobState.Queued, 120, false)]
    [InlineData(true, ExportJobState.Completed, 120, false)]
    [InlineData(true, ExportJobState.Failed, 120, false)]
    public void ConfirmationIsOnlyForAnUnfinishedJobWithMoreThanAMinute(bool started, ExportJobState state, int seconds, bool expected) =>
        Assert.Equal(expected, ExportFeedback.ConfirmCancel(started, Progress(state, seconds)));

    [Fact]
    public void PausedQueueNoticeWinsEvenWithARunningJob()
    {
        Assert.Equal(ExportFeedback.QueueNote(true, 0), ExportFeedback.QueueNote(true, 1));
        Assert.Contains("pausa", ExportFeedback.QueueNote(true, 1), StringComparison.Ordinal);
        Assert.Contains("turno", ExportFeedback.QueueNote(false, 1), StringComparison.Ordinal);
        Assert.Empty(ExportFeedback.QueueNote(false, 0));
    }
}
