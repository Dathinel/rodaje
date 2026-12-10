using System.Text.Json;
using Dathinel.Sala;
using Rodaje.App.Services;
using Rodaje.App.Services.Collab;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Tests.Collab;

/// <summary>
/// Lo que <see cref="CollabHost"/> une: la sala, la sesión del editor y los servicios de cada papel. Dos equipos de verdad
/// (cada uno con su sesión y su <c>dathinel-red</c>) en el hilo de interfaz de prueba.
/// </summary>
public sealed class CollabHostTests
{
    /// <summary>Un equipo: su sesión del editor y su colaboración, con los datos en carpetas temporales.</summary>
    private sealed class Seat
    {
        public Seat(FakeProber? prober = null, Func<string, CancellationToken, Task<string?>>? hasher = null, string? red = null, TimeSpan? mediaRetry = null)
        {
            SynchronizationContext ui = SynchronizationContext.Current!;
            Session = new EditorSession(new FakePlayback(), prober ?? new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
            Collab = new CollabHost(CollabHarness.TempFolder(), work => ui.Post(_ => work(), null), "1.0.4", red ?? CollabHarness.RedPath, red: () => Red.SinRele)
            {
                MediaHasher = hasher,
                MediaRetry = mediaRetry ?? TimeSpan.FromSeconds(30),
            };
            Collab.BindSession(Session);
        }

        public EditorSession Session { get; }

        public CollabHost Collab { get; }

        public RoomService Room => Collab.Room;

        public string Folder { get; } = CollabHarness.TempFolder();

        public async Task CloseAsync()
        {
            await Room.DisposeAsync();
            Collab.Dispose();
        }
    }

    private static string WriteFile(string folder, string name, int length)
    {
        byte[] data = new byte[length];
        new Random(length).NextBytes(data);
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>Ana abre la sala de su proyecto y Luis entra como lo hace la ventana: recibe la copia, la abre y empieza a editar.</summary>
    private static async Task JoinAsync(Seat ana, Seat luis)
    {
        await ana.Room.HostAsync("Ana", ana.Folder);
        Assert.True(ana.Collab.StartEditing(null));
        CollabInvitation invite = await ana.Room.CreateInviteAsync(TimeSpan.FromMinutes(10));
        Task joining = luis.Room.JoinAsync(invite.Link, "Luis", luis.Folder);
        await CollabHarness.Until(() => ana.Room.State.Requests.Count == 1, "la solicitud de Luis");
        await ana.Room.ApproveAsync(ana.Room.State.Requests[0].Key, Rol.Editar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));

        ReceivedProject received = await ProjectShareGuest.ReceiveAsync(luis.Room, luis.Folder).WaitAsync(TimeSpan.FromSeconds(30));
        string file = Path.Combine(luis.Folder, "copia" + ProjectSerializer.FileExtension);
        ProjectSerializer.Save(ProjectPaths.ForSaving(received.Project, luis.Folder), file);
        Assert.True(await luis.Session.OpenProjectAsync(file));
        Assert.True(luis.Collab.StartEditing(received));
    }

    [Fact]
    public void Con_la_sala_terminada_no_empieza_la_edicion_compartida() => UiThread.Run(async () =>
    {
        // El invitado estaba en «Busca tus archivos» cuando la sala terminó: al pulsar «Entrar al proyecto» ya no hay sala.
        // Antes se creaba el motor igual, salía «Estás en la sala» y cada cambio se deshacía con «No hay ninguna sala abierta».
        Seat seat = new(red: Path.Combine(CollabHarness.TempFolder(), "no-hace-falta.exe"));
        Assert.False(seat.Room.State.InRoom);

        bool started = seat.Collab.StartEditing(new ReceivedProject(seat.Session.Project.Clone(), new ElementVersions(), "Proyecto de la sala", 0, []));

        Assert.False(started);
        Assert.Null(seat.Collab.Engine);
        Assert.Null(seat.Session.CollabHistory);
        Assert.Null(seat.Session.BeforeProjectReplaced);
        await seat.CloseAsync();
    });

    [SalaFact]
    public void Un_pedido_de_original_no_vuelve_a_leer_los_medios_que_ya_se_leyeron_para_el_manifiesto() => UiThread.Run(async () =>
    {
        string media = CollabHarness.TempFolder();
        string clip = WriteFile(media, "clip-a.mp4", 150_000);
        int reads = 0;
        Seat ana = new(new FakeProber().Video(clip), (path, cancellationToken) =>
        {
            Interlocked.Increment(ref reads);
            return MediaMatch.Sha256Async(path, cancellationToken);
        });
        Seat luis = new();
        try
        {
            string id = Assert.Single((await ana.Session.ImportMediaAsync([clip])).MediaIds);
            ana.Collab.ApproveOriginal = (_, _) => Task.FromResult(OriginalDecision.SendAll);
            await JoinAsync(ana, luis);
            Assert.Equal(1, Volatile.Read(ref reads));

            // Con un lector por servicio, este pedido leía otra vez todos los medios antes de contestar (40 GB: minutos sin
            // dar señales, y el invitado caducaba a los 60 s).
            string got = await luis.Collab.Originals!.RequestOriginalAsync(id).WaitAsync(TimeSpan.FromSeconds(60));

            Assert.Equal(File.ReadAllBytes(clip), File.ReadAllBytes(got));
            Assert.Equal(1, Volatile.Read(ref reads));
        }
        finally
        {
            await luis.CloseAsync();
            await ana.CloseAsync();
        }
    });

    [SalaFact]
    public void Un_medio_que_quien_hospeda_importa_con_la_sala_abierta_tambien_se_puede_pedir() => UiThread.Run(async () =>
    {
        string media = CollabHarness.TempFolder();
        string first = WriteFile(media, "clip-a.mp4", 150_000);
        string later = WriteFile(media, "clip-b.mp4", 160_000);
        Seat ana = new(new FakeProber().Video(first).Video(later));
        Seat luis = new();
        try
        {
            await ana.Session.ImportMediaAsync([first]);
            ana.Collab.ApproveOriginal = (_, _) => Task.FromResult(OriginalDecision.SendAll);
            await JoinAsync(ana, luis);

            string id = Assert.Single((await ana.Session.ImportMediaAsync([later])).MediaIds);
            await CollabHarness.Until(() => luis.Session.Project.FindMedia(id) is not null, "el medio nuevo en el proyecto de Luis");

            // Antes el manifiesto era el de la entrada y no se volvía a mandar: el menú no ofrecía pedirlo.
            await CollabHarness.Until(() => luis.Collab.Proxies!.CanRequest(id) && luis.Collab.Originals!.CanRequest(id),
                "el medio nuevo en lo que Luis puede pedir");
            string got = await luis.Collab.Originals!.RequestOriginalAsync(id).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Equal(File.ReadAllBytes(later), File.ReadAllBytes(got));
        }
        finally
        {
            await luis.CloseAsync();
            await ana.CloseAsync();
        }
    });

    [SalaFact]
    public void Un_medio_por_el_que_quien_hospeda_no_supo_contestar_se_vuelve_a_preguntar() => UiThread.Run(async () =>
    {
        string media = CollabHarness.TempFolder();
        string later = WriteFile(media, "clip-b.mp4", 160_000);
        string third = WriteFile(media, "clip-c.mp4", 170_000);
        int unanswered = 0;
        bool readable = false;
        // El equipo de Ana aún no puede leer clip-b (a medio copiar, o el antivirus lo tiene tomado): contesta sin él.
        Seat ana = new(new FakeProber().Video(later).Video(third), (path, cancellationToken) =>
        {
            if (path.EndsWith("clip-b.mp4", StringComparison.Ordinal) && !Volatile.Read(ref readable))
            {
                Interlocked.Increment(ref unanswered);
                return Task.FromResult<string?>(null);
            }

            return MediaMatch.Sha256Async(path, cancellationToken);
        });
        Seat luis = new(mediaRetry: TimeSpan.FromMilliseconds(200));
        try
        {
            await JoinAsync(ana, luis);
            string id = Assert.Single((await ana.Session.ImportMediaAsync([later])).MediaIds);
            await CollabHarness.Until(() => Volatile.Read(ref unanswered) >= 1, "la pregunta de Luis sin respuesta");
            Assert.False(luis.Collab.Proxies!.CanRequest(id));

            // Antes el medio quedaba marcado como mirado al preguntar y no se podía pedir hasta que hubiera un corte de red.
            Volatile.Write(ref readable, true);
            await Task.Delay(400);
            await ana.Session.ImportMediaAsync([third]);
            await CollabHarness.Until(() => luis.Collab.Proxies!.CanRequest(id) && luis.Collab.Originals!.CanRequest(id),
                "el medio que no se pudo contestar a la primera en lo que Luis puede pedir");
        }
        finally
        {
            await luis.CloseAsync();
            await ana.CloseAsync();
        }
    });

    [Fact]
    public void Los_medios_para_atender_pedidos_se_copian_en_el_hilo_de_la_interfaz() => UiThread.Run(async () =>
    {
        Seat seat = new(red: Path.Combine(CollabHarness.TempFolder(), "no-hace-falta.exe"));
        seat.Session.Project.Media.Add(new MediaRef { Id = "m1", Path = "a.mp4" });

        // Los originales y las copias ligeras se buscan en hilos de trabajo: antes recorrían la lista viva desde allí.
        Task<IReadOnlyList<MediaRef>> asked = Task.Run(() => seat.Collab.MediaSnapshotAsync(seat.Session));
        // Este hilo (el de la interfaz) sigue ocupado: nadie lee la lista todavía, y lo que cambie aquí entra en la copia.
        Assert.False(asked.Wait(TimeSpan.FromMilliseconds(200)));
        seat.Session.Project.Media.Add(new MediaRef { Id = "m2", Path = "b.mp4" });

        IReadOnlyList<MediaRef> snapshot = await asked;
        Assert.Equal(["m1", "m2"], snapshot.Select(m => m.Id));
        seat.Session.Project.Media.Clear();
        Assert.Equal(2, snapshot.Count);
        await seat.CloseAsync();
    });

    [SalaFact]
    public void Tras_pasar_el_anfitrion_cada_equipo_tiene_los_servicios_de_su_papel_nuevo() => UiThread.Run(async () =>
    {
        Seat ana = new();
        Seat luis = new();
        try
        {
            await JoinAsync(ana, luis);
            Assert.Null(ana.Collab.Proxies);
            Assert.NotNull(luis.Collab.Originals);
            string luisKey = luis.Room.State.MyKey;

            await ana.Room.HandOverAsync(luisKey);
            await CollabHarness.Until(() => luis.Room.State is { IsHost: true, Phase: RoomPhase.Hosting }
                && ana.Room.State is { IsHost: false, Phase: RoomPhase.Connected } && ana.Room.HostKey == luisKey, "el traspaso hecho", seconds: 40);

            // Quien deja de hospedar puede pedir; quien pasa a hospedar deja de pedir…
            await CollabHarness.Until(() => ana.Collab.Proxies is not null && ana.Collab.Originals is not null
                && luis.Collab.Proxies is null && luis.Collab.Originals is null, "los servicios de cada papel tras el traspaso");

            // …y contesta: antes nadie atendía estos pedidos y el invitado veía «no contestó a tiempo» a los 60 s.
            string missing = new('f', 64);
            CollabException original = await Assert.ThrowsAsync<CollabException>(() =>
                OriginalShareGuest.RequestAsync(ana.Room, new MediaManifestEntry("m", "clip", 10, missing), Path.Combine(ana.Folder, RoomOriginals.FolderName),
                    options: new OriginalGuestOptions { AnswerTimeout = TimeSpan.FromSeconds(15) }));
            Assert.Contains("no tiene ese archivo", original.Message, StringComparison.Ordinal);

            JsonElement proxy = await DirectShare.AwaitReplyAsync(ana.Room, ana.Room.HostKey,
                ShareMessages.Make(ProxyMessages.Ask, w => w.WriteString("sha256", missing)),
                m => DirectShare.IsAbout(m, missing) && ShareMessages.Type(m) is ProxyMessages.Ready or ProxyMessages.Failed ? true : null,
                TimeSpan.FromSeconds(15), "El anfitrión nuevo no contestó el pedido de copia ligera.", CancellationToken.None);
            Assert.Equal(ProxyMessages.Failed, ShareMessages.Type(proxy));
        }
        finally
        {
            await luis.CloseAsync();
            await ana.CloseAsync();
        }
    });
}
