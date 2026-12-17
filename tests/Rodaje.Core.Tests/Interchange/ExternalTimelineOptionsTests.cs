using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Otio;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

public sealed class ExternalTimelineOptionsTests
{
    [Fact]
    public void Without_global_time_an_otio_clip_sets_the_rate_and_selects_the_active_media_reference()
    {
        const string json = """
            {
              "OTIO_SCHEMA":"Timeline.1", "name":"Noticias", "metadata":{"timecode":"mal escrito"},
              "tracks":{"OTIO_SCHEMA":"Stack.1","children":[
                {"OTIO_SCHEMA":"Track.1","kind":"Video","children":[
                  {"OTIO_SCHEMA":"Gap.1"},
                  {"OTIO_SCHEMA":"Clip.2","name":"Puente",
                   "source_range":{"start_time":{"value":50,"rate":25},"duration":{"value":75,"rate":25}},
                   "media_references":{
                     "low":{"OTIO_SCHEMA":"ExternalReference.1","target_url":"puente_proxy.mov"},
                     "high":{"OTIO_SCHEMA":"ExternalReference.1","target_url":"puente.mov"}
                   },
                   "active_media_reference_key":"high",
                   "effects":[{"OTIO_SCHEMA":"Effect.1","effect_name":"Filmic"},
                              {"OTIO_SCHEMA":"LinearTimeWarp.1","time_scalar":-1.5}]}
                ]}
              ]}
            }
            """;
        var report = new InterchangeReport();
        TimelineDraft draft = InterchangeFiles.ReadDraft(json, InterchangeFormat.Otio, null, new InterchangeOptions(), report);
        Assert.Equal(Rational.Fps25, draft.Sequence.FrameRate);
        Assert.Null(draft.Sequence.StartTimecode);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Rounding, Severity: IssueSeverity.Approximate }
            && i.Message.Contains("mal escrito", StringComparison.Ordinal));
        Clip clip = Assert.Single(Assert.Single(draft.Sequence.VideoTracks).Clips);
        Assert.Equal(Time.Zero, clip.Start);
        Assert.Equal(Time.FromSeconds(2), clip.SourceIn);
        Assert.Equal(Time.FromSeconds(3), clip.Duration);
        Assert.Equal(Time.FromSeconds(6.5), clip.SourceOut);
        Assert.True(clip.Speed!.Reverse);
        Assert.Equal(new Rational(3, 2), clip.Speed.Rate);
        Assert.Equal("puente.mov", draft.Project.GetMedia(clip.MediaId).Path);
    }

    [Fact]
    public void Timeline_without_clips_or_rate_uses_24_fps_and_an_invalid_default_timecode_falls_back_to_zero()
    {
        TimelineDraft draft = OtioReader.Read("""{"OTIO_SCHEMA":"Timeline.1","name":"Vacía"}""",
            null, new InterchangeOptions(), new InterchangeReport());
        Assert.Equal(Rational.Fps24, draft.Sequence.FrameRate);
        var options = new InterchangeOptions { DefaultStartTimecode = "inválido" };
        TimelineDraft standard = OtioFidelity.ProjectWithoutMetadata(draft.Project, draft.Sequence, options, new InterchangeReport());
        Assert.Equal("00:00:00:00", standard.Sequence.StartTimecode);
        Assert.Null(draft.Sequence.StartTimecode);
    }

    [Theory]
    [InlineData(25.0002, 25L, 1L)]
    [InlineData(48.0001, 48L, 1L)]
    [InlineData(47.952, 48000L, 1001L)]
    [InlineData(119.88012, 120000L, 1001L)]
    public void External_frame_rates_keep_the_nearest_rational_without_shifting_a_frame(double decimalRate, long num, long den)
    {
        Rational fps = OtioTime.NormalizeRate(decimalRate, null);
        Assert.Equal(new Rational(num, den), fps);
        Time time = OtioTime.RationalTimeToTime(1000, decimalRate, null);
        Assert.Equal(1000, OtioTime.TimeToRationalTime(time, fps).Value, 6);
    }

    [Fact]
    public void Excessive_time_values_are_reported_and_unusable_speed_defaults_to_normal()
    {
        var error = Assert.Throws<InterchangeException>(() => OtioTime.RationalTimeToTime(1e13, 25, null));
        Assert.IsType<OverflowException>(error.InnerException);
        Assert.Equal(new Rational(1, 1), OtioTime.RationalFromDouble(double.NaN));
        Assert.Equal(new Rational(1, 1), OtioTime.RationalFromDouble(0));
    }

    [Fact]
    public void Marker_colors_use_the_nearest_available_swatch_and_an_explicit_fallback()
    {
        Assert.Equal("ORANGE", OtioColor.ToOtioColor("#FEA600"));
        Assert.Equal("#FFA500", OtioColor.FromOtioColor(" orange "));
        Assert.Equal("GREEN", OtioColor.ToOtioColor("#FFAA"));
        Assert.Equal("#00FF00", OtioColor.FromOtioColor(" "));
    }

    [Theory]
    [InlineData("video")]
    [InlineData("asset-clip")]
    public void Disabled_fcpxml_container_keeps_exactly_one_disabled_video_with_its_original_media(string element)
    {
        string xml = $"""
            <fcpxml><resources><asset id="original" hasVideo="1" hasAudio="1" duration="5s">
            <media-rep src="puente.mov"/></asset></resources>
            <sequence><spine><clip enabled="0" duration="2s">
              <{element} ref="original" duration="2s"/>
              <audio ref="original" lane="-1" duration="2s"/>
            </clip></spine></sequence></fcpxml>
            """;
        TimelineDraft draft = InterchangeFiles.ReadDraft(xml, InterchangeFormat.Fcpxml, null, new InterchangeOptions(), new InterchangeReport());
        Clip container = Assert.Single(Assert.Single(draft.Sequence.VideoTracks).Clips);
        Assert.Equal("original", container.MediaId);
        Assert.False(container.Enabled);
        Assert.Equal("puente.mov", draft.Project.GetMedia(container.MediaId).Path);
        Assert.Equal(Time.FromSeconds(2), container.Duration);
        Clip sound = Assert.Single(Assert.Single(draft.Sequence.AudioTracks).Clips);
        Assert.Equal("original", sound.MediaId);
        Assert.False(sound.Enabled);
    }
}
