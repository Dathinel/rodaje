using Rodaje.Core.Interchange;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rational = Rodaje.Core.Timing.Rational;
using Time = Rodaje.Core.Timing.Time;

namespace Rodaje.Core.Tests.Interchange;

public sealed class EdlTransitionMaterialTests
{
    [Theory]
    [InlineData(10, true)]
    [InlineData(40, false)]
    public void A_transition_needs_real_pre_roll_even_with_nonzero_media_timecode(int sourceIn, bool lost)
    {
        var rate = new Rational(30, 1);
        Time F(long frames) => Time.FromFrames(frames, rate);

        var project = new Project { Id = "p", Name = "Prueba" };
        project.Media.Add(new MediaRef
        {
            Id = "m",
            Name = "CAM",
            Path = @"C:\medios\cam.mov",
            Duration = F(1000),
            HasVideo = true,
            FrameRate = rate,
            Timecode = "01:00:00:00",
            Reel = "CAM",
        });
        var sequence = new Sequence { Id = "s", Name = "S", FrameRate = rate, StartTimecode = "01:00:00:00" };
        var track = new Track { Id = "v1", Kind = TrackKind.Video, Name = "V1" };
        track.Clips.Add(new Clip { Id = "a", MediaId = "m", Start = F(0), SourceIn = F(200), SourceOut = F(300) });
        track.Clips.Add(new Clip { Id = "b", MediaId = "m", Start = F(100), SourceIn = F(sourceIn), SourceOut = F(sourceIn + 100) });
        track.Transitions.Add(new TransitionInstance
        {
            Id = "t",
            Type = BuiltInTransitions.Crossfade,
            From = "a",
            To = "b",
            Duration = F(30),
            Alignment = TransitionAlignment.Before,
        });
        sequence.VideoTracks.Add(track);
        project.Sequences.Add(sequence);
        Assert.Empty(ModelValidator.Validate(project));

        var report = new InterchangeReport();
        var options = new InterchangeOptions { FrameRate = rate };
        string edl = Assert.Single(
            InterchangeFiles.Serialize(project, sequence, null, InterchangeFormat.Edl, options, report)).Text;

        Assert.Equal(lost, report.Issues.Any(i => i is { Kind: IssueKind.Transition, Severity: IssueSeverity.Lost }));
        Assert.DoesNotContain("00:59:59:10", edl, StringComparison.Ordinal);
    }
}
