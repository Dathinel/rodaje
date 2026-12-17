using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Edl;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

/// <summary>Listas CMX de otras salas de montaje y pérdidas visibles al conformar, sin usar la proyección como oráculo.</summary>
public sealed class EdlEditorialTests
{
    private static Time F(long frames) => Time.FromFrames(frames, Rational.Fps25);

    private static TimelineDraft Read(string edl, InterchangeReport report, string? directory = null) =>
        EdlReader.Read(edl, directory, new InterchangeOptions { FrameRate = Rational.Fps25 }, report);

    [Theory]
    [InlineData(30, ':')]
    [InlineData(30, ';')]
    [InlineData(60, ':')]
    [InlineData(60, ';')]
    public void Loc_uses_the_same_drop_frame_clock_as_its_clip(int nominal, char separator)
    {
        Rational rate = nominal == 30 ? Rational.Ntsc30 : Rational.Ntsc60;
        var options = new InterchangeOptions { FrameRate = rate };
        var report = new InterchangeReport();
        string edl = $"""
            FCM: DROP FRAME
            001 CAM V C 00:00:00:00 00:01:02:00 01:00:00:00 01:01:02:00
            * LOC: 01:00:01{separator}00 RED Voz
            * LOC: 01:01:00{separator}00 RED Cuadro omitido
            * LOC: 01:01:01{separator}00 RED Cierre
            """;
        var draft = EdlReader.Read(edl, null, options, report);
        Assert.Equal("01:00:00;00", draft.Sequence.StartTimecode);
        var markers = draft.Sequence.Markers;
        Assert.Equal(["Voz", "Cierre"], markers.Select(m => m.Name));
        Assert.Equal(Time.FromFrames(nominal, rate), markers[0].Time);
        Assert.Equal(Time.FromFrames((61 * nominal) - (nominal / 15), rate), markers[1].Time);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Marker, Severity: IssueSeverity.Lost });
        string written = Assert.Single(EdlWriter.Write(draft.Project, draft.Sequence, null, options)).Text;
        Assert.Contains("* LOC: 01:00:01;00", written, StringComparison.Ordinal);
        Assert.Contains("* LOC: 01:01:01;00", written, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wipe_moves_the_cut_without_moving_the_marker_or_changing_the_original()
    {
        var draft = Read("""
            TITLE: Entrevista
            001 CAM1 V C 00:00:01:00 00:00:03:00 01:00:00:00 01:00:02:00
            002 CAM2 V C 00:00:04:00 00:00:06:00 01:00:02:00 01:00:04:00
            """, new InterchangeReport());
        var sequence = draft.Sequence;
        var track = Assert.Single(sequence.VideoTracks);
        track.Transitions.Add(new TransitionInstance
        {
            Id = "cortina", Type = BuiltInTransitions.Wipe, Duration = F(10),
            From = track.Clips[0].Id, To = track.Clips[1].Id, Alignment = TransitionAlignment.Center,
        });
        sequence.Markers.Add(new Marker { Id = "m", Name = "Cambio", Time = F(50), Color = "#FE3040", Note = "Señal" });
        sequence.Markers.Add(new Marker { Id = "fin", Name = "Fin", Time = F(100) });
        sequence.Regions.Add(new Region { Id = "r", Name = "Escucha", Start = F(15), End = F(45) });
        draft.Project.Media[0].Path = "Toma con ñ.mov";
        string folder = Path.GetFullPath("Material");
        var options = new InterchangeOptions { FrameRate = Rational.Fps25, DefaultStartTimecode = "inválido" };
        sequence.StartTimecode = null;
        var report = new InterchangeReport();
        _ = Fidelity.Project(draft.Project, sequence, InterchangeFormat.Edl, options, report);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Rounding, Severity: IssueSeverity.Approximate });
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Transition, Severity: IssueSeverity.Approximate });
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Marker, Severity: IssueSeverity.Approximate, Name: "Cambio" } && i.Time == F(50));
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Marker, Severity: IssueSeverity.Lost, Name: "Fin" } && i.Time == F(100));
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Marker, Severity: IssueSeverity.Lost, Name: "Escucha" } && i.Time == F(15));

        string edl = Assert.Single(EdlWriter.Write(draft.Project, sequence, folder, options)).Text;
        Assert.Contains("W001 010 00:00:03:20 00:00:06:00 01:00:01:20 01:00:04:00", edl, StringComparison.Ordinal);
        Assert.Contains("* LOC: 01:00:02:00 RED     Cambio", edl, StringComparison.Ordinal);
        Assert.Contains("* SOURCE FILE: " + Path.Combine(folder, "Toma con ñ.mov"), edl, StringComparison.Ordinal);
        var returned = Read(edl, new InterchangeReport());
        var video = Assert.Single(returned.Sequence.VideoTracks);
        Assert.Equal((F(45), F(45), F(100)), (video.Clips[0].End, video.Clips[1].Start, video.Clips[1].End));
        var transition = Assert.Single(video.Transitions);
        Assert.Equal((BuiltInTransitions.Crossfade, TransitionAlignment.After, F(10)), (transition.Type, transition.Alignment, transition.Duration));
        var marker = Assert.Single(returned.Sequence.Markers);
        Assert.Equal(("Cambio", F(50)), (marker.Name, marker.Time));
        Assert.Null(marker.Note);
        Assert.Null(marker.Color);
        Assert.Empty(returned.Sequence.Regions);
        Assert.Equal("Toma con ñ.mov", draft.Project.Media[0].Path);
        Assert.Equal(F(50), track.Clips[1].Start);
        Assert.Equal(BuiltInTransitions.Wipe, track.Transitions[0].Type);
    }

    [Theory]
    [InlineData("A1", 0, "A1")]
    [InlineData("A2", 0, "A2")]
    [InlineData("AA", 0, "A1,A2")]
    [InlineData("A1/A2", 0, "A1,A2")]
    [InlineData("A/V", 1, "A1")]
    [InlineData("AA/V", 1, "A1,A2")]
    [InlineData("B", 1, "A1,A2")]
    public void Channel_aliases_share_a_single_source_and_respect_the_hour_origin(string channel, int videos, string audio)
    {
        var report = new InterchangeReport();
        var draft = Read($"001 CAM {channel} C 00:00:00:12 00:00:01:12 03:00:02:12 03:00:03:12", report);
        Assert.True(report.IsEmpty);
        Assert.Equal("03:00:00:00", draft.Sequence.StartTimecode);
        Assert.Equal(videos, draft.Sequence.VideoTracks.Single().Clips.Count);
        Assert.Equal(audio, string.Join(',', draft.Sequence.AudioTracks.Select(t => t.Name)));
        var medium = Assert.Single(draft.Project.Media);
        Assert.Equal(videos == 1, medium.HasVideo);
        Assert.True(medium.HasAudio);
        Assert.All(draft.Sequence.AllTracks.SelectMany(t => t.Clips), c =>
            Assert.Equal((medium.Id, F(62), F(12), F(37)), (c.MediaId, c.Start, c.SourceIn, c.SourceOut)));
    }

    [Fact]
    public void A_late_source_path_relinks_all_uses_but_a_different_file_on_the_same_reel_stays_separate()
    {
        string directory = Path.GetFullPath("Material");
        var report = new InterchangeReport();
        var draft = Read("""
            001 CAM V C 00:00:00:00 00:00:01:00 00:00:00:00 00:00:01:00
            002 CAM V C 00:00:01:00 00:00:02:00 00:00:01:00 00:00:02:00
            * FROM CLIP NAME: Café
            * SOURCE FILE: toma uno.mov
            003 CAM V C 00:00:00:00 00:00:02:00 00:00:02:00 00:00:04:00
            * SOURCE FILE: toma dos.mov
            004 CAM A C 00:00:00:00 00:00:02:00 00:00:02:00 00:00:04:00
            * SOURCE FILE: toma dos.mov
            005 RED V C 00:00:00:00 00:00:01:00 00:00:04:00 00:00:05:00
            * SOURCE FILE: https://ejemplo.invalid/otra.mov
            * FROM CLIP NAME: //servidor/otra.mov
            """, report, directory);
        var clips = draft.Sequence.VideoTracks.Single().Clips;
        Assert.Equal(3, draft.Project.Media.Count);
        Assert.Equal(clips[0].MediaId, clips[1].MediaId);
        Assert.NotEqual(clips[1].MediaId, clips[2].MediaId);
        Assert.Equal(clips[2].MediaId, draft.Sequence.AudioTracks.Single().Clips.Single().MediaId);
        var first = draft.Project.GetMedia(clips[0].MediaId);
        Assert.Equal(("Café", Path.Combine(directory, "toma uno.mov")), (first.Name, first.Path));
        Assert.Equal(Path.Combine(directory, "toma dos.mov"), draft.Project.GetMedia(clips[2].MediaId).Path);
        Assert.Equal("RED", draft.Project.GetMedia(clips[3].MediaId).Path);
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Info, Kind: IssueKind.Media });
    }

    [Fact]
    public void Audio_freeze_extreme_speed_and_an_orphan_transition_fall_back_with_specific_notices()
    {
        var report = new InterchangeReport();
        var draft = Read("""
            001 CAM B C 00:00:07:00 00:00:08:00 01:00:00:00 01:00:01:00
            M2 CAM 000.0
            002 CAM V D 010 00:00:03:00 00:00:04:00 01:00:02:00 01:00:03:00
            M2 CAM 3000.0
            003 CAM V C 00:00:05:00 00:00:06:00 01:00:03:00 01:00:04:00
            M2 CAM 025.0
            """, report);
        var video = draft.Sequence.VideoTracks.Single();
        Assert.True(video.Clips[0].Speed!.Freeze);
        Assert.Equal(2, draft.Sequence.AudioTracks.Count);
        Assert.All(draft.Sequence.AudioTracks, track =>
        {
            var audio = Assert.Single(track.Clips);
            Assert.Null(audio.Speed);
            Assert.Equal((F(175), F(200)), (audio.SourceIn, audio.SourceOut));
        });
        Assert.Null(video.Clips[1].Speed);
        Assert.Null(video.Clips[2].Speed);
        Assert.Equal((F(75), F(100)), (video.Clips[1].SourceIn, video.Clips[1].SourceOut));
        Assert.Empty(video.Transitions);
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Approximate, Kind: IssueKind.Speed } && i.Time == F(0));
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Lost, Kind: IssueKind.Speed } && i.Time == F(50));
        Assert.Contains(report.Issues, i => i is { Severity: IssueSeverity.Lost, Kind: IssueKind.Transition } && i.Time == F(50));
    }

    [Fact]
    public void Bad_events_and_comments_do_not_displace_the_next_valid_shot()
    {
        var report = new InterchangeReport();
        var draft = Read("""
            001 BL V C 00:00:00:00 00:00:01:00 01:00:00:00 01:00:01:00
            002 AX V C 00:00:00:00 00:00:01:00 01:00:01:00 01:00:02:00
            003 X DUB C 00:00:00:00 00:00:01:00 01:00:02:00 01:00:03:00
            004 X V D xx 00:00:00:00 00:00:01:00 01:00:03:00 01:00:04:00
            005 X V C 00:00:03:00 00:00:01:00 01:00:04:00 01:00:05:00
            006 OK V C 00:00:00:00 00:00:01:00 01:00:05:00 01:00:06:00
            * LOC: tiempo RED Marca ilegible
            * TITLE: Rótulo final
            M2 OTRO 050.0
            * LOC: 01:00:05:03 RED Entrada
            007 FINAL V P 003 00:00:00:00 00:00:01:00 01:00:06:00 01:00:07:00
            """, report);
        var video = Assert.Single(draft.Sequence.VideoTracks);
        Assert.Equal([F(125), F(150)], video.Clips.Select(c => c.Start));
        Assert.Equal(F(3), Assert.Single(video.Transitions).Duration);
        Assert.Null(video.Clips[0].Speed);
        Assert.Equal(F(128), Assert.Single(draft.Sequence.Markers).Time);
        Assert.Equal(2, draft.Project.Media.Count);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Transition, Severity: IssueSeverity.Approximate });
        foreach (var issue in new[] { IssueKind.Media, IssueKind.Unknown, IssueKind.Transition, IssueKind.Marker, IssueKind.Title, IssueKind.Speed })
        {
            Assert.Contains(report.Issues, i => i.Kind == issue && i.Severity == IssueSeverity.Lost);
        }
    }

    [Fact]
    public void Limits_apply_to_the_expanded_clips_as_well_as_the_lines()
    {
        const string Edl = "001 CAM B C 00:00:00:00 00:00:01:00 01:00:00:00 01:00:01:00";
        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxTextLength = Edl.Length, MaxObjects = 3 } };
        Assert.Equal(3, EdlReader.Read(Edl, null, options, new InterchangeReport()).Sequence.AllTracks.Count());
        options.Limits = options.Limits with { MaxObjects = 2 };
        Assert.Contains("clips", Assert.Throws<InterchangeException>(() =>
            EdlReader.Read(Edl, null, options, new InterchangeReport())).Message, StringComparison.Ordinal);
        options.Limits = options.Limits with { MaxTextLength = 10 };
        Assert.Contains("línea 2", Assert.Throws<InterchangeException>(() =>
            EdlReader.Read("TITLE: A\n" + Edl, null, options, new InterchangeReport())).Message, StringComparison.Ordinal);
        Assert.Throws<InterchangeException>(() => EdlList.NominalBase(new Rational(17, 1)));
    }

    [Theory]
    [InlineData(false, 25)]
    [InlineData(true, 25)]
    [InlineData(false, 30)]
    [InlineData(true, 30)]
    [InlineData(false, 60)]
    [InlineData(true, 60)]
    public void Midnight_is_reported_instead_of_wrapping_either_timecode_back_to_zero(bool source, int nominal)
    {
        var draft = Read("001 CAM V C 00:00:00:00 00:00:01:00 01:00:00:00 01:00:01:00", new InterchangeReport());
        Rational rate = nominal switch { 25 => Rational.Fps25, 30 => Rational.Ntsc30, _ => Rational.Ntsc60 };
        var options = new InterchangeOptions { FrameRate = rate };
        string late = nominal == 25 ? "23:59:59:00" : "23:59:59;00";
        string early = nominal == 25 ? "01:00:00:00" : "01:00:00;00";
        draft.Sequence.FrameRate = rate;
        draft.Sequence.StartTimecode = source ? early : late;
        MediaRef medium = Assert.Single(draft.Project.Media);
        medium.FrameRate = rate;
        medium.Timecode = source ? late : early;
        var clip = draft.Sequence.VideoTracks[0].Clips.Single();
        foreach (int extra in new[] { -1, 0, 1 })
        {
            medium.Duration = clip.SourceOut = Time.FromFrames(nominal + extra, rate);
            var report = new InterchangeReport();
            _ = Fidelity.Project(draft.Project, draft.Sequence, InterchangeFormat.Edl, options, report);
            string edl = Assert.Single(EdlWriter.Write(draft.Project, draft.Sequence, null, options)).Text;
            var actual = EdlReader.Read(edl, null, options, new InterchangeReport());
            if (extra < 0)
            {
                var valid = Assert.Single(actual.Sequence.VideoTracks[0].Clips);
                Assert.Equal(clip.Duration, valid.Duration);
                Assert.DoesNotContain(report.Issues, i => i.Severity == IssueSeverity.Lost);
            }
            else
            {
                Assert.DoesNotContain("001  ", edl, StringComparison.Ordinal);
                Assert.Empty(actual.Sequence.VideoTracks[0].Clips);
                var loss = Assert.Single(report.Issues, i => i is { Severity: IssueSeverity.Lost, Kind: IssueKind.Rounding });
                Assert.Equal(clip.Id, loss.ClipId);
                Assert.Equal(clip.Start, loss.Time);
                Assert.Contains(source ? "origen" : "secuencia", loss.Message, StringComparison.Ordinal);
            }
        }
    }
}
