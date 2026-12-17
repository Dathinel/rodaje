using Rodaje.App.Services;
using Rodaje.App.Services.Voice;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Voice;

public sealed class DubbingTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);
    private static SynthesizedVoice Sound(double seconds, int rate = 24000) => new(new float[(int)(seconds * rate)], rate, [], []);
    private static void Ignore(double fraction, string message) { }

    internal static EditorSession WithSubtitles()
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        Assert.Equal(3, session.ImportSubtitles(
            [new(S(1), S(2), "Hola,\nmundo."), new(S(2), S(3), "¿Qué tal?"), new(S(5), S(7), "Todo bien.")], "Entrevista"));
        return session;
    }

    internal static DubbingSource Read(EditorSession session) =>
        DubbingSource.Capture(session.Project, session.Sequence, session.Sequence.VideoTracks.Single(DubbingSource.IsSource));

    [Fact]
    public void Caption_times_select_the_predominant_speaker_even_after_translation_and_voice_overrides_are_local()
    {
        var project = new Project
        {
            Id = "p",
            Media = [new MediaRef { Id = "source", HasAudio = true, Duration = S(20) }],
            Transcripts =
            [
                new MediaTranscript
                {
                    Id = "speech", MediaId = "source", MediaDuration = S(20),
                    Speakers = [new() { Id = "a", Name = "Ana" }, new() { Id = "b", Name = "Luis" }],
                    Words =
                    [
                        new() { Text = "Hi", Start = S(4), End = S(4.6), SpeakerId = "a" },
                        new() { Text = "you", Start = S(4.6), End = S(4.9), SpeakerId = "b" },
                        new() { Text = "fine", Start = S(5), End = S(5.7), SpeakerId = "b" },
                        new() { Text = "go", Start = S(6), End = S(6.5), SpeakerId = "a" },
                        new() { Text = "on", Start = S(6.5), End = S(7), SpeakerId = "b" },
                    ],
                },
            ],
        };
        var captions = new Track
        {
            Id = "captions", Kind = TrackKind.Video, Role = TrackRoles.Subtitles, Locked = true, Hidden = true,
            Clips = [Caption("a1", 1, "Hola,\nmundo"), Caption("a2", 2, "Bien"), Caption("a3", 3, "Sigue"),
                Caption("a4", 4, " "), Caption("a5", 5, "Omitir", enabled: false)],
        };
        var sequence = new Sequence
        {
            Id = "seq", VideoTracks = [captions],
            AudioTracks = [new Track { Id = "guide", Kind = TrackKind.Audio,
                Clips = [new Clip { Id = "voice", MediaId = "source", Start = S(1), SourceIn = S(4), SourceOut = S(10) }] }],
        };

        DubbingSource source = DubbingSource.Capture(project, sequence, captions);
        Assert.Equal(2, source.Skipped);
        Assert.Equal("Hola, mundo", source.Cues[0].Text);
        Assert.Equal(["Ana", "Luis", null], source.Cues.Select(c => c.Speaker));
        var cast = new DubbingCast { Speakers = { ["Ana"] = "dora", ["Luis"] = "alex" } };
        Assert.Equal("alex", cast.Resolve(source.Cues[1], new VoiceSettings("")).Voice);
        cast.Voices["a2"] = "otra";
        cast.Texts["a2"] = "¡Muy bien!";
        DubbingRequest request = cast.Prepare(source, new VoiceSettings("", Voice: "general"), fit: false);
        Assert.Equal(["dora", "otra", "general"], request.Lines.Select(line => line.Voice));
        Assert.Equal("¡Muy bien!", request.Lines[1].Text);
        Assert.Equal("Bien", captions.Clips[1].Generator!.Text);
        captions.Role = null;
        Assert.False(source.IsCurrent(project, sequence));
        Assert.False(DubbingSource.HasSubtitles(sequence));

        static Clip Caption(string id, int start, string text, bool enabled = true) => new()
        {
            Id = id, Start = S(start), SourceOut = S(1), Enabled = enabled,
            Generator = new ClipGenerator { Text = text, Style = new TextStyle() },
        };
    }

    [Fact]
    public void An_interview_uses_both_microphones_in_timeline_order_even_with_local_speaker_ids()
    {
        var (project, sequence, captions) = Interview();
        sequence.AudioTracks[0].Locked = true;
        DubbingSource source = DubbingSource.Capture(project, sequence, captions);
        Assert.Equal(["Ana", "Luis"], source.Cues.Select(c => c.Speaker));
        var cast = new DubbingCast { Speakers = { ["Ana"] = "dora", ["Luis"] = "alex" } };
        Assert.Equal(["dora", "alex"], cast.Prepare(source, new VoiceSettings(""), false).Lines.Select(l => l.Voice));
        sequence.AudioTracks.Reverse();
        Assert.True(source.IsCurrent(project, sequence));
        project.Transcripts[1].Speakers[0].Name = "Ricardo";
        Assert.False(source.IsCurrent(project, sequence));
    }

    [Fact]
    public void A_linked_camera_never_reintroduces_a_muted_disabled_or_offset_microphone()
    {
        var (project, sequence, captions) = Interview();
        IEnumerable<string?> Speakers() => DubbingSource.Capture(project, sequence, captions).Cues.Select(c => c.Speaker);
        Track mic = sequence.AudioTracks[0];
        mic.Muted = true;
        Assert.Equal([null, "Luis"], Speakers());
        mic.Muted = false;
        mic.Clips[0].Enabled = false;
        Assert.Equal([null, "Luis"], Speakers());
        mic.Clips[0].Enabled = true;
        sequence.VideoTracks[0].Clips[0].Start = S(4);
        Assert.Equal(["Ana", "Luis"], Speakers());
        sequence.AudioTracks.Remove(mic);
        sequence.VideoTracks[0].Clips[0].Start = S(0);
        Assert.Equal(["Ana", "Luis"], Speakers());
        sequence.VideoTracks[0].Hidden = true;
        Assert.Equal([null, "Luis"], Speakers());
    }

    [Fact]
    public void Muted_outputs_and_solo_routes_only_assign_speakers_that_survive_in_the_mix()
    {
        var (project, sequence, captions) = Interview();
        IEnumerable<string?> Speakers() => DubbingSource.Capture(project, sequence, captions).Cues.Select(c => c.Speaker);
        Track mic = sequence.AudioTracks[0];
        var bus = new AudioBus { Id = "voces", Muted = true };
        sequence.AudioBuses.Add(bus);
        mic.Output = bus.Id;
        Assert.Equal([null, "Luis"], Speakers());
        bus.Muted = false;
        bus.Solo = true;
        Assert.Equal(["Ana", null], Speakers());
        var send = new AudioSend { BusId = bus.Id };
        sequence.AudioTracks[1].Sends.Add(send);
        Assert.Equal(["Ana", "Luis"], Speakers());
        send.Muted = true;
        Assert.Equal(["Ana", null], Speakers());
        bus.Solo = false;
        sequence.AudioTracks[1].Solo = true;
        Assert.Equal([null, "Luis"], Speakers());
    }

    [Fact]
    public void Simultaneous_speakers_or_a_tie_use_the_default_and_duplicate_channels_do_not_add_time()
    {
        var (project, sequence, captions) = Interview();
        sequence.AudioTracks[1].Clips[0].Start = S(3);
        DubbingSource crossed = DubbingSource.Capture(project, sequence, captions);
        Assert.Equal([null, "Luis"], crossed.Cues.Select(c => c.Speaker));
        var cast = new DubbingCast { Speakers = { ["Ana"] = "dora", ["Luis"] = "alex" } };
        Assert.Equal("general", cast.Resolve(crossed.Cues[0], new VoiceSettings("", Voice: "general")).Voice);
        sequence.AudioTracks[1].Clips[0].Start = S(4);
        captions.Clips.RemoveAt(1);
        captions.Clips[0].SourceOut = S(8);
        Assert.Null(DubbingSource.Capture(project, sequence, captions).Cues[0].Speaker);
        sequence.AudioTracks[0].Clips[0].SourceOut = S(4);
        var secondChannel = sequence.AudioTracks[0].Clips[0].Clone();
        secondChannel.Id = "canal2";
        secondChannel.LinkId = null;
        sequence.AudioTracks.Add(new Track { Id = "copia", Kind = TrackKind.Audio, Clips = [secondChannel] });
        Assert.Equal("Luis", DubbingSource.Capture(project, sequence, captions).Cues[0].Speaker);
    }

    private static (Project Project, Sequence Sequence, Track Captions) Interview()
    {
        var project = new Project
        {
            Id = "entrevista",
            Media =
            [
                new MediaRef { Id = "a", HasVideo = true, HasAudio = true, Duration = S(12) },
                new MediaRef { Id = "b", HasAudio = true, Duration = S(12) },
            ],
            Transcripts = [Speech("a", "Ana", 1), Speech("b", "Luis", 7)],
        };
        var mic = new Clip { Id = "micro1", MediaId = "a", SourceIn = S(1), SourceOut = S(5), LinkId = "par" };
        var camera = mic.Clone();
        camera.Id = "imagen";
        var other = new Clip { Id = "micro2", MediaId = "b", Start = S(4), SourceIn = S(7), SourceOut = S(11) };
        var captions = new Track
        {
            Id = "sub", Kind = TrackKind.Video, Role = TrackRoles.Subtitles,
            Clips = [Caption("pregunta", 0), Caption("respuesta", 4)],
        };
        var sequence = new Sequence
        {
            Id = "secuencia",
            VideoTracks = [new Track { Id = "v1", Kind = TrackKind.Video, Clips = [camera] }, captions],
            AudioTracks =
            [
                new Track { Id = "a1", Kind = TrackKind.Audio, Clips = [mic] },
                new Track { Id = "a2", Kind = TrackKind.Audio, Clips = [other] },
            ],
        };
        project.Sequences.Add(sequence);
        return (project, sequence, captions);

        static MediaTranscript Speech(string id, string name, int start) => new()
        {
            Id = "trans-" + id, MediaId = id, MediaDuration = S(12),
            Speakers = [new() { Id = "local", Name = name }],
            Words = [new() { Text = "Hello", Start = S(start), End = S(start + 4), SpeakerId = "local" }],
        };

        static Clip Caption(string id, int start) => new()
        {
            Id = id, Start = S(start), SourceOut = S(4), Generator = new ClipGenerator { Text = id, Style = new TextStyle() },
        };
    }

    [Fact]
    public void A_long_line_uses_a_second_lane_without_cutting_or_pushing_audio_and_the_entire_edit_is_undoable() => UiThread.Run(async () =>
    {
        using var folder = new TempDirectory();
        EditorSession session = WithSubtitles();
        DubbingSource source = Read(session);
        string before = ProjectSerializer.Serialize(session.Project);
        int history = session.History.Count;
        int originalTracks = session.Sequence.AudioTracks.Count;
        var cast = new DubbingCast();
        cast.Texts[source.Cues[2].ClipId] = source.Cues[1].Text;
        using (var workspace = new DubbingWorkspace(folder.Path))
        {
            DubbingReview review = await workspace.GenerateAsync(cast.Prepare(source, new VoiceSettings(""), false),
                (s, _, _) => Task.FromResult(Sound(s.Text == source.Cues[0].Text ? 2.25 : 0.5)), Ignore, CancellationToken.None);
            Assert.Equal(1, review.Overruns);
            Assert.Equal(S(1.25), review.Lines[0].Overrun);
            Assert.Equal([0, 1, 0], review.Lines.Select(line => line.Lane));
            Assert.True(session.InsertDubbing(workspace, review));
        }

        Assert.Equal(history + 1, session.History.Count);
        Assert.Equal(originalTracks + 2, session.Sequence.AudioTracks.Count);
        Assert.Equal(2, session.Project.Media.Count);
        Assert.True(source.IsCurrent(session.Project, session.Sequence));
        Assert.Equal([(S(1), S(3.25)), (S(5), S(5.5))], session.Sequence.AudioTracks[^2].Clips.Select(c => (c.Start, c.End)));
        Assert.Equal(S(2), Assert.Single(session.Sequence.AudioTracks[^1].Clips).Start);
        Assert.Equal(source.Cues[0].Text, session.SelectedGeneratedVoice()!.Value.Settings.Text);
        Assert.All(session.Project.Media, m => Assert.True(File.Exists(m.Path)));
        Assert.Empty(ModelValidator.Validate(session.Project));
        string after = ProjectSerializer.Serialize(session.Project);
        Assert.True(session.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(session.Project));
        Assert.True(session.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(session.Project));
        Assert.All(session.Project.Media, m => Assert.NotNull(VoiceFiles.ReadSettings(m.Path)));
    });

    [Fact]
    public void A_faster_reading_is_kept_only_if_shorter_and_edits_regenerate_only_the_changed_line() => UiThread.Run(async () =>
    {
        using var folder = new TempDirectory();
        using var workspace = new DubbingWorkspace(folder.Path);
        EditorSession session = WithSubtitles();
        DubbingSource source = Read(session);
        var cast = new DubbingCast();
        var calls = new List<VoiceSettings>();
        Task<SynthesizedVoice> Speak(VoiceSettings settings, double from, double to)
        {
            Assert.InRange(from, 0, to);
            Assert.InRange(to, from, 1);
            calls.Add(settings);
            double length = settings.Text == source.Cues[0].Text ? settings.Speed > 1 ? 0.9 : 1.2
                : settings.Text == source.Cues[1].Text ? settings.Speed > 1 ? 1.8 : 1.5 : 0.5;
            return Task.FromResult(Sound(length));
        }

        DubbingRequest Request() => cast.Prepare(source, new VoiceSettings(""), true);
        DubbingReview first = await workspace.GenerateAsync(Request(), Speak, Ignore, CancellationToken.None);
        Assert.Equal(5, calls.Count);
        Assert.Equal(1, first.Adjusted);
        Assert.Equal(1, first.Overruns);
        Assert.Equal(1, first.Tracks);
        Assert.Equal(1.35, calls.Max(s => s.Speed));
        Assert.Equal(S(0.9), first.Lines[0].Audio.Duration);
        Assert.Equal(1, first.Lines[1].Audio.Settings.Speed);
        Assert.Equal(S(0.5), first.Lines[1].Overrun);
        Assert.Equal(first.Lines[0].Audio.Settings, VoiceFiles.ReadSettings(first.Lines[0].Audio.Path));

        cast.Texts[source.Cues[1].ClipId] = "Hola";
        DubbingReview fixedRead = await workspace.GenerateAsync(Request(), Speak, Ignore, CancellationToken.None);
        Assert.Equal(6, calls.Count);
        Assert.Equal(0, fixedRead.Overruns);
        Assert.Equal(first.Lines[0].Audio.Path, fixedRead.Lines[0].Audio.Path);
        Assert.True(session.InsertDubbing(workspace, fixedRead));
        workspace.Dispose();
        Assert.False(File.Exists(first.Lines[1].Audio.Path));
        Assert.Equal(3, Directory.GetFiles(folder.Path, "*.wav", SearchOption.AllDirectories).Length);
    });

    [Fact]
    public void Caption_changes_during_synthesis_reject_the_draft_and_discard_only_its_files() => UiThread.Run(async () =>
    {
        using var folder = new TempDirectory();
        string original = folder.File("original.wav");
        File.WriteAllText(original, "original");
        EditorSession session = WithSubtitles();
        DubbingSource source = Read(session);
        int history = session.History.Count;
        using (var workspace = new DubbingWorkspace(folder.Path))
        {
            DubbingReview draft = await workspace.GenerateAsync(new DubbingCast().Prepare(source, new VoiceSettings(""), true),
                (_, _, _) => Task.FromResult(Sound(0.5)), Ignore, CancellationToken.None);
            session.Sequence.GetClip(source.Cues[0].ClipId).Clip.Generator!.Text = "Cambiado en otra sesión";
            Assert.False(session.InsertDubbing(workspace, draft));
        }

        Assert.Equal(history, session.History.Count);
        Assert.Empty(session.Project.Media);
        Assert.Equal([original], Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cancellation_or_a_module_failure_in_the_middle_does_not_import_or_leave_partial_audio(bool cancel) => UiThread.Run(async () =>
    {
        using var folder = new TempDirectory();
        EditorSession session = WithSubtitles();
        string before = ProjectSerializer.Serialize(session.Project);
        using var abort = new CancellationTokenSource();
        int calls = 0;
        Task<SynthesizedVoice> Speak(VoiceSettings settings, double from, double to)
        {
            if (++calls == 2)
            {
                if (cancel) abort.Cancel();
                else throw new VoiceException("Fallo simulado");
            }

            return Task.FromResult(Sound(0.5));
        }

        using (var workspace = new DubbingWorkspace(folder.Path))
        {
            DubbingRequest request = new DubbingCast().Prepare(Read(session), new VoiceSettings(""), false);
            Task<DubbingReview> run = workspace.GenerateAsync(request, Speak, Ignore, abort.Token);
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            else await Assert.ThrowsAsync<VoiceException>(() => run);
        }

        Assert.Equal(2, calls);
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
        Assert.Equal(before, ProjectSerializer.Serialize(session.Project));
    });
}
