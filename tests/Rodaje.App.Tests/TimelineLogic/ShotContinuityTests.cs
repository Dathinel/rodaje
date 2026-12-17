using Rodaje.App.Services.Modules;
using Rodaje.App.Views.Vision;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.TimelineLogic;

public sealed class ShotContinuityTests
{
    private static readonly DetectedBox Left = new(0, 0.1, 0.45, 0.8, 0.9);
    private static readonly DetectedBox Right = new(0.55, 0.1, 0.45, 0.8, 0.9);

    [Fact]
    public void RecuperaAlSujetoAlOtroLadoYDescartaPlanosAusentesOAmbiguos()
    {
        var continuity = new ShotContinuity();
        byte[] frame = new byte[40 * 40 * 4];
        void Paint(bool red, bool blue)
        {
            for (int i = 0; i < 1600; i++)
            {
                frame[(i * 4) + 2] = i % 40 < 20 || red ? (byte)230 : (byte)0;
                frame[i * 4] = i % 40 < 20 || !blue ? (byte)0 : (byte)230;
            }
        }

        Paint(false, true);
        Assert.Equal(Left, Assert.Single(continuity.Choose(frame, 40, 40, false, [Left])));
        continuity.StartShot();
        Assert.Empty(continuity.Choose(frame, 40, 40, false, [Right]));
        Paint(true, false);
        Assert.Empty(continuity.Choose(frame, 40, 40, false, [Left, Right]));
        Assert.Equal(0, continuity.Matches);
        Assert.Equal(Right, Assert.Single(continuity.Choose(frame, 40, 40, false, [Right])));
        Assert.Equal(Right, Assert.Single(continuity.Choose(frame, 40, 40, false, [Left, Right])));
    }

    [Fact]
    public void LaCaraSinRopaVisibleNoFijaReferencia()
    {
        var continuity = new ShotContinuity();
        Assert.Empty(continuity.Choose(new byte[40 * 40 * 4], 40, 40, true, [Left]));
    }

    [Fact]
    public void DeshacerRevierteElFormatoYTodosLosPlanos()
    {
        var first = new Clip { Id = "c1", MediaId = "m", SourceOut = Time.FromSeconds(1) };
        var second = new Clip { Id = "c2", MediaId = "m", Start = first.End, SourceIn = first.SourceOut, SourceOut = Time.FromSeconds(2) };
        var sequence = new Sequence
        {
            Id = "s", Width = 1920, Height = 1080, FrameRate = new Rational(25, 1),
            VideoTracks = [new Track { Id = "v", Kind = TrackKind.Video, Clips = [first, second] }],
        };
        var media = new MediaRef { Id = "m", Width = 1920, Height = 1080, FrameRate = sequence.FrameRate, HasVideo = true, Duration = second.SourceOut };
        var project = new Project { Id = "p", Media = [media], Sequences = [sequence] };
        var proposal = FramedShot.Proposal(sequence, 1080, 1920,
        [
            new(first, media, new ReframePlan([new ReframeKey(0.2, 0.3, 0.5, 1)], 1, 6)),
            new(second, media, new ReframePlan([new ReframeKey(1.2, 0.8, 0.5, 1)], 1, 6)),
        ]);
        Assert.Equal([0.2, 1.2], proposal.Preview.Select(m => m.Start.ToSeconds()));
        var command = proposal.CreateCommand(project);
        command.Apply(project);
        Assert.Equal(1080, sequence.Width);
        Assert.All(sequence.VideoTracks[0].Clips, c => Assert.Single(c.Effects));
        command.Revert(project);
        Assert.Equal(1920, sequence.Width);
        Assert.All(sequence.VideoTracks[0].Clips, c => Assert.Empty(c.Effects));
    }

    [TwoShotsFact]
    public async Task YuNetRealConElMismoRetratoEnExtremosOpuestos()
    {
        string folder = Environment.GetEnvironmentVariable("RODAJE_DOS_PLANOS")!;
        await using var manager = new ModuleManager(new ModuleManagerOptions { Roots = [new ModuleRoot(Path.Combine(folder, "modulos"), ModuleOrigin.Development)] });
        manager.Refresh();
        var module = manager.FindByFunction(VisionTools.ReframeFunction)!;
        var continuity = new ShotContinuity();
        async Task<double> Center(double start)
        {
            var clip = new Clip { SourceIn = Time.FromSeconds(start), SourceOut = Time.FromSeconds(start + 1.5) };
            var plan = await VisionTools.ReframeAsync(manager, module, Path.Combine(folder, "cambio.mkv"), clip,
                9 / 16.0, true, 0.5, "Dos planos", CancellationToken.None, continuity: continuity);
            Assert.True(plan.DetectedFrames >= 4);
            return plan.Keys[0].X;
        }

        Assert.True(await Center(0) < 0.45);
        Assert.True(await Center(1.5) > 0.55);
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class TwoShotsFactAttribute : FactAttribute
    {
        public TwoShotsFactAttribute() => Skip = Environment.GetEnvironmentVariable("RODAJE_DOS_PLANOS") is null
            ? "Se necesita el módulo de visión y el video de dos planos de la prueba." : Rodaje.TestMedia.Skip.FfmpegLibraries;
    }
}
