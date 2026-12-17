using Rodaje.App.Services;
using Rodaje.App.Services.Modules;
using Rodaje.App.Tests.Support;
using Rodaje.App.Views.Analysis;
using Rodaje.App.Views.Subtitles;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Export;
using Rodaje.Export.Encoders;
using Rodaje.Export.Running;
using Rodaje.Media.Export;
using Rodaje.Media.Proxies;
using Rodaje.TestMedia;
using Xunit.Abstractions;

namespace Rodaje.App.Tests.Analysis;

/// <summary>RODAJE_DOS_PLANOS contiene montaje.mkv y modulos con Silero y Whisper. La exportación usa FFmpeg de Rodaje.</summary>
public sealed class MontageExportTests(ITestOutputHelper output)
{
    [MontageExportFact]
    public async Task A_vertical_short_reopens_with_its_cuts_and_exports_the_selected_sound_picture_and_whisper_captions()
    {
        string root = Path.GetFullPath(Environment.GetEnvironmentVariable("RODAJE_DOS_PLANOS")!);
        using var temp = new TempDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var media = new MediaRef { Id = "original", Path = Path.Combine(root, "montaje.mkv") };
        MediaProbeResult probe = new FfmpegMediaProber().Probe(media.Path);
        Assert.True(probe.IsUsable, probe.Problem);
        probe.Info!.ApplyTo(media);
        Assert.True(media.HasAudio && media.HasVideo);
        var original = new Sequence
        {
            Id = "base", Name = "Brutos", Width = media.Width, Height = media.Height, FrameRate = probe.Info.Video!.FrameRate,
            VideoTracks = [new Track { Kind = TrackKind.Video, Id = "v1", Clips =
                [new Clip { Id = "video", MediaId = media.Id, SourceOut = media.Duration, LinkId = "par" }] }],
            AudioTracks = [new Track { Kind = TrackKind.Audio, Id = "a1", Clips =
                [new Clip { Id = "audio", MediaId = media.Id, SourceOut = media.Duration, LinkId = "par" }] }],
        };
        var project = new Project { Id = "p", Name = "Montaje vertical", Media = [media], Sequences = [original] };
        string before = ProjectSerializer.Serialize(project);
        MontagePreset preset = MontagePreset.All.Single(p => p.Style == MontageStyle.Short);
        var options = new MontageOptions(preset, Seconds: 6, Pace: 2, Captions: true, Fill: true, LanguageModel: false);
        MontagePlan proposal;
        await using (var modules = new ModuleManager(new ModuleManagerOptions
        {
            Roots = [new ModuleRoot(Path.Combine(root, "modulos"), ModuleOrigin.Development)],
        }))
        {
            modules.Refresh();
            Assert.NotNull(modules.FindByFunction(ModuleVoiceDetector.Function));
            Assert.NotNull(modules.FindByFunction(AutoSubtitles.Function));
            proposal = await MontageAnalysis.PlanAsync(project, [new MontageSource(media, Time.Zero, media.Duration)], options,
                modules, null, timeout.Token);
        }

        output.WriteLine(proposal.Method + " " + string.Join(" ", proposal.Warnings));
        Assert.Contains("Silero", proposal.Method, StringComparison.Ordinal);
        Assert.Contains("Whisper", proposal.Method, StringComparison.Ordinal);
        Assert.Contains("Movimiento", proposal.Method, StringComparison.Ordinal);
        Assert.Empty(proposal.Warnings);
        Assert.True(proposal.Cuts.Count >= 2, "Se necesitan dos o más cortes para comprobar su unión.");
        MontageSignals signal = proposal.Cuts[0].Input;
        Assert.NotEmpty(signal.Speech);
        Assert.NotEmpty(signal.Transcript);
        Assert.Contains(signal.Motion, change => change > 0);
        foreach (MontageCut cut in proposal.Cuts)
        {
            output.WriteLine($"{cut.Start:0.00} – {cut.End:0.00} s · {cut.Reason} · {MontagePlanner.Excerpt(cut)}");
            Assert.InRange(cut.Start, 0, media.Duration.ToSeconds());
            Assert.InRange(cut.End, cut.Start, media.Duration.ToSeconds());
        }

        var chronological = proposal.Cuts.OrderBy(c => c.Start).ToArray();
        for (int i = 1; i < chronological.Length; i++) Assert.True(chronological[i - 1].End <= chronological[i].Start);
        // Repetir el montaje de las mismas señales sin volver a transcribir ni exigir identificadores idénticos.
        var repeated = MontagePlanner.Select(preset, [signal], MontagePlanner.Candidates(preset, signal, options.Pace), options.Seconds, []);
        Assert.Equal(proposal.Cuts, repeated);
        Sequence built = MontageBuilder.Build(project, original, options, proposal.Cuts, [], timeout.Token);
        Assert.Equal(before, ProjectSerializer.Serialize(project));
        project.Sequences.Add(built);
        Assert.Empty(ModelValidator.Validate(project));
        string saved = temp.File("Prueba de montaje.rodaje");
        ProjectSerializer.Save(project, saved);
        Project loaded = ProjectSerializer.Load(saved);
        Assert.Empty(ModelValidator.Validate(loaded));
        Sequence timeline = loaded.GetSequence(built.Id);
        Assert.Equal((1080, 1920), (timeline.Width, timeline.Height));
        Assert.Equal(original.Duration, loaded.GetSequence(original.Id).Duration);
        var images = Assert.Single(timeline.VideoTracks, t => t.Role != TrackRoles.Subtitles).Clips;
        var audio = Assert.Single(timeline.AudioTracks).Clips;
        var captions = SubtitleEdits.CuesOf(Assert.Single(timeline.VideoTracks, t => t.Role == TrackRoles.Subtitles));
        Assert.NotEmpty(captions);
        Assert.Equal(proposal.Cuts.Count, images.Count);
        Assert.Equal(images.Count, audio.Count);
        Time cursor = Time.Zero;
        for (int i = 0; i < images.Count; i++)
        {
            Clip image = images[i], sound = audio[i];
            Assert.Equal(cursor, image.Start);
            Assert.NotNull(image.LinkId);
            Assert.Equal((image.LinkId, image.Start, image.SourceIn, image.SourceOut), (sound.LinkId, sound.Start, sound.SourceIn, sound.SourceOut));
            Assert.Equal(Time.FromSeconds(repeated[i].Start).SnapToFrame(timeline.FrameRate), image.SourceIn);
            Assert.Equal(Time.FromSeconds(repeated[i].End).SnapToFrame(timeline.FrameRate), image.SourceOut);
            Assert.Contains(image.Effects, effect => effect.Type == BuiltInEffects.Transform);
            cursor = image.End;
        }

        Assert.Equal(cursor, timeline.Duration);
        Assert.All(captions, cue => Assert.True(cue.Start >= Time.Zero && cue.End > cue.Start && cue.End <= cursor));
        string path = temp.File("Corte vertical.mov");
        FfmpegExecutable executable = FfmpegExecutable.Locate();
        var available = new ExportEncoderAvailability(new FfmpegExportEncoderProbe(executable),
            catalog: ExportEncoderCatalog.All.Where(e => e.Codec is ExportCodec.ProRes or ExportCodec.Pcm));
        var runner = new ExportRunner(new ExportRunnerOptions
        {
            Ffmpeg = executable, Encoders = new CatalogEncoderSource(available), TemporaryDirectory = temp.Path, VideoThreads = 2, Verify = true,
        });
        var master = ExportPresets.ProResMaster.Settings;
        ExportSettings settings = master with { Video = master.Video! with { Width = 360, Height = 640 }, Subtitles = SubtitleExport.Both };
        using ExportJob job = runner.Start(new ExportRequest(loaded, timeline.Id, path, settings));
        await job.Completion.WaitAsync(timeout.Token);
        Assert.True(job.Progress.State == ExportJobState.Completed, job.Failure?.Message);
        ExportReport report = Assert.IsType<ExportReport>(job.Report);
        ExportVideoReport video = Assert.IsType<ExportVideoReport>(report.Video);
        ExportAudioReport mix = Assert.IsType<ExportAudioReport>(report.Audio);
        output.WriteLine($"ffprobe · {video.Codec} {video.Width}×{video.Height}, {video.FrameCount} cuadros, {mix.Codec}, {report.DurationSeconds:0.000} s");
        Assert.Equal(("prores", 360, 640), (video.Codec, video.Width, video.Height));
        Assert.Equal(timeline.Duration.ToFrames(timeline.FrameRate), video.FrameCount);
        Assert.Equal((48_000, 2), (mix.SampleRate, mix.Channels));
        Assert.InRange(Math.Abs(video.DurationSeconds - cursor.ToSeconds()), 0, 0.001);
        Assert.InRange(Math.Abs(mix.DurationSeconds - cursor.ToSeconds()), 0, 0.001);
        Assert.Equal("mov_text", Assert.Single(report.SubtitleCodecs));

        var ffmpeg = new FfmpegTool(executable.Path, "FFmpeg de Rodaje");
        using var srt = new MemoryStream();
        ffmpeg.Run(["-v", "error", "-nostdin", "-i", path, "-map", "0:s:0", "-f", "srt", "-"], readOutput: data => data.CopyTo(srt));
        SubtitleFileContent subtitles = SubtitleFiles.Parse(System.Text.Encoding.UTF8.GetString(srt.ToArray()));
        Assert.Equal(0, subtitles.Skipped);
        Assert.Equal(captions, subtitles.Cues);
        int decoded = ffmpeg.DecodeGrayFrames(path, 36, 64, (_, pixels) =>
        {
            // Un reencuadre 9:16 en modo rellenar debe ocupar ambos extremos, también en el último cuadro.
            Assert.True(pixels[..180].ContainsAnyExceptInRange((byte)0, (byte)12));
            Assert.True(pixels[^180..].ContainsAnyExceptInRange((byte)0, (byte)12));
        });
        Assert.Equal(video.FrameCount, decoded);
        CheckSound(audio, ffmpeg.DecodeAudio(media.Path, 48_000, 1), ffmpeg.DecodeAudio(path, 48_000, 1));
    }

    // Compara las envolventes cada 40 ms con los mismos tramos del original. Detecta audio sin cortar, desplazado o en otro orden.
    private void CheckSound(List<Clip> clips, float[] original, float[] exported)
    {
        const int rate = 48_000, step = rate / 25;
        Assert.Equal(clips[^1].End.ToSamples(rate), exported.Length);
        foreach (Clip clip in clips)
        {
            double xx = 0, xy = 0, yy = 0;
            int input = (int)clip.SourceIn.ToSamples(rate), outputStart = (int)clip.Start.ToSamples(rate);
            for (int offset = 0; offset + step <= clip.Duration.ToSamples(rate); offset += step)
            {
                double x = Energy(original, input + offset), y = Energy(exported, outputStart + offset);
                xx += x * x;
                yy += y * y;
                xy += x * y;
            }

            double score = xy / Math.Sqrt(xx * yy);
            output.WriteLine($"Correspondencia de audio en {clip.Start.ToSeconds():0.000} s · {score:0.000}");
            Assert.InRange(score, 0.92, 1.000001);
        }

        static double Energy(float[] audio, int start)
        {
            double sum = 0;
            for (int i = 0; i < step; i++) sum += audio[start + i] * audio[start + i];
            return Math.Sqrt(sum);
        }
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class MontageExportFactAttribute : FactAttribute
{
    public MontageExportFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RODAJE_DOS_PLANOS")))
            Skip = "Define RODAJE_DOS_PLANOS con montaje.mkv y su carpeta modulos para la prueba real de montaje.";
    }
}
