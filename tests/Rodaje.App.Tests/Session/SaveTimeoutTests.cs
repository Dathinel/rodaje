using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Tests.Session;

/// <summary>
/// El timeout de adquisición de la exclusión (<see cref="SaveAcquisitionTimeoutException"/>) se avisa sin dar el
/// guardado por bueno: el proyecto sigue sucio, la ruta y el archivo anterior no cambian. Un timeout de otro origen no
/// se presenta como archivo ocupado.
/// </summary>
public class SaveTimeoutTests
{
    private static (EditorSession Session, List<EditorNotification> Notices) NewSession(FakeDialogs? dialogs = null)
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), dialogs ?? new FakeDialogs(), new SequentialIdGenerator());
        var notices = new List<EditorNotification>();
        session.Notified += (_, n) => notices.Add(n);
        return (session, notices);
    }

    private static void ThrowAcquisitionTimeout() =>
        throw new SaveAcquisitionTimeoutException(
            "No se pudo obtener la exclusión para guardar «x.rodaje» dentro del presupuesto de adquisición de 10 s; no se modificó el archivo.");

    private static void AssertTimeoutNotice(List<EditorNotification> notices)
    {
        EditorNotification notice = notices.Single(n => n.Title == "No se pudo guardar");
        Assert.Equal(NotificationSeverity.Error, notice.Severity);
        Assert.Contains("ocupado", notice.Message, StringComparison.Ordinal);
        Assert.Contains("No se escribió nada", notice.Message, StringComparison.Ordinal);
        Assert.False(notice.Message.Contains("exclusión", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(notices, n => n.Title == "Algo falló");
    }

    [Fact]
    public void Guardar_normal_con_timeout_avisa_conserva_sucio_y_no_toca_el_archivo() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("compartido.rodaje");
        (EditorSession session, List<EditorNotification> notices) = NewSession(new FakeDialogs { SavePath = path });
        Assert.True(await session.SaveAsync());
        string original = File.ReadAllText(path);
        Assert.NotNull(session.LastSavedAt);
        DateTimeOffset savedAt = session.LastSavedAt!.Value;
        int savedEvents = 0;
        session.ProjectSaved += (_, _) => savedEvents++;

        session.Execute(new RenameProjectCommand("Cambios sin guardar"));
        session.BeforeSaveProbe = ThrowAcquisitionTimeout;
        Assert.False(await session.SaveAsync());

        Assert.True(session.IsDirty);
        Assert.Equal("Sin guardar", session.SaveStateText);
        Assert.Equal(path, session.FilePath);
        Assert.Equal(savedAt, session.LastSavedAt);
        Assert.Equal(0, savedEvents);
        Assert.Equal(original, File.ReadAllText(path));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
        Assert.False(session.IsBusy);
        AssertTimeoutNotice(notices);

        // La cola y el estado quedan utilizables: al desaparecer la contención, el guardado sale.
        session.BeforeSaveProbe = null;
        Assert.True(await session.SaveAsync());
        Assert.False(session.IsDirty);
        Assert.Equal("Cambios sin guardar", ProjectSerializer.Load(path).Name);
        Assert.Equal(1, savedEvents);
    });

    [Fact]
    public void Guardar_como_con_timeout_conserva_la_ruta_anterior_y_no_recuerda_la_carpeta() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string target = dir.File("nuevo.rodaje");
        var dialogs = new FakeDialogs { SavePath = target };
        (EditorSession session, List<EditorNotification> notices) = NewSession(dialogs);
        session.Execute(new RenameProjectCommand("Nuevo sin guardar"));
        session.BeforeSaveProbe = ThrowAcquisitionTimeout;

        Assert.False(await session.SaveAsAsync());

        Assert.Null(session.FilePath);
        Assert.True(session.IsDirty);
        Assert.Empty(dialogs.SavedAs);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ProjectSerializer.TempSuffix));
        AssertTimeoutNotice(notices);

        session.BeforeSaveProbe = null;
        Assert.True(await session.SaveAsAsync());
        Assert.Equal(target, session.FilePath);
        Assert.False(session.IsDirty);
        Assert.Equal([target], dialogs.SavedAs);
        Assert.True(File.Exists(target));
    });

    [Fact]
    public void Guardar_encima_desde_el_aviso_con_timeout_no_pisa_el_archivo_y_sigue_sucio() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("encima.rodaje");
        (EditorSession first, _) = NewSession(new FakeDialogs { SavePath = path });
        Assert.True(await first.SaveAsync());
        (EditorSession a, _) = NewSession(new FakeDialogs { OpenPath = path });
        Assert.True(await a.OpenProjectAsync());
        (EditorSession b, List<EditorNotification> notices) = NewSession(new FakeDialogs { OpenPath = path });
        Assert.True(await b.OpenProjectAsync());

        a.Execute(new RenameProjectCommand("De A"));
        Assert.True(await a.SaveAsync());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        string savedByA = File.ReadAllText(path);

        b.Execute(new RenameProjectCommand("De B"));
        Assert.False(await b.SaveAsync());
        EditorNotification conflict = notices.Single(n => n.Title == "El proyecto cambió fuera de esta ventana");
        Assert.NotNull(conflict.Action);

        // El botón «Guardar encima» del aviso real ejecuta UiTask.Run(SaveToAsync(path, overwrite: true)).
        b.BeforeSaveProbe = ThrowAcquisitionTimeout;
        conflict.Action!.Run();
        await WaitUntil(() => notices.Any(n => n.Title == "No se pudo guardar") && !b.IsBusy);

        Assert.True(b.IsDirty);
        Assert.Equal(path, b.FilePath);
        Assert.Equal(savedByA, File.ReadAllText(path));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
        AssertTimeoutNotice(notices);
    });

    [Fact]
    public void Confirmar_descarte_con_timeout_no_deja_cerrar_y_conserva_el_estado() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("cierre.rodaje");
        var dialogs = new FakeDialogs { SavePath = path, Choice = UnsavedChangesChoice.Save };
        (EditorSession session, List<EditorNotification> notices) = NewSession(dialogs);
        Assert.True(await session.SaveAsync());
        string original = File.ReadAllText(path);
        session.Execute(new RenameProjectCommand("Cambios al cerrar"));
        session.BeforeSaveProbe = ThrowAcquisitionTimeout;

        // MainWindow.ConfirmCloseAsync solo cierra si esto devuelve true.
        Assert.False(await session.ConfirmDiscardChangesAsync());
        Assert.Equal(1, dialogs.Asked);
        Assert.True(session.IsDirty);
        Assert.Equal(path, session.FilePath);
        Assert.Equal(original, File.ReadAllText(path));
        AssertTimeoutNotice(notices);

        // Cancelar la pregunta tampoco guarda ni toca el archivo.
        dialogs.Choice = UnsavedChangesChoice.Cancel;
        int noticesBefore = notices.Count;
        Assert.False(await session.ConfirmDiscardChangesAsync());
        Assert.Equal(2, dialogs.Asked);
        Assert.Equal(noticesBefore, notices.Count);
        Assert.True(session.IsDirty);
        Assert.Equal(original, File.ReadAllText(path));

        // Y si se reintenta cuando ya no hay contención, el cierre puede seguir.
        session.BeforeSaveProbe = null;
        dialogs.Choice = UnsavedChangesChoice.Save;
        Assert.True(await session.ConfirmDiscardChangesAsync());
        Assert.False(session.IsDirty);
        Assert.Equal("Cambios al cerrar", ProjectSerializer.Load(path).Name);
    });

    [Fact]
    public void Un_TimeoutException_ajeno_a_la_adquisicion_no_se_presenta_como_archivo_ocupado() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("ajeno.rodaje");
        (EditorSession session, List<EditorNotification> notices) = NewSession(new FakeDialogs { SavePath = path });
        session.Execute(new RenameProjectCommand("Cambios"));
        session.BeforeSaveProbe = () => throw new TimeoutException("otro timeout del trabajador");

        await Assert.ThrowsAsync<TimeoutException>(async () => { await session.SaveAsync(); });

        Assert.True(session.IsDirty);
        Assert.DoesNotContain(notices, n => n.Title == "No se pudo guardar");
        Assert.False(File.Exists(path));
    });

    private static async Task WaitUntil(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(done());
    }
}
