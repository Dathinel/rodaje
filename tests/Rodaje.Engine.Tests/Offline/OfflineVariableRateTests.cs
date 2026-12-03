using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Offline;
using Rodaje.Media.Probe;
using Rodaje.Media.Video;
using Rodaje.Playback.Composition;
using Rodaje.TestMedia;

namespace Rodaje.Engine.Tests.Offline;

/// <summary>
/// Video de móvil de cuadros variables: se numera a la tasa nominal (60) pero el contenedor cuenta menos cuadros de los
/// que caben en su duración. La exportación acotaba cada índice a ese conteo y los cortes del final del archivo salían
/// congelados en un cuadro anterior.
/// </summary>
public sealed class OfflineVariableRateTests
{
    private const int NominalRate = 60;

    [FfmpegLibraryFact]
    public void Short_cuts_near_the_end_of_variable_rate_files_show_the_frame_of_their_time()
    {
        string directory = Path.Combine(Path.GetTempPath(), "rodaje-pruebas", "vfr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // Falta un cuadro de cada 6 (media 50) o de cada 4 (media 45): la tasa nominal sigue siendo 60.
            (string Id, int Period)[] files = [("a", 6), ("b", 4)];
            var sequence = new Sequence { Id = "sec", Name = "VFR", FrameRate = Rational.Fps30, Width = 64, Height = 64 };
            var track = new Track { Id = "v0", Kind = TrackKind.Video, Name = "Video 1" };
            sequence.VideoTracks.Add(track);
            var project = new Project { Id = "p", Name = "VFR", Sequences = [sequence] };
            foreach ((string id, int period) in files)
            {
                var media = new MediaRef { Id = id, Path = Generate(directory, id, period) };
                MediaInfo info = MediaProbe.Probe(media.Path);
                info.ApplyTo(media);
                project.Media.Add(media);
                VideoStreamInfo video = info.Video!;
                Assert.Equal(new Rational(NominalRate, 1), video.FrameRate);
                Assert.True(video.FrameCount < video.Duration.ToFrames(video.FrameRate) - 20,
                    $"{id}: {video.FrameCount} cuadros en {video.Duration}: no reproduce el caso.");
            }

            // Cortes de medio segundo alternando archivos y saltando lejos; los de 3,2 s y 3,3 s pasan del conteo del contenedor.
            (string Media, double SourceIn)[] cuts = [("a", 0.5), ("b", 3.3), ("a", 3.2), ("b", 1.0), ("a", 3.5)];
            Time length = Time.FromFrames(15, Rational.Fps30);
            for (int i = 0; i < cuts.Length; i++)
            {
                Time sourceIn = Time.FromFrames((long)Math.Round(cuts[i].SourceIn * NominalRate), new Rational(NominalRate, 1));
                track.Clips.Add(new Clip
                {
                    Id = $"c{i}", MediaId = cuts[i].Media, Start = Time.FromTicks(length.Ticks * i), SourceIn = sourceIn, SourceOut = sourceIn + length,
                });
            }

            using OfflineTimeline offline = OfflineTimeline.Open(project, "sec", device: null);
            Assert.Equal(15 * cuts.Length, offline.FrameCount);
            var wrong = new List<string>();
            for (long f = 0; f < offline.FrameCount; f++)
            {
                (string mediaId, double start) = cuts[f / 15];
                long index = (long)Math.Round(start * NominalRate) + (f % 15 * 2);
                int period = files.First(x => x.Id == mediaId).Period;
                // El índice de un cuadro que falta lo cubre el anterior.
                long expected = index % period == period - 1 ? index - 1 : index;
                using CompositionFrame frame = offline.Render(f, CancellationToken.None);
                int shown = ReadCounter(Assert.Single(frame.Layers).Frame);
                if (shown != expected)
                {
                    wrong.Add($"{f}:{mediaId} {shown}≠{expected}");
                }
            }

            Assert.True(wrong.Count == 0, $"{wrong.Count} cuadros no son los de su tiempo: {string.Join(", ", wrong)}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>4 s a 60 con el número de cuadro en dos tonos de gris (izquierda: n mod 16; derecha: n / 16), sin un cuadro de cada <paramref name="period"/>.</summary>
    private static string Generate(string directory, string name, int period)
    {
        string path = Path.Combine(directory, name + ".mp4");
        FfmpegTool.Default!.Run(["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-f", "lavfi", "-i",
            $"color=c=black:s=64x64:r={NominalRate}:d=4,format=yuv420p,geq=lum='if(lt(X,32),16+13*mod(N,16),16+13*floor(N/16))':cb=128:cr=128,"
            + $"select='lt(mod(n,{period}),{period - 1})'",
            "-fps_mode", "vfr", "-c:v", "mpeg4", "-q:v", "2", "-g", "12", path]);
        return path;
    }

    private static int ReadCounter(Rodaje.Playback.DecodedFrame frame)
    {
        var cpu = Assert.IsType<CpuFramePayload>(frame.Payload);
        ReadOnlySpan<byte> luma = cpu.GetPlane(0, out int stride);
        int low = (int)Math.Round((luma[(32 * stride) + 16] - 16) / 13.0);
        int high = (int)Math.Round((luma[(32 * stride) + 48] - 16) / 13.0);
        return (high * 16) + low;
    }
}
