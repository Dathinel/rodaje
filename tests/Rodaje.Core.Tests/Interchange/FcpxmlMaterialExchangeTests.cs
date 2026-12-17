using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Fcpxml;
using Rodaje.Core.Interchange.Xml;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Transform = Rodaje.Core.Model.BuiltInEffects.TransformParameters;

namespace Rodaje.Core.Tests.Interchange;

public sealed class FcpxmlMaterialExchangeTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);

    private static TimelineDraft Read(string xml, InterchangeReport? report = null) =>
        FcpxmlReader.Read(xml, null, new InterchangeOptions(), report ?? new InterchangeReport());

    private static Project Interview()
    {
        var camera = new MediaRef
        {
            Id = "camera", Name = "Cámara A & B", Path = @"C:\Día 1\Cámara #2.mov", Duration = S(120),
            HasVideo = true, HasAudio = true, FrameRate = Rational.Fps25, Width = 1920, Height = 1080,
            AudioChannels = 2, SampleRate = 48000, Timecode = "01:00:00:00",
        };
        var cut = new Clip { Id = "base", MediaId = camera.Id, Start = S(2), SourceIn = S(15), SourceOut = S(23) };
        var sequence = new Sequence
        {
            Id = "s", Name = "Entrevista", FrameRate = Rational.Fps25, StartTimecode = "02:00:00:00",
            VideoTracks = [new Track { Id = "v", Name = "V1", Kind = TrackKind.Video, Clips = [cut] }],
        };
        return new Project { Id = "p", Name = "Rodaje", Sequences = [sequence], Media = [camera] };
    }

    [Fact]
    public void Connected_subtitles_and_regions_return_as_timed_markers_with_an_explicit_loss_report()
    {
        const string caption = "¿Cámara #2?\n«Sí & acción» 🎬";
        Project project = Interview();
        Sequence sequence = project.Sequences[0];
        sequence.VideoTracks.Add(new Track
        {
            Id = "subs", Kind = TrackKind.Video, Name = "ES", Role = TrackRoles.Subtitles,
            Clips = [new Clip { Id = "caption", Start = S(3.5), SourceOut = S(2), Generator = new ClipGenerator { Text = caption } }],
        });
        sequence.Regions.Add(new Region { Id = "region", Start = S(7), End = S(9), Name = "Desenlace" });
        sequence.Markers.Add(new Marker { Id = "end", Time = S(10), Name = "Fin" });
        var report = new InterchangeReport();
        TimelineDraft expected = FcpxmlFidelity.Project(project, sequence, new InterchangeOptions(), report);
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Lost, Kind: IssueKind.Title, ClipId: "caption" } && i.Time == S(3.5));
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Approximate, Kind: IssueKind.Marker } && i.Time == S(7));
        Assert.Empty(expected.Sequence.Regions);
        Assert.Single(expected.Sequence.VideoTracks);

        string xml = Assert.Single(FcpxmlWriter.Write(project, sequence, null, new InterchangeOptions())).Text;
        var imported = new InterchangeReport();
        TimelineDraft actual = Read(xml, imported);
        Assert.Contains(imported.Issues, i => i is { Kind: IssueKind.Marker, Severity: IssueSeverity.Approximate });
        Assert.Equal([caption, "Desenlace", "Fin"], actual.Sequence.Markers.Select(m => m.Name));
        Assert.Equal([S(3.5), S(7), S(10)], actual.Sequence.Markers.Select(m => m.Time));
        Assert.Equal(project.Media[0].Path, Assert.Single(actual.Project.Media).Path);
        Assert.Null(Fidelity.Difference(expected, actual));
        Assert.Equal(caption, sequence.VideoTracks[1].Clips[0].Generator!.Text);
        Assert.Single(sequence.Regions);
        Assert.Single(sequence.Markers);
    }

    [Fact]
    public void Sound_only_story_keeps_the_leading_silence_and_the_source_in_point()
    {
        Project project = Interview();
        Sequence sequence = project.Sequences[0];
        sequence.VideoTracks.Clear();
        sequence.AudioTracks.Add(new Track
        {
            Id = "a", Kind = TrackKind.Audio, Name = "A1",
            Clips = [new Clip { Id = "take", MediaId = "camera", Start = S(3), SourceIn = S(10), SourceOut = S(13) }],
        });
        string xml = Assert.Single(FcpxmlWriter.Write(project, sequence, null, new InterchangeOptions())).Text;
        XmlNode root = XmlLite.Parse(xml, InterchangeLimits.Default);
        XmlNode gap = root.Element("library")!.Element("event")!.Element("project")!.Element("sequence")!.Element("spine")!.Element("gap")!;
        Assert.Equal("6s", gap["duration"]);
        Assert.Equal("-1", gap.Element("asset-clip")!["lane"]);
        TimelineDraft actual = Read(xml);
        Assert.Empty(actual.Sequence.VideoTracks);
        Clip audio = Assert.Single(Assert.Single(actual.Sequence.AudioTracks).Clips);
        Assert.Equal(S(3), audio.Start);
        Assert.Equal(S(10), audio.SourceIn);
        Assert.Equal(S(13), audio.SourceOut);
    }

    [Theory]
    [InlineData("3603s", TransitionAlignment.Before)]
    [InlineData("3603.5s", TransitionAlignment.Center)]
    [InlineData("3604s", TransitionAlignment.After)]
    public void Dissolves_keep_their_cut_alignment_with_a_nonzero_sequence_timecode(string offset, TransitionAlignment alignment)
    {
        TimelineDraft actual = Read($"""
            <fcpxml><sequence name="Entrevista" tcStart="3600s"><spine>
              <asset-clip ref="a" offset="3600s" start="10s" duration="4s"/>
              <transition offset="{offset}" duration="1s"/>
              <asset-clip ref="b" start="0s" duration="2s" enabled="0"/>
            </spine></sequence></fcpxml>
            """);
        Assert.Equal("Entrevista", actual.Sequence.Name);
        Track track = Assert.Single(actual.Sequence.VideoTracks);
        TransitionInstance trans = Assert.Single(track.Transitions);
        Assert.Equal(alignment, trans.Alignment);
        Assert.Equal(track.Clips[0].Id, trans.From);
        Assert.Equal(track.Clips[1].Id, trans.To);
        Assert.Equal(S(4), track.Clips[1].Start);
        Assert.False(track.Clips[1].Enabled);
    }

    [Fact]
    public void Implicit_offsets_follow_the_sequence_origin_and_keep_explicit_positions()
    {
        TimelineDraft actual = Read("""
            <fcpxml><sequence tcStart="3600s"><spine>
              <gap duration="1s"/>
              <asset-clip ref="a" duration="2s"/>
              <asset-clip ref="a" offset="3610s" duration="3s"/>
              <asset-clip ref="a" duration="1s"/>
            </spine></sequence></fcpxml>
            """);
        Assert.Equal([S(1), S(10), S(13)], Assert.Single(actual.Sequence.VideoTracks).Clips.Select(c => c.Start));
        Assert.Equal("01:00:00:00", actual.Sequence.StartTimecode);
    }

    [Theory]
    [InlineData("<media-rep kind='original-media' src='master.mov'/>", "master.mov")]
    [InlineData("<media-rep src='master.mov'/>", "master.mov")]
    [InlineData("", "proxy.mov")]
    public void Master_media_is_preferred_to_a_proxy_regardless_of_resource_order(string master, string expected)
    {
        TimelineDraft actual = Read($"""
            <fcpxml><resources><asset id="a" hasVideo="1" duration="10s">
              <media-rep kind="proxy-media" src="proxy.mov"/>
              {master}
            </asset></resources>
            <sequence><spine><asset-clip ref="a" duration="1s"/></spine></sequence></fcpxml>
            """);
        Assert.Equal(expected, actual.Project.GetMedia("a").Path);
    }

    [Fact]
    public void A_nested_project_with_an_unfamiliar_version_keeps_local_media_and_reports_unusable_paths()
    {
        var report = new InterchangeReport();
        TimelineDraft actual = Read("""
            <fcpxml version="1.42"><resources>
              <format id="f" width="3840" height="2160" frameDuration="1001/30000s" colorSpace="9-18-9 (Rec. 2020 HLG)"/>
              <asset id="a" name="Toma" start="0s" duration="25s" hasVideo="1" format="f">
                <media-rep kind="original-media" src="file://localhost/C:/D%C3%ADa%201/Corte%20%232.mov"/>
              </asset>
              <asset id="b" hasAudio="1" audioChannels="1" audioRate="44100" duration="12s">
                <media-rep kind="original-media" src="https://example.invalid/dialogo.wav"/>
              </asset>
            </resources>
            <library><event><folder><project name="Día &amp; noche"><sequence format="f"><spine>
              <asset-clip ref="a" duration="6s">
                <audio ref="b" offset="1s" duration="2s"><adjust-volume amount="-3.5dB"/></audio>
              </asset-clip>
              <sync-metadata/>
            </spine></sequence></project></folder></event></library></fcpxml>
            """, report);
        Assert.Equal("Día & noche", actual.Sequence.Name);
        Assert.Equal(Rational.Ntsc30, actual.Sequence.FrameRate);
        Assert.Equal(SequenceColorSpace.HdrHlg, actual.Sequence.ColorSpace);
        Assert.Equal(@"C:\Día 1\Corte #2.mov", actual.Project.GetMedia("a").Path);
        MediaRef sound = actual.Project.GetMedia("b");
        Assert.Empty(sound.Path);
        Assert.Equal(1, sound.AudioChannels);
        Assert.Equal(44100, sound.SampleRate);
        Clip audio = Assert.Single(Assert.Single(actual.Sequence.AudioTracks).Clips);
        Assert.Equal(S(1), audio.Start);
        Assert.Equal(-3.5, Assert.Single(audio.Effects).Parameters[BuiltInEffects.AudioParameters.GainDb].Value);
        Assert.Contains(report.Issues, i => i.Kind == IssueKind.Media);
        Assert.Contains(report.Issues, i => i.Kind == IssueKind.Unknown && i.Message.Contains("1.42", StringComparison.Ordinal));
        Assert.Contains(report.Issues, i => i.Kind == IssueKind.Unknown && i.Message.Contains("sync-metadata", StringComparison.Ordinal));
    }

    [Fact]
    public void Separate_lanes_preserve_their_video_scaling_and_default_audio_assignment()
    {
        TimelineDraft actual = Read("""
            <fcpxml><sequence><spine>
              <video ref="cam" lane="2" offset="2s" duration="4s">
                <adjust-transform position="10 -5" anchor="-5 10" scale="1.25 0.75" rotation="15"/>
              </video>
              <audio ref="mic" offset="1s" duration="6s"/>
              <audio ref="desk" lane="-2" offset="0s" duration="8s"/>
            </spine></sequence></fcpxml>
            """);
        Assert.Equal(["mic", "desk"], actual.Sequence.AudioTracks.Select(t => t.Clips[0].MediaId));
        Clip video = Assert.Single(Assert.Single(actual.Sequence.VideoTracks).Clips);
        var values = Assert.Single(video.Effects).Parameters;
        Assert.Equal(108, values[Transform.X].Value);
        Assert.Equal(54, values[Transform.Y].Value);
        Assert.Equal(-54, values[Transform.AnchorX].Value);
        Assert.Equal(-108, values[Transform.AnchorY].Value);
        Assert.Equal(1.25, values[Transform.ScaleX].Value);
        Assert.Equal(0.75, values[Transform.ScaleY].Value);
        Assert.Equal(-15, values[Transform.Rotation].Value);
    }

    [Fact]
    public void Projection_reports_invalid_timecodes_unequal_scale_unknown_effect_and_transition_conversion()
    {
        Project project = Interview();
        project.Media[0].Timecode = "inválido";
        Sequence sequence = project.Sequences[0];
        sequence.StartTimecode = "inválido";
        Track track = sequence.VideoTracks[0];
        Clip first = track.Clips[0];
        first.Effects =
        [
            new EffectInstance
            {
                Id = "resize", Type = BuiltInEffects.Transform,
                Parameters = new(StringComparer.Ordinal)
                {
                    [Transform.Scale] = new Parameter { Value = 2 },
                    [Transform.ScaleX] = new Parameter { Value = 0.75 },
                },
            },
            new EffectInstance { Id = "unknown", Type = "acme.film" },
        ];
        track.Clips.Add(new Clip { Id = "tail", MediaId = "camera", Start = first.End, SourceIn = S(30), SourceOut = S(36) });
        track.Transitions.Add(new TransitionInstance
        {
            Id = "wipe", From = first.Id, To = "tail", Duration = S(1), Type = BuiltInTransitions.Wipe,
        });
        var report = new InterchangeReport();
        TimelineDraft projected = FcpxmlFidelity.Project(project, sequence, new InterchangeOptions(), report);
        Assert.Null(projected.Sequence.StartTimecode);
        Assert.Null(projected.Project.Media[0].Timecode);
        Assert.Equal(2, report.Issues.Count(i => i.Kind == IssueKind.Rounding));
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Lost, Kind: IssueKind.Effect, ClipId: "base" } && i.Time == S(2));
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Approximate, Kind: IssueKind.Transition });
        Track projectedTrack = Assert.Single(projected.Sequence.VideoTracks);
        Assert.Equal(BuiltInTransitions.Crossfade, Assert.Single(projectedTrack.Transitions).Type);
        var values = Assert.Single(projectedTrack.Clips[0].Effects).Parameters;
        Assert.Equal(1.5, values[Transform.ScaleX].Value);
        Assert.Equal(2, values[Transform.ScaleY].Value);
        Assert.Equal(BuiltInTransitions.Wipe, track.Transitions[0].Type);
        Assert.Equal("inválido", sequence.StartTimecode);
    }

    [Theory]
    [InlineData("99:88:77:66")]
    [InlineData("01:00:00:99")]
    public void An_invalid_start_timecode_leaves_the_recoverable_cut_at_the_origin(string timecode)
    {
        var report = new InterchangeReport();
        TimelineDraft actual = Read($"""
            <fcpxml><event><project name="Corte"><sequence tcStart="{timecode}"><spine>
              <asset-clip ref="a" duration="2s"/>
            </spine></sequence></project></event></fcpxml>
            """, report);
        Assert.Null(actual.Sequence.StartTimecode);
        Assert.Equal(Time.Zero, Assert.Single(Assert.Single(actual.Sequence.VideoTracks).Clips).Start);
        Assert.Contains(report.Issues, issue => issue is { Kind: IssueKind.Rounding, Severity: IssueSeverity.Approximate }
            && issue.Message.Contains(timecode, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<xmeml><sequence/></xmeml>")]
    [InlineData("<fcpxml><library><event><project/></event></library></fcpxml>")]
    public void Documents_without_an_fcpxml_timeline_are_rejected(string xml) =>
        Assert.Throws<InterchangeException>(() => Read(xml));
}
