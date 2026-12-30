using System.Text;
using Dathinel.Sala;
using Rodaje.App.Services.Collab;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;

namespace Rodaje.App.Tests.Collab;

public sealed class ProjectShareTests
{
    private sealed class FakeSource(Func<Task<ProjectSnapshot>> make, int steps = 0) : ICollabProjectSource
    {
        public FakeSource(Func<ProjectSnapshot> make, int steps = 0)
            : this(() => Task.FromResult(make()), steps)
        {
        }

        public async Task<ProjectSnapshot> CaptureAsync(IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken)
        {
            for (int i = 1; i <= steps; i++)
            {
                await Task.Delay(120, cancellationToken);
                progress?.Report((i, steps));
            }

            return await make().WaitAsync(cancellationToken);
        }
    }

    private static ProjectSnapshot Snapshot(string? json = null, IReadOnlyList<MediaManifestEntry>? media = null) =>
        new("Proyecto de prueba", Encoding.UTF8.GetBytes(json ?? ProjectWire.ToJson(ModelSamples.ValidProject())), 7, media ?? []);

    [SalaFact]
    public async Task El_invitado_recibe_el_proyecto_sin_rutas_con_sus_versiones_y_los_medios_por_huella()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        MediaManifestEntry entry = new("m1", "toma 1.mp4", 1234, new string('a', 64));
        using ProjectShareHost share = new(host, new FakeSource(() => Snapshot(media: [entry])), host.RoomFolder);

        ReceivedProject received = await ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("Proyecto de prueba", received.Name);
        Assert.Equal(7, received.Seq);
        Assert.Equal([entry], received.Media);
        Assert.Equal(2, received.Project.Media.Count);
        Assert.All(received.Project.Media, m =>
        {
            Assert.False(Path.IsPathRooted(m.Path), m.Path);
            Assert.StartsWith(MediaPlaceholders.MediaFolder, m.Path, StringComparison.Ordinal);
        });
        Assert.Equal(SharedState.Capture(ModelSamples.ValidProject()).Hash, SharedState.Capture(received.Project).Hash);
        // Leído y comprobado, el archivo recibido ya no hace falta: no se acumula uno por cada entrada.
        Assert.Empty(Directory.GetFiles(Path.Combine(guest.RoomFolder, "recibido")));
    }

    [SalaFact]
    public async Task En_compartido_quedan_la_ultima_copia_y_la_anterior_y_al_terminar_se_borra_la_carpeta()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        // Cada cambio confirmado da otra huella: aquí, el mismo proyecto con un espacio más.
        string json = ProjectWire.ToJson(ModelSamples.ValidProject());
        int served = 0;
        ProjectShareHost share = new(host, new FakeSource(() => Snapshot(json + new string(' ', Interlocked.Increment(ref served) - 1))), host.RoomFolder);
        string shared = Path.Combine(host.RoomFolder, "compartido");
        string Hash(int spaces) => ShareMessages.Sha256(Encoding.UTF8.GetBytes(json + new string(' ', spaces)));
        string[] Copies() => [.. Directory.GetFiles(shared).Select(f => Path.GetFileNameWithoutExtension(f)).Order()];

        for (int i = 0; i < 3; i++)
        {
            await ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));
        }

        Assert.Equal(new[] { Hash(1), Hash(2) }.Order(), Copies());
        // La más vieja también se retiró de la sala: pedirla por su huella ya no da nada.
        await Assert.ThrowsAsync<CollabException>(() => guest.RequestBlobAsync(guest.HostKey, Hash(0), Encoding.UTF8.GetByteCount(json),
            Path.Combine(guest.RoomFolder, "recibido", "vieja.rodaje"), ShareMessages.MaxProjectBytes).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(guest.RoomFolder, "recibido")), f => Path.GetFileName(f) == "vieja.rodaje");

        share.Dispose();
        Assert.False(Directory.Exists(shared));
    }

    [SalaFact]
    public async Task La_copia_anterior_que_otro_miembro_aun_puede_estar_bajando_no_se_retira_y_nunca_quedan_mas_de_dos()
    {
        (RoomService host, RoomService luis, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService l = luis;
        await using RoomService eva = new(CollabHarness.Env(), new RecordingHandler());
        CollabInvitation invite = await host.CreateInviteAsync(TimeSpan.FromMinutes(10));
        Task joining = eva.JoinAsync(invite.Link, "Eva", CollabHarness.TempFolder());
        await CollabHarness.Until(() => host.State.Requests.Count == 1, "la solicitud de Eva");
        await host.ApproveAsync(host.State.Requests[0].Key, Rol.Editar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));

        // Cada petición sale con otra huella, como si el proyecto cambiara entre una y otra.
        string json = ProjectWire.ToJson(ModelSamples.ValidProject());
        int served = 0;
        using ProjectShareHost share = new(host, new FakeSource(() => Snapshot(json + new string(' ', Interlocked.Increment(ref served) - 1))), host.RoomFolder);
        string shared = Path.Combine(host.RoomFolder, "compartido");
        string Hash(int spaces) => ShareMessages.Sha256(Encoding.UTF8.GetBytes(json + new string(' ', spaces)));
        string[] Copies() => [.. Directory.GetFiles(shared).Select(f => Path.GetFileNameWithoutExtension(f)).Order()];

        await ProjectShareGuest.ReceiveAsync(luis, luis.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));
        await ProjectShareGuest.ReceiveAsync(eva, eva.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));

        // La de Luis sigue ofrecida: una descarga suya a medias (o empezada tarde) todavía termina.
        Assert.Equal(new[] { Hash(0), Hash(1) }.Order(), Copies());
        string again = Path.Combine(luis.RoomFolder, "recibido", "otra-vez.rodaje");
        await luis.RequestBlobAsync(luis.HostKey, Hash(0), Encoding.UTF8.GetByteCount(json), again, ShareMessages.MaxProjectBytes).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(json, File.ReadAllText(again));

        // Con una tercera se va la más vieja: quedan la última y la anterior, nunca más de dos.
        await ProjectShareGuest.ReceiveAsync(luis, luis.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(new[] { Hash(1), Hash(2) }.Order(), Copies());
        await ProjectShareGuest.ReceiveAsync(eva, eva.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(new[] { Hash(2), Hash(3) }.Order(), Copies());
    }

    [SalaFact]
    public async Task Mientras_el_anfitrion_prepara_los_medios_el_invitado_ve_el_avance_por_pasos_y_con_porcentaje()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        using ProjectShareHost share = new(host, new FakeSource(() => Snapshot(), steps: 4), host.RoomFolder);
        List<ShareProgress> seen = [];

        await ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder, new SyncProgress<ShareProgress>(seen.Add)).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, seen[0].Step);
        Assert.Null(seen[0].Fraction);
        Assert.Contains(seen, p => p.Step == 2 && p.Fraction is > 0 and <= 1 && p.Text.Contains("de 4", StringComparison.Ordinal));
        Assert.Contains(seen, p => p.Step == 3 && p.Fraction == 1);
        Assert.Equal(seen.OrderBy(p => p.Step).Select(p => p.Step), seen.Select(p => p.Step));
        Assert.All(seen, p => Assert.Equal(ProjectShareGuest.Steps, p.Steps));
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value)
        {
            lock (this)
            {
                report(value);
            }
        }
    }

    [SalaFact]
    public async Task Pedir_el_proyecto_muchas_veces_no_acumula_trabajo_en_el_anfitrion()
    {
        // Revisión, hallazgo 5: cada «pedir-proyecto» creaba otra tarea que esperaba al semáforo sin límite; un miembro
        // insistente acumulaba trabajo por delante de los invitados legítimos.
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int captures = 0;
        int projects = 0;
        var source = new FakeSource(async () =>
        {
            Interlocked.Increment(ref captures);
            await gate.Task;
            return Snapshot();
        });
        using ProjectShareHost share = new(host, source, host.RoomFolder);
        guest.DirectReceived += (_, m) =>
        {
            if (ShareMessages.Type(m) == ShareMessages.Project)
            {
                Interlocked.Increment(ref projects);
            }
        };

        for (int i = 0; i < 6; i++)
        {
            await guest.SendDirectAsync(ShareMessages.Make(ShareMessages.Ask), guest.HostKey);
        }

        await CollabHarness.Until(() => Volatile.Read(ref captures) >= 1, "la primera copia");
        gate.TrySetResult();
        await CollabHarness.Until(() => Volatile.Read(ref projects) >= 1, "la copia recibida");
        await Task.Delay(1500);
        Assert.True(Volatile.Read(ref captures) <= 2, $"se prepararon {captures} copias para 6 peticiones del mismo miembro");
    }

    [SalaFact]
    public async Task Un_anfitrion_que_manda_una_ruta_de_red_en_un_medio_no_entra_en_el_proyecto_del_invitado()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        string json = ProjectWire.ToJson(ModelSamples.ValidProject());
        string hostile = json.Replace("\"id\":\"m1\"", "\"id\":\"m1\",\"path\":\"\\\\\\\\atacante\\\\recurso\\\\toma.mp4\"", StringComparison.Ordinal);
        Assert.NotEqual(json, hostile);
        using ProjectShareHost share = new(host, new FakeSource(() => Snapshot(hostile)), host.RoomFolder);

        CollabException ex = await Assert.ThrowsAsync<CollabException>(() => ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Contains("no se puede abrir", ex.Message, StringComparison.Ordinal);
    }

    [SalaFact]
    public async Task Cancelar_mientras_se_espera_la_respuesta_termina_la_tarea_cancelada()
    {
        // Revisión, hallazgo 9: el bucle de espera no comprobaba el token y seguía girando hasta agotar el plazo.
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        // Sin ProjectShareHost: nadie contesta el «pedir-proyecto» y el invitado solo espera.
        using var cancel = new CancellationTokenSource();

        Task receive = ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder, cancellationToken: cancel.Token);
        await Task.Delay(300);
        cancel.Cancel();

        Task winner = await Task.WhenAny(receive, Task.Delay(TimeSpan.FromSeconds(1)));
        Assert.Same(receive, winner);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receive);
    }

    [SalaFact]
    public async Task Si_el_anfitrion_manda_algo_que_no_es_un_proyecto_o_falla_el_invitado_lo_sabe_con_un_texto()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        bool broken = true;
        using ProjectShareHost share = new(host, new FakeSource(() => broken
            ? throw new InvalidOperationException("el disco se rompió")
            : Snapshot("esto no es un proyecto")), host.RoomFolder);

        CollabException failed = await Assert.ThrowsAsync<CollabException>(() => ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Contains("No se pudo preparar", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("disco", failed.Message, StringComparison.Ordinal);

        broken = false;
        CollabException garbage = await Assert.ThrowsAsync<CollabException>(() => ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Contains("no se puede abrir", garbage.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Mi proyecto", "Mi proyecto")]
    [InlineData(@"..\..\Windows\evil", "evil")]
    [InlineData("a<b>c:d?e", "de")]
    [InlineData("   ", "Proyecto de la sala")]
    [InlineData("con\u0000nulo", "connulo")]
    [InlineData("CON", "_CON")]
    [InlineData("com1.v2", "_com1.v2")]
    public void El_nombre_del_archivo_nunca_trae_carpetas_ni_caracteres_prohibidos(string entrada, string esperado) =>
        Assert.Equal(esperado, ProjectShareGuest.ProjectFileName(entrada));

    [Fact]
    public void Un_id_con_caracteres_raros_no_cuela_una_ruta()
    {
        MediaRef m = new() { Id = @"..\..\Windows\x:y" };
        string placeholder = MediaPlaceholders.PlaceholderFor(m, 3);
        Assert.False(Path.IsPathRooted(placeholder));
        Assert.DoesNotContain("..", placeholder, StringComparison.Ordinal);
        Assert.Equal(MediaPlaceholders.MediaFolder + Path.DirectorySeparatorChar + "Windowsxy", placeholder);
    }
    [SalaFact]
    public async Task Quien_espera_turno_para_recibir_el_proyecto_oye_que_su_pedido_sigue_vivo()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        await using RoomService second = new(CollabHarness.Env());
        CollabInvitation again = await host.CreateInviteAsync(TimeSpan.FromMinutes(5));
        Task joining = second.JoinAsync(again.Link, "Eva", CollabHarness.TempFolder());
        await CollabHarness.Until(() => host.State.Requests.Count == 1, "la solicitud de Eva");
        await host.ApproveAsync(host.State.Requests[0].Key, Dathinel.Sala.Rol.Editar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));

        // El turno de Luis tarda (calcular el manifiesto de un proyecto grande pasa del minuto de espera de Eva).
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int captures = 0;
        var source = new FakeSource(async () =>
        {
            Interlocked.Increment(ref captures);
            await gate.Task;
            return Snapshot();
        });
        using ProjectShareHost share = new(host, source, host.RoomFolder) { QueueSignal = TimeSpan.FromMilliseconds(200) };
        int signs = 0;
        second.DirectReceived += (_, m) =>
        {
            if (ShareMessages.Type(m) == ShareMessages.Preparing)
            {
                Interlocked.Increment(ref signs);
            }
        };

        await guest.SendDirectAsync(ShareMessages.Make(ShareMessages.Ask), guest.HostKey);
        await CollabHarness.Until(() => Volatile.Read(ref captures) == 1, "la copia de Luis en marcha");
        List<ShareProgress> seen = [];
        Task<ReceivedProject> waiting = ProjectShareGuest.ReceiveAsync(second, second.RoomFolder, new SyncProgress<ShareProgress>(seen.Add));
        await CollabHarness.Until(() => Volatile.Read(ref signs) >= 2, "las señales de vida de quien espera turno");
        Assert.Equal(1, Volatile.Read(ref captures));
        await CollabHarness.Until(() =>
        {
            lock (seen)
            {
                return seen.Any(p => p.Text.Contains("en la cola", StringComparison.Ordinal));
            }
        }, "el aviso de que espera turno");
        lock (seen)
        {
            // Aún no se prepara nada suyo: antes veía «preparando tus archivos (0 de 1)» con 0 %.
            Assert.DoesNotContain(seen, p => p.Text.Contains("preparando tus archivos", StringComparison.Ordinal));
            Assert.All(seen, p => Assert.Null(p.Fraction));
        }

        gate.TrySetResult();
        Assert.Equal(7, (await waiting.WaitAsync(TimeSpan.FromSeconds(30))).Seq);
    }
    [SalaFact]
    public async Task Una_copia_truncada_se_reescribe_antes_de_ofrecer_el_proyecto()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        ProjectSnapshot snapshot = Snapshot();
        string folder = Path.Combine(host.RoomFolder, "compartido");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, ShareMessages.Sha256(snapshot.Json) + ".rodaje");
        File.WriteAllBytes(file, [1]);
        using ProjectShareHost share = new(host, new FakeSource(() => snapshot), host.RoomFolder);
        await ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(snapshot.Json, File.ReadAllBytes(file));
        await ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder).WaitAsync(TimeSpan.FromSeconds(30));
    }

}
