using Rodaje.Core.Interchange;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

public sealed class InterchangeCompositionTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);

    private static Clip Take(string id, double start, double sourceIn, double sourceOut) => new()
    {
        Id = id, MediaId = "cam", Start = S(start), SourceIn = S(sourceIn), SourceOut = S(sourceOut),
    };

    private static Clip Nested(string id, string inner, double start, double duration) => new()
    {
        Id = id, SequenceId = inner, Start = S(start), SourceOut = S(duration),
    };

    private static Track Picture(params Clip[] clips) => new() { Id = "v", Kind = TrackKind.Video, Name = "V1", Clips = [.. clips] };

    private static Sequence Cut(string id, params Clip[] clips) => new()
    {
        Id = id, Name = id, VideoTracks = [Picture(clips)], FrameRate = Rational.Fps25,
    };

    private static MediaRef Camera(string path) => new()
    {
        Id = "cam", Path = path, Name = "Entrevista", Duration = S(30), Width = 1920, Height = 1080,
        HasVideo = true, FrameRate = Rational.Fps25, HasAudio = true, AudioChannels = 2, SampleRate = 48000,
    };

    [Fact]
    public void Existing_shorter_media_trims_the_partial_take_drops_the_unavailable_take_and_clears_the_bad_cut()
    {
        string root = Path.Combine(Path.GetTempPath(), "rodaje-archivo");
        MediaRef local = Camera("original.mov");
        local.Id = "local";
        local.Duration = S(10);
        var target = new Project { Id = "abierto", Media = [local] };
        Sequence main = Cut("historia", Take("partial", 1, 7, 12), Take("missing", 6, 10, 15), Take("end", 11, 2, 4));
        Track track = main.VideoTracks[0];
        track.Transitions.Add(new TransitionInstance
        {
            Id = "d", Type = BuiltInTransitions.Crossfade, Duration = S(1), From = "partial", To = "missing",
        });
        var source = new Project { Sequences = [main], Media = [Camera(Path.Combine(root, "original.mov")), Camera("unused.mov")] };
        source.Media[1].Id = "spare";
        var report = new InterchangeReport();
        InterchangeResult result = SequenceBuilder.Build(new TimelineDraft(source, main), target, root, new SequentialIdGenerator(), report);
        Track imported = Assert.Single(result.Sequence.VideoTracks);
        Assert.Equal([S(1), S(11)], imported.Clips.Select(c => c.Start));
        Assert.Equal([S(3), S(2)], imported.Clips.Select(c => c.Duration));
        Assert.All(imported.Clips, clip => Assert.Equal("local", clip.MediaId));
        Assert.Empty(imported.Transitions);
        Assert.Equal("unused.mov", Assert.Single(result.Media).Path);
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Media, Severity: IssueSeverity.Approximate, ClipId: "partial" } && i.Time == S(1));
        Assert.Contains(report.Issues, i => i is { Kind: IssueKind.Media, Severity: IssueSeverity.Lost, ClipId: "missing" } && i.Time == S(6));
        Assert.Equal(S(10), local.Duration);
        Assert.Equal(S(12), track.Clips[0].SourceOut);
        Assert.Single(track.Transitions);
        Assert.Empty(target.Sequences);
    }

    [Fact]
    public void An_unusable_media_path_is_not_identified_as_an_unrelated_local_file()
    {
        Sequence main = Cut("s", Take("one", 0, 1, 2));
        var draft = new TimelineDraft(new Project { Sequences = [main], Media = [Camera("")] }, main);
        var local = new Project { Id = "local", Media = [Camera("toma.mov")] };
        InterchangeResult imported = SequenceBuilder.Build(draft, local, null, new SequentialIdGenerator(), new InterchangeReport());
        MediaRef unlinked = Assert.Single(imported.Media);
        Assert.Empty(unlinked.Path);
        Assert.NotEqual("cam", unlinked.Id);
        Assert.Equal(unlinked.Id, imported.Sequence.VideoTracks[0].Clips[0].MediaId);
        Assert.Empty(local.Sequences);
        Assert.Equal("toma.mov", Assert.Single(local.Media).Path);
        Assert.Null(SequenceBuilder.NormalizePath(@"\\servidor\montaje\toma.mov", null));
        Assert.Equal("file:///", SequenceBuilder.ToFileUri("incompleto\0.mov"));
    }

    [Fact]
    public void Copying_audio_buses_rebinds_each_send_and_output_to_the_right_new_bus()
    {
        var original = new Sequence
        {
            Id = "s", AudioBuses =
            [
                new AudioBus { Id = "mix", Name = "Mezcla" },
                new AudioBus { Id = "fx", Name = "Sala", Effects = [new EffectInstance { Id = "gain", Type = BuiltInEffects.Audio }] },
            ],
            AudioTracks =
            [
                new Track
                {
                    Id = "mic", Name = "Diálogo", Kind = TrackKind.Audio, Output = "mix",
                    Sends = [new AudioSend { BusId = "fx", GainDb = -12, PreFader = true }],
                },
            ],
        };
        var project = new Project { Sequences = [original] };
        var draft = new TimelineDraft(project, original);
        Sequence copy = DraftCopy.Renumber(draft, new SequentialIdGenerator(), InterchangeLimits.Default).Main;
        Track dialogue = Assert.Single(copy.AudioTracks);
        AudioSend send = Assert.Single(dialogue.Sends);
        Assert.Equal(copy.AudioBuses[0].Id, dialogue.Output);
        Assert.Equal(copy.AudioBuses[1].Id, send.BusId);
        Assert.NotEqual(dialogue.Output, send.BusId);
        Assert.True(send.PreFader);
        Assert.Equal(-12, send.GainDb);
        Assert.NotEqual("gain", Assert.Single(copy.AudioBuses[1].Effects).Id);
        Assert.Equal("fx", original.AudioTracks[0].Sends[0].BusId);
    }

    [Fact]
    public void Reused_nested_shots_are_copied_once_but_flatten_at_both_times_with_a_shared_depth_budget()
    {
        Sequence leaf = Cut("leaf", Take("shot", 0, 4, 6));
        Sequence left = Cut("left", Nested("l", "leaf", 0, 2));
        Sequence right = Cut("right", Nested("r", "leaf", 0, 2));
        Sequence edit = Cut("edit", Nested("first", "left", 1, 2), Nested("second", "right", 5, 2));
        var project = new Project { Sequences = [edit, left, right, leaf], Media = [Camera("toma.mov")] };
        var limits = InterchangeLimits.Default with { MaxDepth = 3, MaxFlattenedClips = 2 };
        Assert.Equal(["leaf", "left", "right"], DraftCopy.CompoundsOf(project, edit, limits).Select(s => s.Id));
        WalkTrack flat = Assert.Single(TimelineWalk.Of(project, edit, true, limits, new InterchangeReport()));
        Assert.Equal([S(1), S(5)], flat.Items.OfType<WalkClip>().Select(c => c.Start));
        Assert.All(flat.Items.OfType<WalkClip>(), c => Assert.Equal(S(4), c.Clip.SourceIn));
        Assert.Throws<InterchangeException>(() => DraftCopy.CompoundsOf(project, edit, limits with { MaxDepth = 2 }));
        Assert.Throws<InterchangeException>(() =>
            TimelineWalk.Of(project, edit, true, limits with { MaxFlattenedClips = 1 }, new InterchangeReport()));
    }

    [Fact]
    public void Flattening_keeps_the_first_audio_track_and_warns_about_lost_inner_transitions()
    {
        var sound = new Sequence
        {
            Id = "sound", Name = "Entrevista",
            AudioTracks =
            [
                new Track
                {
                    Id = "mic", Kind = TrackKind.Audio, Clips = [Take("one", 0, 2, 5), Take("two", 3, 10, 13)],
                    Transitions = [new TransitionInstance
                    {
                        Id = "mix", From = "one", To = "two", Duration = S(1), Type = BuiltInTransitions.Crossfade,
                    }],
                },
                new Track { Id = "room", Kind = TrackKind.Audio, Clips = [Take("room-tone", 0, 0, 6)] },
            ],
        };
        var outer = new Sequence
        {
            Id = "main",
            AudioTracks = [new Track { Id = "voice", Kind = TrackKind.Audio, Clips = [Nested("audio", "sound", 5, 6)] }],
        };
        var project = new Project { Sequences = [outer, sound], Media = [Camera("toma.mov")] };
        var report = new InterchangeReport();
        WalkTrack flat = Assert.Single(TimelineWalk.Of(project, outer, true, InterchangeLimits.Default, report));
        Assert.Equal(["one", "two"], flat.Items.OfType<WalkClip>().Select(c => c.Clip.Id));
        Assert.Equal([S(5), S(8)], flat.Items.OfType<WalkClip>().Select(c => c.Start));
        Assert.Equal(2, report.Issues.Count);
        Assert.All(report.Issues, issue =>
        {
            Assert.Equal(IssueKind.Compound, issue.Kind);
            Assert.Equal(IssueSeverity.Approximate, issue.Severity);
            Assert.Equal("audio", issue.ClipId);
            Assert.Equal(S(5), issue.Time);
        });
    }

    [Fact]
    public void Partly_obscured_slow_motion_is_reported_at_the_outer_timeline_position()
    {
        Clip slow = Take("slow", 0, 0, 2);
        slow.Speed = new ClipSpeed { Rate = new Rational(1, 2) };
        slow.Duration = S(4);
        Sequence inner = Cut("inner", slow);
        Track overlay = Picture(Take("cutaway", 1, 1, 2));
        overlay.Id = "overlay";
        inner.VideoTracks.Add(overlay);
        Sequence main = Cut("main", Nested("compound", "inner", 12, 4));
        var project = new Project { Sequences = [main, inner], Media = [Camera("toma.mov")] };
        var report = new InterchangeReport();
        WalkTrack flat = Assert.Single(TimelineWalk.Of(project, main, true, InterchangeLimits.Default, report));
        WalkClip kept = Assert.Single(flat.Items.OfType<WalkClip>());
        Assert.Equal("cutaway", kept.Clip.Id);
        Assert.Equal(S(13), kept.Start);
        InterchangeIssue issue = Assert.Single(report.Issues);
        Assert.Equal("slow", issue.ClipId);
        Assert.Equal(S(12), issue.Time);
        Assert.Equal(IssueSeverity.Lost, issue.Severity);
    }

    [Fact]
    public void Fully_covered_slow_motion_is_not_reported_as_lost()
    {
        Clip slow = Take("slow", 0, 0, 2);
        slow.Speed = new ClipSpeed { Rate = new Rational(1, 2) };
        slow.Duration = S(4);
        Sequence inner = Cut("inner", slow);
        Track overlay = Picture(Take("cutaway", 0, 0, 4));
        overlay.Id = "overlay";
        inner.VideoTracks.Add(overlay);
        Sequence main = Cut("main", Nested("compound", "inner", 12, 4));
        var project = new Project { Sequences = [main, inner], Media = [Camera("toma.mov")] };
        var report = new InterchangeReport();

        WalkTrack flat = Assert.Single(TimelineWalk.Of(project, main, true, InterchangeLimits.Default, report));

        WalkClip kept = Assert.Single(flat.Items.OfType<WalkClip>());
        Assert.Equal("cutaway", kept.Clip.Id);
        Assert.Empty(report.Issues);
    }
}
