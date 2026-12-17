using Rodaje.App.Tests.Support;
using Rodaje.App.Views.Analysis;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media.Video;
using Rodaje.TestMedia;

namespace Rodaje.App.Tests.Analysis;

public sealed class MontageMotionTests
{
    [Fact]
    public void GuardaLosIntermediosSoloSiElDecodificadorYaLosRecorreYSePuedenNecesitar()
    {
        Assert.Equal(1, MontageMotion.Spacing(8, 0.5, guide: false));
        Assert.Equal(9, MontageMotion.Spacing(9, 0.5, guide: false));
        Assert.Equal(8, MontageMotion.Spacing(8, 0.5, guide: true));
    }

    [FfmpegLibraryFact(Encoder = "mpeg4")]
    public void LaLecturaPorTramosConservaLaMismaActividadQueUnSoloLectorInclusoAlAfinar()
    {
        using var dir = new TempDirectory();
        var media = Video(dir, 2420);
        Check(306, MontageStyle.Gameplay); // Dos muestras por intervalo y extremo final fuera del paso.
        Check(2409, MontageStyle.Gameplay); // Más de cuatro segundos entre muestras. Se afinan los mejores tramos.
        Check(2409, MontageStyle.Walkthrough); // La guía conserva cada intervalo sin una segunda lectura.

        void Check(int duration, MontageStyle style)
        {
            var source = new MontageSource(media, Time.FromSeconds(3), Time.FromSeconds(3 + duration));
            using var sequential = ThumbnailDecoder.Open(media.Path);
            var expected = MontageAnalysis.Measure(duration * 2, style == MontageStyle.Walkthrough,
                i => MontageMotion.Sample(sequential, source.In + Time.FromSeconds(i * 0.5), CancellationToken.None), _ => { });
            var progress = new List<double>();
            var actual = MontageAnalysis.Motion(source, 0.5, style, progress.Add, CancellationToken.None);
            Assert.Contains(actual, value => value > 0);
            Assert.Equal(expected, actual);
            Assert.Equal(1, progress[^1]);
            Assert.True(progress.Zip(progress.Skip(1)).All(pair => pair.First < pair.Second));
        }
    }

    [FfmpegLibraryFact(Encoder = "mpeg4")]
    public void CancelarMientrasLeeLiberaTodosLosLectores()
    {
        using var dir = new TempDirectory();
        var media = Video(dir, 160);
        using var cancel = new CancellationTokenSource();
        var source = new MontageSource(media, Time.Zero, media.Duration);
        var error = Assert.ThrowsAny<OperationCanceledException>(() =>
            MontageAnalysis.Motion(source, 0.5, MontageStyle.Gameplay, _ => cancel.Cancel(), cancel.Token));
        Assert.Equal(cancel.Token, error.CancellationToken);
        using var file = File.Open(media.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(file.Length > 0);
    }

    private static MediaRef Video(TempDirectory dir, int duration)
    {
        string path = dir.File("movimiento.mkv");
        FfmpegTool.Default!.Run(["-v", "error", "-f", "lavfi", "-i", $"testsrc2=size=96x54:rate=2:duration={duration}",
            "-threads", "1", "-c:v", "mpeg4", "-g", "12", "-q:v", "4", path]);
        return new MediaRef { Path = path, HasVideo = true, Width = 96, Height = 54, Duration = Time.FromSeconds(duration) };
    }
}
