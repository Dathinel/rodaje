// tests/Rodaje.Core.Tests/Interchange/OtioCurveReverseTests.cs
using System.Text.Json.Nodes;
using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Otio;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rational = Rodaje.Core.Timing.Rational;
using Time = Rodaje.Core.Timing.Time;

namespace Rodaje.Core.Tests.Interchange;

public sealed class OtioCurveReverseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Curve_direction_survives_standard_otio_and_projection(bool reverse)
    {
        Rational rate = Rational.Fps25;
        Time F(long frames) => Time.FromFrames(frames, rate);

        var media = new MediaRef
        {
            Id = "m", Name = "toma", Path = "toma.mov", Duration = F(500),
            HasVideo = true, FrameRate = rate, Width = 1920, Height = 1080,
        };
        var clip = new Clip
        {
            Id = "c", MediaId = "m", Start = Time.Zero, SourceIn = F(0), SourceOut = F(75),
            Speed = new ClipSpeed
            {
                Curve = new SpeedCurve { Span = F(50), Points = [new SpeedPoint(0, 100), new SpeedPoint(10_000, 200)] },
                Reverse = reverse,
            },
        };
        ClipTimeMap.Create(Time.Zero, F(50), F(75), clip.Speed).ApplyTo(clip);

        var track = new Track { Id = "v", Kind = TrackKind.Video, Name = "V1", Clips = [clip] };
        var sequence = new Sequence { Id = "s", Name = "s", FrameRate = rate, VideoTracks = [track] };
        var project = new Project { Id = "p", Name = "p", Media = [media], Sequences = [sequence] };
        Assert.Empty(ModelValidator.Validate(project));

        var options = new InterchangeOptions();
        string text = InterchangeFiles.Serialize(project, sequence, null, InterchangeFormat.Otio, options, new InterchangeReport())[0].Text;
        JsonObject root = JsonNode.Parse(text)!.AsObject();
        root.Remove("metadata");

        TimelineDraft standard = OtioReader.Read(root.ToJsonString(), null, options, new InterchangeReport());
        Clip standardClip = standard.Sequence.VideoTracks[0].Clips.Single();
        Assert.NotNull(standardClip.Speed);
        Assert.Equal(reverse, standardClip.Speed!.Reverse);
        Assert.Equal(new Rational(3, 2), standardClip.Speed.Rate);

        TimelineDraft projected = OtioFidelity.ProjectWithoutMetadata(project, sequence, options, new InterchangeReport());
        Clip projectedClip = projected.Sequence.VideoTracks[0].Clips.Single();
        Assert.NotNull(projectedClip.Speed);
        Assert.Equal(reverse, projectedClip.Speed!.Reverse);
        Assert.Equal(new Rational(3, 2), projectedClip.Speed.Rate);
    }
}
