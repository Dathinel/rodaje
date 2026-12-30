using Rodaje.Core.Editing;
using Rodaje.Core.Timing;
using Rodaje.Media.Export;

namespace Rodaje.Media.Tests.Export;

public sealed class SubtitleJournalTests
{
    [Fact]
    public void Subtitles_are_registered_before_encoding_so_a_crash_can_clean_them()
    {
        using var scratch = new ExportScratch();
        var journal = new ExportJournal(scratch.Combine("registro"));
        var request = new ExportSinkRequest(scratch.Combine("subtitulos.mkv"), ExportContainer.Mkv,
            SinkRuns.Format(320, 180, ExportPixelFormat.Yuv420P), SinkEncoders.For("ffv1"), [], null, null, null, [], 1)
        {
            Metadata = new ExportMetadata
            {
                Subtitles = [new ExportSubtitleTrack("Español", [new SubtitleCue(Time.Zero, Time.FromSeconds(1), "Hola")])],
            },
        };
        using FfmpegPipeSink sink = FakeFfmpeg.Sink(new FfmpegPipeSinkOptions { Journal = journal });
        sink.Start(request, CancellationToken.None);

        string subtitle = ExportOutputGuard.TemporaryPath(request.OutputPath) + ".0.srt";
        Assert.True(File.Exists(subtitle));
        Assert.Contains(subtitle, Assert.Single(journal.Entries()).Temporaries);
    }
}
