using Rodaje.App.Services;
using Rodaje.App.Services.Autosave;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Tests.Autosave;

/// <summary>
/// Recuperación desde <see cref="AutosaveService"/>: la oferta al arrancar, «Recuperar» con copias dañadas o con
/// <c>sesion.json</c> corrupto, un bloqueo que no se deja borrar y el doble clic en el botón.
/// </summary>
public class AutosaveRecoveryServiceTests
{
    [Theory]
    [InlineData("cerrar", true)]
    [InlineData("guardar el mismo", true)]
    [InlineData("abrir otro", false)]
    [InlineData("guardar otro", false)]
    public void Oferta_SoloLaDescartaCerrarlaOGuardarEseProyecto(string decision, bool discarded) => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.Service.Start();
        string previous = h.Temp.File("Anterior.rodaje");
        string directory = h.CrashedSession(previous, "Anterior");
        string snapshot = CopyPath(directory, 1);
        byte[] before = File.ReadAllBytes(snapshot);
        NotificationAction? offer = await h.Service.OfferRecoveryAsync();

        switch (decision)
        {
            case "cerrar":
                h.Service.DismissRecovery(offer);
                break;
            case "guardar el mismo":
                Assert.True(await h.Session.SaveAsAsync(previous));
                break;
            case "abrir otro":
                Assert.True(await h.Session.NewProjectAsync());
                break;
            case "guardar otro":
                // Guardar otro proyecto no decide sobre la copia de este: se sigue ofreciendo.
                Assert.True(await h.Session.SaveAsAsync(h.Temp.File("Otro.rodaje")));
                break;
        }

        await h.Drain();
        h.Service.Complete();
        Assert.Equal(discarded, h.FindRecoverable().Count == 0);
        Assert.Equal(before, File.ReadAllBytes(snapshot));
        Assert.Equal(!discarded, AutosaveHarness.ReadUnsaved(directory));
    });

    [Fact]
    public void Oferta_CerrarOtroAviso_NoDescartaLaRecuperacion() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.Service.Start();
        h.CrashedSession(h.Temp.File("Anterior.rodaje"), "Anterior");
        await h.Service.OfferRecoveryAsync();
        h.Service.DismissRecovery(new NotificationAction("Otro aviso", () => { }));
        h.Service.Complete();
        Assert.Single(h.FindRecoverable());
    });

    [Fact]
    public void Oferta_GuardarEseProyecto_InvalidaElBotonAnterior() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.Service.Start();
        string original = h.Temp.File("Anterior.rodaje");
        h.CrashedSession(original, "Anterior");
        NotificationAction offer = (await h.Service.OfferRecoveryAsync())!;
        Assert.True(await h.Session.SaveAsAsync(original));
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Session.ProjectOpened += (_, _) => opened.TrySetResult();

        offer.Run();
        await Task.WhenAny(opened.Task, Task.Delay(TimeSpan.FromSeconds(1)));

        Assert.False(opened.Task.IsCompleted);
        Assert.False(File.Exists(h.Temp.File("Anterior (recuperado).rodaje")));
        Assert.Equal(original, h.Session.FilePath);
    });

    [Fact]
    public void Oferta_ConElBotonRecuperar_EscribeUnaCopiaJuntoAlOriginalYLaAbre() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.Service.Start();
        string original = h.Temp.File("Mi corto.rodaje");
        h.CrashedSession(original, "Mi corto");

        await h.Service.OfferRecoveryAsync();

        EditorNotification offer = Assert.Single(h.Notifications);
        Assert.Equal(NotificationSeverity.Warning, offer.Severity);
        Assert.Contains("Mi corto", offer.Message, StringComparison.Ordinal);
        Assert.Equal("Recuperar", offer.Action!.Text);

        // El botón no devuelve su tarea: se espera el aviso con que termina, salga bien o mal. Antes se miraba la lista cada
        // 10 ms con un tope de 10 s, que en la CI de Windows se agotó dos veces (con el runner cargado, recuperar pasa por
        // cuatro saltos al pool y tres escrituras); colgarse lo corta el tope de UiThread, y un fallo dice cuál fue.
        Task<EditorNotification> outcome = h.NotificationAsync(n => n.Severity != NotificationSeverity.Warning);
        offer.Action.Run();
        EditorNotification done = await outcome;
        Assert.True(done.Severity == NotificationSeverity.Success, $"Recuperar terminó con «{done.Title}»: {done.Message}");

        string recovered = h.Temp.File("Mi corto (recuperado).rodaje");
        Assert.Equal(recovered, h.Session.FilePath);
        Assert.Equal("Mi corto", h.Session.ProjectName);
        Assert.False(File.Exists(original));
        Assert.Empty(h.FindRecoverable());
    });

    [Fact]
    public void Oferta_SinSesionesCaidas_NoAvisa() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.Service.Start();

        Assert.Null(await h.Service.OfferRecoveryAsync(new NotificationAction("Copiar informe", () => { })));

        Assert.Empty(h.Notifications);
    });

    [Fact]
    public void Oferta_ConElInformeDelCierre_VaEnElMismoAviso() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.Service.Start();
        h.CrashedSession(h.Temp.File("Corto.rodaje"), "Corto");
        var copy = new NotificationAction("Copiar informe", () => { });

        NotificationAction? recover = await h.Service.OfferRecoveryAsync(copy);

        EditorNotification offer = Assert.Single(h.Notifications);
        Assert.Same(recover, offer.Action);
        Assert.Equal("Recuperar", offer.Action!.Text);
        Assert.Same(copy, offer.SecondaryAction);
    });

    [Fact]
    public void Recuperar_ConLaUltimaCopiaDanada_UsaLaAnterior() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        string directory = h.CrashedSession(h.Temp.File("Corto.rodaje"), "Primera", "Segunda");
        File.WriteAllText(CopyPath(directory, 2), "{ dañada");
        RecoverableSession found = Assert.Single(h.FindRecoverable());

        Assert.True(await h.Service.RecoverAsync(found));

        Assert.Equal("Primera", h.Session.ProjectName);
        EditorNotification done = Assert.Single(h.Notifications);
        Assert.Equal(NotificationSeverity.Success, done.Severity);
        Assert.Contains("copia n.º 1", done.Message, StringComparison.Ordinal);
    });

    [Fact]
    public void Recuperar_ConTodasLasCopiasDanadas_AvisaYSeVuelveAOfrecer() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        string directory = h.CrashedSession(h.Temp.File("Corto.rodaje"), "Primera", "Segunda");
        File.WriteAllText(CopyPath(directory, 1), "no es json");
        File.WriteAllText(CopyPath(directory, 2), "{ dañada");
        RecoverableSession found = Assert.Single(h.FindRecoverable());

        Assert.False(await h.Service.RecoverAsync(found));

        EditorNotification error = Assert.Single(h.Notifications);
        Assert.Equal(NotificationSeverity.Error, error.Severity);
        Assert.Equal("No se pudo recuperar", error.Title);
        Assert.Equal(EditorSession.UntitledName, h.Session.ProjectName);
        Assert.Empty(Directory.GetFiles(h.Temp.Path, "*.rodaje"));

        // No se descartó: al soltarla, el próximo arranque la vuelve a ofrecer.
        found.Dispose();
        Assert.Single(h.FindRecoverable());
    });

    [Fact]
    public void Oferta_ConSesionJsonCorrupto_NoOfreceNiFalla() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        string directory = h.CrashedSession(h.Temp.File("Corto.rodaje"), "Corto");
        File.WriteAllText(Path.Combine(directory, AutosaveSession.InfoFileName), "{ \"unsavedChanges\": tr");

        await h.Service.OfferRecoveryAsync();

        Assert.Empty(h.Notifications);
        Assert.True(Directory.Exists(directory));
    });

    [Fact]
    public void Recuperar_ConSesionJsonCorruptoTrasLaOferta_RecuperaIgual() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        string directory = h.CrashedSession(h.Temp.File("Corto.rodaje"), "Corto");
        RecoverableSession found = Assert.Single(h.FindRecoverable());
        File.WriteAllText(Path.Combine(directory, AutosaveSession.InfoFileName), "\0\0\0");

        Assert.True(await h.Service.RecoverAsync(found));

        Assert.Equal(h.Temp.File("Corto (recuperado).rodaje"), h.Session.FilePath);
        Assert.Empty(h.FindRecoverable());
    });

    [Fact]
    public void Recuperar_SiNoSePuedeBorrarElBloqueo_NoSeVuelveAOfrecer() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        string directory = h.CrashedSession(h.Temp.File("Corto.rodaje"), "Corto");
        RecoverableSession found = Assert.Single(h.FindRecoverable());
        string lockPath = Path.Combine(directory, AutosaveSession.LockFileName);

        // Discard no logra borrar el bloqueo (un antivirus o un indexador lo tiene, por ejemplo).
        using (UndeletableLock.Block(lockPath))
        {
            Assert.True(await h.Service.RecoverAsync(found));
            Assert.True(Path.Exists(lockPath));
        }

        // Con el bloqueo otra vez en su sitio y libre, el próximo arranque no la ofrece: ya se recuperó.
        Assert.True(File.Exists(lockPath));
        Assert.Empty(h.FindRecoverable());
        Assert.False(AutosaveHarness.ReadUnsaved(directory));
    });

    [Fact]
    public void Recuperar_DobleClic_RecuperaUnaSolaVez() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.CrashedSession(h.Temp.File("Corto.rodaje"), "Corto");
        RecoverableSession found = Assert.Single(h.FindRecoverable());

        Task<bool> first = h.Service.RecoverAsync(found);
        Task<bool> second = h.Service.RecoverAsync(found);
        bool[] results = await Task.WhenAll(first, second);

        Assert.Equal([true, false], results);
        Assert.Equal(h.Temp.File("Corto (recuperado).rodaje"), h.Session.FilePath);
        Assert.False(File.Exists(h.Temp.File("Corto (recuperado 2).rodaje")));
        Assert.Single(h.Notifications, n => n.Severity == NotificationSeverity.Success);

        // Un clic más tarde, con el aviso ya resuelto, tampoco hace nada.
        Assert.False(await h.Service.RecoverAsync(found));
        Assert.Single(h.Notifications, n => n.Severity == NotificationSeverity.Success);
    });

    [Fact]
    public void Recuperar_DobleClicEnElBotonDelAviso_RecuperaUnaSolaVez() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.CrashedSession(h.Temp.File("Corto.rodaje"), "Corto");
        await h.Service.OfferRecoveryAsync();
        NotificationAction recover = Assert.Single(h.Notifications).Action!;

        Task<EditorNotification> success = h.NotificationAsync(n => n.Severity == NotificationSeverity.Success);
        recover.Run();
        recover.Run();

        // El aviso de éxito es lo último de la primera recuperación, y el segundo clic se descarta antes de volver de
        // Run, así que al llegar el aviso ya no queda nada en curso.
        await success;

        Assert.Single(h.Notifications, n => n.Severity == NotificationSeverity.Success);
        Assert.Single(Directory.GetFiles(h.Temp.Path, "*(recuperado*).rodaje"));
    });

    [Fact]
    public void Recuperar_ProyectoNuncaGuardado_PreguntaDondeYSePuedeReintentar() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        h.CrashedSession(null, "Sin guardar");
        RecoverableSession found = Assert.Single(h.FindRecoverable());

        // La persona cancela el diálogo: no se recupera ni se descarta.
        h.Dialogs.SavePath = null;
        Assert.False(await h.Service.RecoverAsync(found));
        Assert.Equal(1, h.Dialogs.SavePicks);
        Assert.Empty(h.Notifications);

        h.Dialogs.SavePath = h.Temp.File("Elegido");
        Assert.True(await h.Service.RecoverAsync(found));

        Assert.Equal(2, h.Dialogs.SavePicks);
        Assert.Equal(h.Temp.File("Elegido.rodaje"), h.Session.FilePath);
        Assert.Empty(h.FindRecoverable());
    });

    [Fact]
    public void RecoveredPathNextTo_NoPisaLoQueExiste() => UiThread.Run(() =>
    {
        using var temp = new TempDirectory();
        string original = temp.File("Corto.rodaje");

        Assert.Equal(temp.File("Corto (recuperado).rodaje"), AutosaveService.RecoveredPathNextTo(original, "Corto"));
        File.WriteAllText(temp.File("Corto (recuperado).rodaje"), "");
        Assert.Equal(temp.File("Corto (recuperado 2).rodaje"), AutosaveService.RecoveredPathNextTo(original, "Corto"));
        Assert.Null(AutosaveService.RecoveredPathNextTo(null, "Corto"));
        Assert.Null(AutosaveService.RecoveredPathNextTo(temp.File(Path.Combine("no existe", "Corto.rodaje")), "Corto"));
    });

    [Fact]
    public void Recuperar_NombreOriginalLargo_PermiteElegirOtroDestino() => UiThread.Run(async () =>
    {
        using var h = new AutosaveHarness();
        string original = h.Temp.File(new string('a', 240) + ".rodaje");
        h.CrashedSession(original, "Corto");
        RecoverableSession found = Assert.Single(h.FindRecoverable());
        h.Dialogs.SavePath = h.Temp.File("Elegido.rodaje");

        Assert.True(await h.Service.RecoverAsync(found));

        Assert.Equal(1, h.Dialogs.SavePicks);
        Assert.Equal(h.Dialogs.SavePath, h.Session.FilePath);
    });

    private static string CopyPath(string sessionDirectory, int number) =>
        AutosaveRecovery.ListSnapshots(sessionDirectory).Single(s => s.Number == number).Path;

    /// <summary>
    /// Hace que <see cref="File.Delete"/> no pueda borrar el bloqueo mientras dura, sin abrirlo (la sesión recuperable
    /// lo tiene abierto sin compartir). En Windows lo marca de solo lectura; en Linux, donde la prueba corre como
    /// administrador y los permisos no frenan, pone una carpeta con algo dentro en su lugar. Al terminar, el bloqueo
    /// vuelve a ser un archivo normal que se puede abrir y borrar.
    /// </summary>
    private sealed class UndeletableLock : IDisposable
    {
        private readonly string _path;

        private UndeletableLock(string path) => _path = path;

        public static UndeletableLock Block(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(path, FileAttributes.ReadOnly);
            }
            else
            {
                File.Delete(path);
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, "ocupado"), "");
            }

            return new UndeletableLock(path);
        }

        public void Dispose()
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(_path, FileAttributes.Normal);
            }
            else
            {
                Directory.Delete(_path, recursive: true);
                File.WriteAllText(_path, "0");
            }
        }
    }
}
