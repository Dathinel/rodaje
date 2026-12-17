using Rodaje.App.Services.Titles;
using Rodaje.App.Views.Export;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Offline;
using Rodaje.Export;
using Rodaje.Media.Export;
using T = Rodaje.Core.Model.BuiltInEffects.TransformParameters;

namespace Rodaje.App.Tests.Export;

public sealed class ExportReviewTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);

    private static Clip Media(string id, double start, double duration = 1, string file = "a") => new()
    {
        Id = id, MediaId = file, Start = S(start), SourceOut = S(duration),
    };

    private static Track TrackOf(params Clip[] clips) => new() { Id = "v", Kind = TrackKind.Video, Clips = [.. clips] };

    private static ExportRequest Request(params Track[] tracks) => new(new Project
    {
        Sequences = [new Sequence
        {
            Id = "s", VideoTracks = [.. tracks.Where(t => t.Kind == TrackKind.Video)],
            AudioTracks = [.. tracks.Where(t => t.Kind == TrackKind.Audio)],
        }],
        Media = [.. new[] { "a", "b" }.Select(id => new MediaRef
        {
            Id = id, Name = id, Path = $"{id}.mp4", HasVideo = true, HasAudio = true, Duration = S(12),
        })],
    }, "s", "salida.mp4", ExportPresets.YouTube1080p.Settings);

    private static ExportReview Review(ExportRequest request) => ExportReview.Analyze(request, CancellationToken.None, _ => true);

    [Fact]
    public void One_missing_file_is_checked_once_and_points_to_its_first_use_inside_the_range()
    {
        Track audio = new() { Id = "audio", Kind = TrackKind.Audio, Clips = [Media("audio1", 1, 2)] };
        Track hidden = TrackOf(Media("hidden", 1, 3, "b"));
        hidden.Hidden = true;
        Clip disabled = Media("disabled", 4, 1, "b");
        disabled.Enabled = false;
        ExportRequest request = Request(TrackOf(Media("v1", 0, 1, "b"), Media("v2", 2), Media("v3", 3), disabled), hidden, audio)
            with { Range = new ExportRange(S(1.5), S(5)) };
        int probes = 0;
        ExportReview review = ExportReview.Analyze(request, CancellationToken.None, path =>
        {
            Assert.Equal("a.mp4", Path.GetFileName(path));
            probes++;
            return false;
        });
        ReviewFinding finding = Assert.Single(review.Findings);
        Assert.Equal(1, probes);
        Assert.Equal(ReviewKind.MissingFile, finding.Kind);
        Assert.Equal("audio1", finding.ClipId);
        Assert.Equal(S(1.5), finding.Start);
        Assert.True(review.MissingAudio);
        Assert.False(review.CanMeasureAudio);
    }

    [Fact]
    public void Gaps_use_the_union_of_visible_layers_and_ignore_subframe_edges()
    {
        Track baseTrack = TrackOf(Media("first", 0), Media("second", 3), Media("third", 4.01), Media("last", 6));
        Track overlay = TrackOf(Media("bridge", 1, 2));
        Track hidden = TrackOf(Media("hidden", 5, 1));
        hidden.Hidden = true;
        ExportRequest request = Request(baseTrack, overlay, hidden);
        ReviewFinding gap = Assert.Single(Review(request).Findings);
        Assert.Equal(ReviewKind.PictureGap, gap.Kind);
        Assert.Equal(S(5.01), gap.Start);
        Assert.Equal(S(6), gap.End);
        Assert.Null(gap.ClipId);
        Assert.Empty(Review(request with { Range = new ExportRange(S(0), S(5)) }).Findings);
        Assert.Empty(Review(request with { Settings = request.Settings with { Video = null } }).Findings);
        hidden.Hidden = false;
        Assert.Empty(Review(request).Findings);
    }

    [Fact]
    public void Disabled_outputs_and_muted_tracks_do_not_probe_files()
    {
        Track muted = new() { Id = "audio", Kind = TrackKind.Audio, Muted = true, Clips = [Media("voice", 0)] };
        ExportRequest request = Request(TrackOf(Media("image", 0)), muted);
        request = request with { Settings = request.Settings with { Video = null } };
        ExportReview review = ExportReview.Analyze(request, CancellationToken.None, _ => throw new InvalidOperationException());
        Assert.False(review.CanMeasureAudio);
        Assert.Empty(review.Findings);
        muted.Muted = false;
        Assert.True(Review(request).CanMeasureAudio);
        Assert.False(Review(request with { Settings = request.Settings with { Audio = null } }).CanMeasureAudio);
    }

    [Fact]
    public void Subtitles_are_checked_in_the_visible_output_and_do_not_cover_picture_gaps()
    {
        Clip title = new()
        {
            Id = "sub", Start = S(0.5), SourceOut = S(2), Generator = SubtitleStyles.NewSubtitle("Rodaje"),
            Effects = [new EffectInstance
            {
                Id = "move", Type = BuiltInEffects.Transform,
                Parameters = new() { [T.X] = new Parameter { Value = 670 } },
            }],
        };
        Track subtitles = TrackOf(title);
        subtitles.Role = TrackRoles.Subtitles;
        ExportRequest request = Request(TrackOf(Media("a", 0), Media("b", 2)), subtitles);
        ExportReview normal = Review(request);
        Assert.Equal(1, normal.Subtitles);
        Assert.Equal(0, normal.Unmeasured);
        Assert.Equal(ReviewKind.PictureGap, Assert.Single(normal.Findings).Kind);

        ExportSettings cropped = request.Settings with
        {
            Video = request.Settings.Video! with { Width = 1080, Height = 1920, Fit = ExportFit.Crop },
        };
        ExportReview cut = Review(request with { Settings = cropped });
        Assert.Equal(2, cut.Findings.Count);
        ReviewFinding subtitle = Assert.Single(cut.Findings, f => f.Kind == ReviewKind.Subtitle);
        Assert.Equal("sub", subtitle.ClipId);
        Assert.Equal(S(1.5), subtitle.Start);
        Assert.Equal(ReviewKind.PictureGap, Assert.Single(Review(request with
        {
            Settings = cropped with { Subtitles = SubtitleExport.Embedded },
        }).Findings).Kind);
        title.Effects[0].Parameters[T.X].Value = -1100;
        Assert.Contains(Review(request).Findings, f => f.Kind == ReviewKind.Subtitle);
        title.Enabled = false;
        Assert.Equal(0, Review(request).Subtitles);
    }

    [Fact]
    public void Audio_reports_only_an_actual_overload_in_the_measured_block()
    {
        ExportReview review = Review(Request(new Track { Kind = TrackKind.Audio, Clips = [Media("a", 0)] }));
        review.IncludePeak(new MixPeakMeasurement(double.NegativeInfinity, S(0), S(1)));
        review.IncludePeak(new MixPeakMeasurement(-1, S(0.1), S(0.2)));
        Assert.Empty(review.Findings);
        review.IncludePeak(new MixPeakMeasurement(3.1, S(0.7), S(0.8)));
        ReviewFinding finding = Assert.Single(review.Findings);
        Assert.Equal(ReviewKind.AudioPeak, finding.Kind);
        Assert.Equal(S(0.7), finding.Start);
        Assert.Contains("dBTP", finding.Title, StringComparison.Ordinal);
        Assert.Contains("0:00.700", finding.Interval, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_does_not_touch_the_file_system()
    {
        ExportRequest request = Request(TrackOf(Media("x", 0)));
        Assert.Throws<OperationCanceledException>(() =>
            ExportReview.Analyze(request, new CancellationToken(true), _ => throw new InvalidOperationException()));
    }
}
