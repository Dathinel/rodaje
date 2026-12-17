using Rodaje.App.Services;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Voice;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Xunit.Abstractions;

namespace Rodaje.App.Tests.Voice;

public sealed class DubbingKokoroTests(ITestOutputHelper output)
{
    [KokoroDubbingFact]
    public void The_real_module_generates_three_editable_lines_as_one_job_for_two_voices() => UiThread.Run(async () =>
    {
        string root = Environment.GetEnvironmentVariable("RODAJE_MODULOS_DOBLAJE")!;
        await using var manager = new ModuleManager(new ModuleManagerOptions { Roots = [new ModuleRoot(root, ModuleOrigin.Development)] });
        manager.Refresh();
        var synth = new ModuleVoiceSynthesizer(manager);
        Assert.True(synth.IsInstalled, string.Join(" ", manager.Problems));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        VoiceCatalog catalog = await synth.GetVoicesAsync(timeout.Token);
        Assert.Contains(catalog.VoicesFor("es-419"), v => v.Id == "ef_dora");
        Assert.Contains(catalog.VoicesFor("es-419"), v => v.Id == "em_alex");
        using var folder = new TempDirectory();
        using var workspace = new DubbingWorkspace(folder.Path);
        EditorSession session = DubbingTests.WithSubtitles();
        DubbingSource source = DubbingTests.Read(session);
        var cast = new DubbingCast();
        cast.Voices[source.Cues[1].ClipId] = "em_alex";
        int jobs = manager.Jobs.Jobs.Count;

        DubbingReview review = await synth.DubAsync(workspace, cast.Prepare(source, new VoiceSettings(""), true), timeout.Token);

        Assert.Equal(jobs + 1, manager.Jobs.Jobs.Count);
        Assert.Equal(ModuleJobState.Completed, manager.Jobs.Jobs[0].State);
        Assert.Equal(["ef_dora", "em_alex", "ef_dora"], review.Lines.Select(line => line.Audio.Settings.Voice));
        foreach (DubbedLine line in review.Lines)
        {
            SynthesizedVoice voice = line.Audio.Load();
            Assert.Equal(VoiceSynthesis.SampleRate, voice.SampleRate);
            Assert.True(voice.Seconds > 0.1);
            Assert.All(voice.Samples, sample => Assert.InRange(sample, -1f, 1f));
            Assert.Contains(voice.Samples, sample => Math.Abs(sample) > 0.01f);
            Assert.Equal(line.Audio.Settings, VoiceFiles.ReadSettings(line.Audio.Path));
            output.WriteLine($"{line.Audio.Settings.Voice} · {voice.Seconds:0.000} s · exceso {line.Overrun.ToSeconds():0.000} s");
        }

        Assert.True(session.InsertDubbing(workspace, review));
        Assert.Empty(ModelValidator.Validate(session.Project));
        Project reopened = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(session.Project));
        var clips = reopened.GetSequence(source.SequenceId).AudioTracks.SelectMany(t => t.Clips).OrderBy(c => c.Start).ToList();
        Assert.Equal(source.Cues.Select(cue => cue.Start), clips.Select(c => c.Start));
        Assert.Equal(review.Lines.Select(line => line.Audio.Duration), clips.Select(c => c.Duration));
        Assert.True(session.Undo());
        Assert.Empty(session.Project.Media);
        Assert.True(session.Redo());
        Assert.All(session.Project.Media, media => Assert.True(File.Exists(media.Path)));
    }, TimeSpan.FromMinutes(4));
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class KokoroDubbingFactAttribute : FactAttribute
{
    public KokoroDubbingFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RODAJE_MODULOS_DOBLAJE")))
            Skip = "Define RODAJE_MODULOS_DOBLAJE con la carpeta de módulos para probar Kokoro con sus modelos.";
    }
}
