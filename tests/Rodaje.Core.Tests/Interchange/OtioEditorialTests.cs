using System.Text.Json.Nodes;
using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Otio;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

/// <summary>Compara el montaje propio con la lectura de los campos estándar que recibe otro editor.</summary>
public sealed class OtioEditorialTests
{
    private static Time F(long frames) => Time.FromFrames(frames, Rational.Fps25);

    private static TimelineDraft Read(string json, InterchangeReport? report = null) =>
        OtioReader.Read(json, null, new InterchangeOptions(), report ?? new InterchangeReport());

    private static TimelineDraft Build()
    {
        var media = new MediaRef
        {
            Id = "m", Name = "Café", Path = Path.GetFullPath("Café uno.mov"), HasVideo = true,
            FrameRate = Rational.Fps25, Timecode = "01:00:00:00", Width = 1920, Height = 1080, Duration = F(500),
        };
        var track = new Track
        {
            Id = "v", Kind = TrackKind.Video, Name = "Imagen",
            Clips =
            [
                new Clip { Id = "a", MediaId = media.Id, Start = F(0), SourceIn = F(15), SourceOut = F(65) },
                new Clip { Id = "b", MediaId = media.Id, Start = F(50), SourceIn = F(90), SourceOut = F(140) },
            ],
        };
        var sequence = new Sequence
        {
            Id = "s", Name = "Mi corte", FrameRate = Rational.Fps25, StartTimecode = "02:00:00:00", VideoTracks = [track],
        };
        return new TimelineDraft(new Project { Id = "p", Name = "Café", Media = [media], Sequences = [sequence] }, sequence);
    }

    private static JsonObject Export(TimelineDraft draft) =>
        JsonNode.Parse(Assert.Single(OtioWriter.Write(draft.Project, draft.Sequence, null, new InterchangeOptions())).Text)!.AsObject();

    [Theory]
    [InlineData(23.976, 24000)]
    [InlineData(29.97, 30000)]
    [InlineData(59.94, 60000)]
    public void Decimal_ntsc_rates_keep_the_exact_frame_count_after_a_long_recording(double rate, int numerator)
    {
        var report = new InterchangeReport();
        Rational normalized = OtioTime.NormalizeRate(rate, report);
        Assert.Equal(new Rational(numerator, 1001), normalized);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Rounding, Severity: IssueSeverity.Info });
        Time position = OtioTime.RationalTimeToTime(numerator * 8, rate, null);
        Assert.Equal(Time.FromSeconds(8008), position);
        Assert.Equal((numerator * 8.0, normalized.ToDouble()), OtioTime.TimeToRationalTime(position, normalized));
    }

    [Fact]
    public void Bad_start_code_uses_global_drop_frame_time_and_reports_the_approximation()
    {
        var report = new InterchangeReport();
        var draft = Read("""
            {"OTIO_SCHEMA":"Timeline.1","global_start_time":{"value":107892,"rate":29.97},"metadata":{"timecode":"no válido"}}
            """, report);
        Assert.Equal(Rational.Ntsc30, draft.Sequence.FrameRate);
        Assert.Equal("01:00:00;00", draft.Sequence.StartTimecode);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Rounding, Severity: IssueSeverity.Approximate });
        Assert.Throws<InterchangeException>(() => OtioTime.RationalTimeToTime(9e13, 25, null));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"OTIO_SCHEMA\":\"Clip.1\"}")]
    public void Non_timelines_are_rejected_instead_of_creating_a_blank_edit(string document) =>
        Assert.Throws<InterchangeException>(() => Read(document));

    [Fact]
    public void Budget_counts_the_stack_and_each_track_and_allows_an_exact_fit()
    {
        const string Json = """
            {"OTIO_SCHEMA":"Timeline.1","tracks":{"OTIO_SCHEMA":"Stack.1","children":[{"OTIO_SCHEMA":"Track.1"}]}}
            """;
        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxFileBytes = Json.Length, MaxObjects = 3 } };
        Assert.Single(OtioReader.Read(Json, null, options, new InterchangeReport()).Sequence.VideoTracks);
        options.Limits = options.Limits with { MaxObjects = 2 };
        Assert.Contains("objetos", Assert.Throws<InterchangeException>(() =>
            OtioReader.Read(Json, null, options, new InterchangeReport())).Message, StringComparison.Ordinal);
        options.Limits = options.Limits with { MaxObjects = 3, MaxFileBytes = Json.Length - 1 };
        Assert.Throws<InterchangeException>(() => OtioReader.Read(Json, null, options, new InterchangeReport()));
    }

    [Fact]
    public void Review_status_and_exact_colors_survive_the_full_file_and_standard_markers_use_the_nearest_palette()
    {
        var draft = Build();
        draft.Sequence.Markers.Add(new Marker
        {
            Id = "m1", Name = "Revisar", Time = F(13), Color = "#FC1008", Note = "Cambiar de plano",
            ReviewAuthor = "Inés", ReviewResolved = true,
        });
        draft.Sequence.Regions.Add(new Region { Id = "r1", Name = "Música", Start = F(24), End = F(58), Color = "#FCAC04", Note = "Bajar 3 dB" });
        JsonObject root = Export(draft);
        var markers = root["tracks"]!["markers"]!.AsArray();
        Assert.Equal(2, markers.Count);
        Assert.Equal("RED", markers[0]!["color"]!.GetValue<string>());
        Assert.Equal("ORANGE", markers[1]!["color"]!.GetValue<string>());
        Assert.Equal(0, markers[0]!["marked_range"]!["duration"]!["value"]!.GetValue<int>());
        Assert.Equal(34, markers[1]!["marked_range"]!["duration"]!["value"]!.GetValue<int>());
        var full = Read(root.ToJsonString()).Sequence;
        var note = Assert.Single(full.Markers);
        Assert.Equal(("Revisar", F(13), "#FC1008", "Cambiar de plano"), (note.Name, note.Time, note.Color, note.Note));
        Assert.Equal(("Inés", true), (note.ReviewAuthor, note.ReviewResolved));
        var range = Assert.Single(full.Regions);
        Assert.Equal((F(24), F(58), "#FCAC04", "Bajar 3 dB"), (range.Start, range.End, range.Color, range.Note));

        // Una aplicación ajena puede conservar los datos de cada marca, o bien quitarlos todos.
        root.Remove("metadata");
        var local = Read(root.ToJsonString()).Sequence;
        Assert.Equal("#FC1008", local.Markers.Single().Color);
        Assert.Equal("#FCAC04", local.Regions.Single().Color);
        foreach (JsonNode? marker in markers)
        {
            marker!.AsObject().Remove("metadata");
        }

        var standard = Read(root.ToJsonString()).Sequence;
        Assert.Equal("#FF0000", standard.Markers.Single().Color);
        Assert.Null(standard.Markers.Single().Note);
        Assert.Null(standard.Markers.Single().ReviewAuthor);
        Assert.False(standard.Markers.Single().ReviewResolved);
        var music = Assert.Single(standard.Regions);
        Assert.Equal(("Música", F(24), F(58), "#FFA500"), (music.Name, music.Start, music.End, music.Color));
        Assert.Null(music.Note);
        var projected = OtioFidelity.ProjectWithoutMetadata(draft.Project, draft.Sequence, new InterchangeOptions(), new InterchangeReport());
        Assert.Equal(standard.Regions.Single().Color, projected.Sequence.Regions.Single().Color);
        Assert.Equal("#FCAC04", draft.Sequence.Regions[0].Color);
    }

    [Theory]
    [InlineData(TransitionAlignment.Before, 12, 0)]
    [InlineData(TransitionAlignment.After, 0, 12)]
    [InlineData(TransitionAlignment.Center, 6, 6)]
    public void A_custom_transition_keeps_the_cut_and_offsets_across_editors(TransitionAlignment alignment, int before, int after)
    {
        var draft = Build();
        draft.Sequence.VideoTracks.Single().Transitions.Add(new TransitionInstance
        {
            Id = "t", Type = BuiltInTransitions.Wipe, From = "a", To = "b", Duration = F(12),
            Alignment = alignment, Curve = Interpolation.EaseInOut, Parameters = { ["angle"] = 90 },
        });
        JsonObject root = Export(draft);
        var transition = root["tracks"]!["children"]![0]!["children"]![1]!.AsObject();
        Assert.Equal("Custom_Transition", transition["transition_type"]!.GetValue<string>());
        Assert.Equal(before, transition["in_offset"]!["value"]!.GetValue<int>());
        Assert.Equal(after, transition["out_offset"]!["value"]!.GetValue<int>());
        var restored = Assert.Single(Read(root.ToJsonString()).Sequence.VideoTracks[0].Transitions);
        Assert.Equal(BuiltInTransitions.Wipe, restored.Type);
        Assert.Equal(90, restored.Parameters["angle"]);
        Assert.Equal(Interpolation.EaseInOut, restored.Curve);
        root.Remove("metadata");
        transition.Remove("metadata");
        var standard = Read(root.ToJsonString()).Sequence.VideoTracks[0];
        var fade = Assert.Single(standard.Transitions);
        Assert.Equal((BuiltInTransitions.Crossfade, F(12), alignment), (fade.Type, fade.Duration, fade.Alignment));
        Assert.Equal((standard.Clips[0].Id, standard.Clips[1].Id), (fade.From, fade.To));
        Assert.Equal((F(50), F(50), F(100)), (standard.Clips[0].End, standard.Clips[1].Start, standard.Clips[1].End));
        var projected = OtioFidelity.ProjectWithoutMetadata(draft.Project, draft.Sequence, new InterchangeOptions(), new InterchangeReport());
        Assert.Equal(BuiltInTransitions.Crossfade, projected.Sequence.VideoTracks[0].Transitions.Single().Type);
        transition.Remove("in_offset");
        transition.Remove("out_offset");
        Assert.Empty(Read(root.ToJsonString()).Sequence.VideoTracks[0].Transitions);
    }

    [Fact]
    public void Speed_ramp_has_a_constant_average_for_other_editors_without_changing_source_ranges()
    {
        var draft = Build();
        var original = draft.Sequence.VideoTracks[0].Clips[0];
        original.Speed = new ClipSpeed
        {
            Curve = new SpeedCurve { Span = F(50), Points = [new SpeedPoint(0, 100), new SpeedPoint(10_000, 200)] },
        };
        original.Duration = F(50);
        original.SourceOut = F(90);
        var report = new InterchangeReport();
        var fallback = OtioFidelity.ProjectWithoutMetadata(draft.Project, draft.Sequence, new InterchangeOptions(), report);
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Approximate, Kind: IssueKind.Speed });
        Assert.Equal(new Rational(3, 2), fallback.Sequence.VideoTracks[0].Clips[0].Speed!.Rate);
        Assert.Equal("01:00:00:00", fallback.Project.Media.Single().Timecode);
        JsonObject root = Export(draft);
        Assert.NotNull(Read(root.ToJsonString()).Sequence.VideoTracks[0].Clips[0].Speed!.Curve);
        root.Remove("metadata");
        var external = Read(root.ToJsonString());
        var clip = external.Sequence.VideoTracks[0].Clips[0];
        Assert.Null(clip.Speed!.Curve);
        Assert.Equal(new Rational(3, 2), clip.Speed.Rate);
        Assert.Equal((F(15), F(90), F(50)), (clip.SourceIn, clip.SourceOut, clip.Duration));
        Assert.Equal("01:00:00:00", external.Project.Media.Single().Timecode);
        Assert.Equal("02:00:00:00", external.Sequence.StartTimecode);
        Assert.NotNull(original.Speed.Curve);
    }

    [Fact]
    public void Mixed_rate_clip_markers_are_relative_to_the_source_trim_and_scaled_after_a_gap()
    {
        var report = new InterchangeReport();
        var draft = Read("""
            { "OTIO_SCHEMA":"Timeline.1", "tracks":{"OTIO_SCHEMA":"Stack.1","children":[
              {"OTIO_SCHEMA":"CustomTrack.1"},
              {"OTIO_SCHEMA":"Track.1","kind":"Audio"},
              {"OTIO_SCHEMA":"Track.1","kind":"Video","children":[
                {"OTIO_SCHEMA":"Gap.1","source_range":{"duration":{"value":25,"rate":25}}},
                {"OTIO_SCHEMA":"Clip.2","active_media_reference_key":"no-existe",
                 "media_references":{"original":{"OTIO_SCHEMA":"ExternalReference.1","target_url":"toma.mov",
                   "available_range":{"start_time":{"value":100,"rate":50},"duration":{"value":1000,"rate":50}}}},
                 "source_range":{"start_time":{"value":150,"rate":50},"duration":{"value":100,"rate":50}},
                 "markers":[
                   {"OTIO_SCHEMA":"Desconocido.1"},
                   {"OTIO_SCHEMA":"Marker.2","name":"Voz","color":"blue","marked_range":{"start_time":{"value":175,"rate":50}}},
                   {"OTIO_SCHEMA":"Marker.1","name":"Respirar","color":"otro",
                    "marked_range":{"start_time":{"value":100,"rate":25},"duration":{"value":10,"rate":50}}}
                 ]}
              ]}
            ]}}
            """, report);
        Assert.Equal(Rational.Fps25, draft.Sequence.FrameRate);
        Assert.Empty(draft.Sequence.AudioTracks.Single().Clips);
        var clip = Assert.Single(draft.Sequence.VideoTracks.Single().Clips);
        Assert.Equal((F(25), F(25), F(75)), (clip.Start, clip.SourceIn, clip.SourceOut));
        var media = draft.Project.GetMedia(clip.MediaId);
        Assert.Equal(Rational.Fps50, media.FrameRate);
        Assert.Equal("00:00:02:00", media.Timecode);
        var voice = Assert.Single(draft.Sequence.Markers);
        Assert.Equal((Time.FromSeconds(1.5), "#0000FF"), (voice.Time, voice.Color));
        var region = Assert.Single(draft.Sequence.Regions);
        Assert.Equal((F(50), F(55), "#00FF00"), (region.Start, region.End, region.Color));
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Unknown, Severity: IssueSeverity.Approximate });
    }

    [Fact]
    public void Missing_or_unknown_media_keep_their_positions_and_export_as_placeholders()
    {
        var report = new InterchangeReport();
        var draft = Read("""
            { "OTIO_SCHEMA":"Timeline.1","tracks":{"OTIO_SCHEMA":"Stack.1","children":[
              {"OTIO_SCHEMA":"Track.1","children":[
                {"OTIO_SCHEMA":"Clip.2","source_range":{"duration":{"value":25,"rate":25}}},
                {"OTIO_SCHEMA":"Clip.1","source_range":{"duration":{"value":25,"rate":25}},
                 "media_reference":{"OTIO_SCHEMA":"ReferenceUnknown.1"}},
                {"OTIO_SCHEMA":"Clip.1","source_range":{"duration":{"value":25,"rate":25}},
                 "media_reference":{"OTIO_SCHEMA":"ExternalReference.1","target_url":"https://ejemplo.invalid/no.mov"}}
              ]}]}}
            """, report);
        var clips = draft.Sequence.VideoTracks.Single().Clips;
        Assert.Equal([F(0), F(25), F(50)], clips.Select(c => c.Start));
        Assert.Equal(3, clips.Select(c => c.MediaId).Distinct().Count());
        Assert.All(draft.Project.Media, m => Assert.Empty(m.Path));
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Unknown, Severity: IssueSeverity.Approximate });
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Media, Severity: IssueSeverity.Lost });
        JsonObject root = Export(draft);
        var elements = root["tracks"]!["children"]![0]!["children"]!.AsArray();
        Assert.All(elements, element => Assert.Equal("MissingReference.1",
            element!["media_references"]!["DEFAULT_MEDIA"]!["OTIO_SCHEMA"]!.GetValue<string>()));
        root.Remove("metadata");
        Assert.Equal(F(75), Read(root.ToJsonString()).Sequence.Duration);
    }
}
