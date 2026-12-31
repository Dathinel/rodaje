using System.Diagnostics;
using Rodaje.App.Services;
using Rodaje.App.Services.Effects;
using Rodaje.App.Tests.Support;
using Rodaje.App.Views.Vision;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media.Proxies;
using Rodaje.Media.Video;
using Rodaje.Playback.Composition;

namespace Rodaje.App.Tests.Effects;

/// <summary>
/// «Quitar fondo» dejaba un video gris solo del tramo de origen que tenía el clip: al alargar un borde o deslizar el
/// contenido, la parte nueva se veía con el último (o el primer) cuadro de la máscara y había que rehacerla a mano.
/// Ahora <see cref="MatteFollower"/> calcula solo el tramo que falta y <see cref="MatteReader"/> lo lee junto al principal.
/// </summary>
public sealed class MatteFollowerTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly List<MatteGap> _asked = [];
    private readonly List<string> _refreshed = [];
    private readonly List<(string File, double Seconds)> _decoded = [];
    private bool _moduleWorks = true;

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Alargar_por_la_derecha_calcula_solo_el_tramo_nuevo_y_el_lector_lo_usa() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, string matte) = await ClipWithMatteAsync();
        var reader = new MatteReader(Open);

        // Antes de alargar: el segundo 6,5 del origen cae fuera del video gris (del 2 al 6).
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(2))));
        await follower.Idle;

        MatteGap gap = Assert.Single(_asked);
        Assert.Equal((180L, 60), (gap.First, gap.Count));
        Assert.Equal(Path.Combine(_dir.Path, "fondo.120+60.mkv"), gap.Output);
        Assert.False(gap.HighQuality);
        Assert.Equal([matte], _refreshed);

        Assert.True(reader.TryGet(matte, 6.5 - 2, out MatteFrame? frame));
        Assert.NotNull(frame);
        (string file, double seconds) = _decoded[^1];
        Assert.Equal("fondo.120+60.mkv", file);
        Assert.Equal(15.5 / 30, seconds, 6);

        // Lo que ya estaba cubierto sigue saliendo del principal.
        Assert.True(reader.TryGet(matte, 1, out _));
        Assert.Equal("fondo.mkv", _decoded[^1].File);
        reader.Clear();
    });

    [Fact]
    public void Alargar_por_la_izquierda_calcula_lo_de_antes_del_primer_cuadro_y_recortar_no_pide_nada() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, string matte) = await ClipWithMatteAsync();
        var reader = new MatteReader(Open);

        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.In, Time.FromSeconds(-1))));
        await follower.Idle;

        MatteGap gap = Assert.Single(_asked);
        Assert.Equal((30L, 30), (gap.First, gap.Count));
        Assert.Equal(Path.Combine(_dir.Path, "fondo.-30+30.mkv"), gap.Output);

        // El segundo 1,5 del origen queda medio segundo antes del primer cuadro del principal: antes valía ese primer cuadro.
        Assert.True(reader.TryGet(matte, 1.5 - 2, out _));
        Assert.Equal("fondo.-30+30.mkv", _decoded[^1].File);
        Assert.Equal(15.5 / 30, _decoded[^1].Seconds, 6);

        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.In, Time.FromSeconds(2.5))));
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(-1))));
        await follower.Idle;
        Assert.Single(_asked);
        reader.Clear();
    });

    [Fact]
    public void Deslizar_el_contenido_calcula_lo_que_asoma_por_el_lado_que_toca() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, _) = await ClipWithMatteAsync();

        Assert.True(session.Execute(Edits.Slip(session.SequenceId, clipId, Time.FromSeconds(1))));
        await follower.Idle;

        Clip clip = session.Sequence.FindClip(clipId)!.Value.Clip;
        Assert.NotEqual(Time.FromSeconds(2), clip.SourceIn);
        (long first, int count) = VisionTools.FrameSpan(clip, Rational.Fps30);
        MatteGap gap = Assert.Single(_asked);
        Assert.Equal(30, gap.Count);
        Assert.Equal(first < 60 ? first : 180, gap.First);
        Assert.Equal(first < 60 ? 60 : first + count, gap.First + gap.Count);
    });

    [Fact]
    public void Deshacer_y_rehacer_no_cambian_el_proyecto_ni_repiten_el_calculo() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, _) = await ClipWithMatteAsync();
        int steps = session.History.Count;

        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(2))));
        await follower.Idle;

        // El tramo no es un paso del historial: un Ctrl+Z deshace el recorte y nada más.
        Assert.Equal(steps + 1, session.History.Count);
        Assert.True(session.Undo());
        await follower.Idle;
        Assert.Equal(Time.FromSeconds(6), session.Sequence.FindClip(clipId)!.Value.Clip.SourceOut);
        Assert.True(session.Redo());
        await follower.Idle;
        Assert.True(session.Execute(Edits.Split(session.SequenceId, clipId, Time.FromSeconds(3))));
        await follower.Idle;

        Assert.Single(_asked);
    });

    [Fact]
    public void Un_arrastre_se_mira_al_soltar_y_pide_un_solo_tramo() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, _) = await ClipWithMatteAsync();

        session.BeginGesture("Recortar");
        Assert.True(session.TryExecute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(1))));
        Assert.True(session.TryExecute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(1))));
        await follower.Idle;
        Assert.Empty(_asked);

        session.EndGesture();
        await follower.Idle;
        Assert.Equal((180L, 60), (Assert.Single(_asked).First, _asked[0].Count));
    });

    [Fact]
    public void Sin_modulo_no_insiste_con_el_mismo_tramo() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, _) = await ClipWithMatteAsync();
        _moduleWorks = false;

        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(2))));
        await follower.Idle;
        Assert.True(session.Execute(Edits.SetClipEnabled(session.SequenceId, clipId, false)));
        await follower.Idle;

        Assert.Single(_asked);
        Assert.Empty(_refreshed);
    });

    /// <summary>
    /// Abrir un proyecto con un clip que sobrepasa su video gris lanzaba solo el cálculo de IA. Lo que ya faltaba al abrir
    /// espera a que el clip cambie (o a que se vuelva a usar «Quitar fondo»), como cualquier otro tramo.
    /// </summary>
    [Fact]
    public void Abrir_el_proyecto_no_calcula_lo_que_ya_faltaba_y_cambiar_el_clip_si() => UiThread.Run(async () =>
    {
        (EditorSession session, MatteFollower follower, string clipId, _) = await ClipWithMatteAsync();
        _moduleWorks = false;
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(2))));
        await follower.Idle;
        Assert.True(await session.SaveAsAsync(_dir.File("proyecto.rodaje")));
        _asked.Clear();
        _moduleWorks = true;

        Assert.True(await session.OpenProjectAsync(_dir.File("proyecto.rodaje")));
        await follower.Idle;
        Assert.Empty(_asked);

        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(1))));
        await follower.Idle;
        Assert.Equal((180L, 90), (Assert.Single(_asked).First, _asked[0].Count));
    });

    [Fact]
    public void El_primer_hueco_salta_lo_que_cubren_el_principal_y_los_tramos()
    {
        MatteSegment[] segments = [new(-30, 30, "a"), new(120, 20, "b"), new(160, 20, "c")];

        Assert.Null(MatteSegments.FirstGap(-30, 140, 120, segments));
        Assert.Equal((-40L, 10), MatteSegments.FirstGap(-40, 140, 120, segments));
        Assert.Equal((140L, 20), MatteSegments.FirstGap(0, 200, 120, segments));
        Assert.Equal((180L, 20), MatteSegments.FirstGap(150, 200, 120, [.. segments, new(140, 20, "d")]));
        Assert.Equal((300L, 5), MatteSegments.FirstGap(300, 305, 120, segments));
    }

    [Fact]
    public void Los_tramos_se_reconocen_por_su_nombre_y_lo_demas_se_ignora()
    {
        string matte = Touch("fondo-abc.mkv");
        Touch("fondo-abc.-30+30.mkv");
        Touch("fondo-abc.120+60.mkv");
        Touch("fondo-abc.120+60.mkv.rodaje-tmp");
        Touch("fondo-abc.nota.mkv");
        Touch("fondo-abcd.0+5.mkv");

        Assert.Equal([(-30L, 30), (120L, 60)], MatteSegments.Find(matte).Select(s => (s.First, s.Count)));
        Assert.Equal(Path.Combine(_dir.Path, "fondo-abc.-30+30.mkv"), MatteSegments.PathFor(matte, -30, 30));
    }

    /// <summary>El seguidor se fía de los cuadros que dice el archivo: los del FFV1 en Matroska que escribe «Quitar fondo» deben ser exactos.</summary>
    [Fact]
    public async Task El_video_gris_de_verdad_dice_cuantos_cuadros_tiene()
    {
        if (FfmpegExecutable.TryLocate(out _) is not { } ffmpeg)
        {
            return;
        }

        string output = _dir.File("gris.mkv");
        var start = new ProcessStartInfo(ffmpeg.Path) { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in VisionTools.EncoderArguments(64, 36, new Rational(30000, 1001), output))
        {
            start.ArgumentList.Add(argument);
        }

        using (Process process = Process.Start(start)!)
        {
            Task<string> errors = process.StandardError.ReadToEndAsync();
            var gray = new byte[64 * 36];
            for (int i = 0; i < 45; i++)
            {
                process.StandardInput.BaseStream.Write(gray);
            }

            process.StandardInput.BaseStream.Close();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(limit.Token);
            Assert.True(process.ExitCode == 0, await errors);
        }

        using ThumbnailDecoder decoder = ThumbnailDecoder.Open(output);
        Assert.Equal(45, decoder.Stream.FrameCount);
    }

    /// <summary>Un clip de 10 s dejado en el tramo 2–6 s del origen, con su video gris de 120 cuadros (a 30 por segundo).</summary>
    private async Task<(EditorSession Session, MatteFollower Follower, string ClipId, string Matte)> ClipWithMatteAsync(Func<string, (long Frames, int Side)?>? probe = null, FakeDialogs? dialogs = null)
    {
        string video = _dir.File("toma.mp4");
        string matte = Touch("fondo.mkv");
        var prober = new FakeProber();
        var session = new EditorSession(new FakePlayback(), prober, dialogs ?? new FakeDialogs(), new SequentialIdGenerator());
        prober.Video(video, 10);
        ImportResult imported = await session.ImportMediaAsync([video]);
        Assert.True(session.AppendToTimeline(imported.MediaIds[0]));
        string clipId = session.Sequence.VideoTracks[0].Clips[0].Id;
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.In, Time.FromSeconds(2))));
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(-4))));
        var follower = new MatteFollower(session, Extend, _refreshed.Add, probe ?? (path => File.Exists(path) ? (120, 512) : null));
        Assert.True(session.Execute(Edits.SetImageMask(session.SequenceId, clipId, LutReference.ForFile(matte), Time.FromSeconds(2))));
        await follower.Idle;
        Assert.Empty(_asked);
        return (session, follower, clipId, matte);
    }

    private Task<bool> Extend(MatteGap gap)
    {
        _asked.Add(gap);
        if (_moduleWorks)
        {
            File.WriteAllBytes(gap.Output, []);
        }

        return Task.FromResult(_moduleWorks);
    }

    private string Touch(string name)
    {
        string path = _dir.File(name);
        File.WriteAllBytes(path, []);
        return path;
    }

    private Decoder Open(string path) => new Decoder(this, Path.GetFileName(path));

    private sealed class Decoder(MatteFollowerTests owner, string file) : IMatteDecoder
    {
        public Rational FrameRate => Rational.Fps30;

        public int DisplayHeight => 4;

        public long FrameCount => 120;

        public BgraImage? Decode(Time sourceTime, int height)
        {
            owner._decoded.Add((file, sourceTime.ToSeconds()));
            return new BgraImage(4, height, new byte[4 * height * 4]);
        }

        public void Dispose()
        {
        }
    }
    [Fact]
    public void Una_mascara_que_vuelve_a_estar_disponible_se_sondea_otra_vez() => UiThread.Run(async () =>
    {
        bool available = false;
        (EditorSession session, MatteFollower follower, string clipId, string matte) =
            await ClipWithMatteAsync(_ => available ? (120L, 512) : null);
        Assert.True(session.Execute(Edits.SetClipEnabled(session.SequenceId, clipId, false)));
        await follower.Idle;
        available = true;
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(2))));
        await follower.Idle;
        Assert.Equal(matte, Assert.Single(_asked).Matte);
    });
    [Fact]
    public void Abrir_otro_proyecto_durante_el_sondeo_descarta_el_hueco_anterior() => UiThread.Run(async () =>
    {
        bool hold = false;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        (EditorSession session, MatteFollower follower, string clipId, _) = await ClipWithMatteAsync(_ =>
        {
            if (hold)
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("No se soltó el sondeo.");
            }
            return (120, 512);
        }, new FakeDialogs { Choice = UnsavedChangesChoice.Discard });
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        ((Dictionary<string, (long Frames, int Side)?>)typeof(MatteFollower).GetField("_probed", flags)!.GetValue(follower)!).Clear();
        ((HashSet<string>)typeof(MatteFollower).GetField("_givenUp", flags)!.GetValue(follower)!).Add("fallo anterior");
        hold = true;
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, clipId, TrimEdge.Out, Time.FromSeconds(2))));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        try
        {
            Assert.True(await session.NewProjectAsync());
        }
        finally
        {
            release.Set();
        }
        await follower.Idle;
        Assert.Empty(_asked);
    });

}
