using System.Security.Cryptography;
using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Tests.Session;

/// <summary>
/// Guardar en un disco que no colabora: el mismo proyecto abierto en dos ventanas, un archivo de solo lectura y nombres que
/// Windows no admite. Nunca se pierde en silencio lo que guardó la otra ventana ni sale una excepción del comando.
/// </summary>
public class SaveOnDiskTests
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(15);

    private static string HashFile(string path) =>
        File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "(ausente)";

    private static (EditorSession Session, List<EditorNotification> Notices) NewSession(FakeDialogs? dialogs = null)
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), dialogs ?? new FakeDialogs(), new SequentialIdGenerator());
        var notices = new List<EditorNotification>();
        session.Notified += (_, n) => notices.Add(n);
        return (session, notices);
    }

    private static async Task<EditorSession> Open(string path)
    {
        (EditorSession session, _) = NewSession(new FakeDialogs { OpenPath = path });
        Assert.True(await session.OpenProjectAsync());
        return session;
    }

    /// <summary>
    /// La carpeta elegida en «Guardar como» se recordaba (para el siguiente diálogo) aunque no se pudiera escribir ahí;
    /// ahora solo se recuerda la de un guardado que salió.
    /// </summary>
    [Fact]
    public void GuardarComo_SoloRecuerdaLaCarpetaSiSeGuardo() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string blocker = dir.File("no-es-carpeta");
        File.WriteAllText(blocker, "");
        var dialogs = new FakeDialogs { SavePath = Path.Combine(blocker, "corto.rodaje") };
        (EditorSession session, _) = NewSession(dialogs);

        Assert.False(await session.SaveAsAsync());
        Assert.Empty(dialogs.SavedAs);

        string good = dir.File("corto.rodaje");
        dialogs.SavePath = good;
        Assert.True(await session.SaveAsAsync());
        Assert.Equal(good, Assert.Single(dialogs.SavedAs));

        // Una ruta que no salió del diálogo (Ctrl+S sobre el mismo archivo) no pasa por él.
        Assert.True(await session.SaveAsAsync(good));
        Assert.Single(dialogs.SavedAs);
    });

    [Fact]
    public void DosVentanasConElMismoProyecto_LaSegundaNoPisaLoDeLaPrimeraSinPreguntar() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("compartido.rodaje");
        (EditorSession first, _) = NewSession(new FakeDialogs { SavePath = path });
        Assert.True(await first.SaveAsync());

        EditorSession a = await Open(path);
        (EditorSession b, List<EditorNotification> notices) = NewSession(new FakeDialogs { OpenPath = path });
        Assert.True(await b.OpenProjectAsync());

        a.Execute(new RenameProjectCommand("De la ventana A"));
        Assert.True(await a.SaveAsync());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));

        b.Execute(new RenameProjectCommand("De la ventana B"));
        Assert.False(await b.SaveAsync());
        Assert.Equal("De la ventana A", ProjectSerializer.Load(path).Name);
        EditorNotification notice = notices[^1];
        Assert.Equal(NotificationSeverity.Warning, notice.Severity);
        Assert.True(b.IsDirty);

        // «Guardar encima» es decisión del usuario: entonces sí escribe.
        Assert.NotNull(notice.Action);
        notice.Action!.Run();
        await WaitUntil(() => !b.IsDirty);
        Assert.Equal("De la ventana B", ProjectSerializer.Load(path).Name);

        // Y su propio guardado siguiente ya no se ve como un cambio ajeno.
        b.Execute(new RenameProjectCommand("Otra vez B"));
        Assert.True(await b.SaveAsync());
    });

    /// <summary>
    /// RED de conflicto real entre dos <see cref="EditorSession"/> sobre disco, sin dormir el hilo de interfaz: la
    /// sonda por instancia detiene a B en el trabajador justo después de que su comprobación de marca acepte O y antes
    /// de entrar en ProjectSerializer.Save. A guarda mientras tanto. Al reanudar B, en el código actual no vuelve a
    /// comparar bajo exclusión y publica B encima de A; la prueba recoge resultado, estado y hashes antes de fallar.
    /// </summary>
    [Fact]
    public void DosVentanas_ConflictoEntreComprobacionYGuardado_BNoPisaA() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("compartido.rodaje");
        (EditorSession first, _) = NewSession(new FakeDialogs { SavePath = path });
        Assert.True(await first.SaveAsync());
        DateTime oldMark = DateTime.UtcNow.AddMinutes(-10);
        File.SetLastWriteTimeUtc(path, oldMark);
        string originalHash = HashFile(path);
        string backupPath = path + ProjectSerializer.BackupSuffix;

        EditorSession a = await Open(path);
        (EditorSession b, List<EditorNotification> notices) = NewSession(new FakeDialogs { OpenPath = path });
        Assert.True(await b.OpenProjectAsync());
        Assert.False(await a.ChangedOnDiskAsync());
        Assert.False(await b.ChangedOnDiskAsync());

        a.Execute(new RenameProjectCommand("De la ventana A"));
        b.Execute(new RenameProjectCommand("De la ventana B"));

        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.BeforeSaveProbe = () =>
        {
            reached.TrySetResult();
            if (!release.Task.Wait(ProbeTimeout))
            {
                throw new TimeoutException("La sonda de guardado de B no se liberó dentro del plazo.");
            }
        };

        Task<bool>? savingB = null;
        try
        {
            savingB = b.SaveAsync();
            await reached.Task.WaitAsync(ProbeTimeout);

            Assert.True(await a.SaveAsync());
            string aHash = HashFile(path);
            Assert.NotEqual(oldMark, File.GetLastWriteTimeUtc(path));
            Assert.NotEqual(originalHash, aHash);
            Assert.Equal("De la ventana A", ProjectSerializer.Load(path).Name);
            Assert.Equal(originalHash, HashFile(backupPath));

            release.TrySetResult();
            bool savedB = await savingB.WaitAsync(ProbeTimeout);
            bool dirtyB = b.IsDirty;
            string destinationHash = HashFile(path);
            string backupHash = HashFile(backupPath);
            string noticeText = notices.Count > 0 ? $"{notices[^1].Severity}: {notices[^1].Title}" : "(sin aviso)";
            string diagnostic =
                $"B={savedB}, B.IsDirty={dirtyB}, O={originalHash}, A={aHash}, destino={destinationHash}, " +
                $"bak={backupHash}, aviso={noticeText}";
            Assert.False(savedB, "B no debe publicar encima de A.\n" + diagnostic);
            Assert.True(dirtyB, "B debe seguir modificado tras el conflicto.\n" + diagnostic);
            Assert.Equal(aHash, destinationHash);
            Assert.Equal(originalHash, backupHash);
            Assert.Equal("De la ventana A", ProjectSerializer.Load(path).Name);
            Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));

            Assert.Equal(1, notices.Count(n => n.Title == "El proyecto cambió fuera de esta ventana"));
            EditorNotification conflict = notices.Single(n => n.Title == "El proyecto cambió fuera de esta ventana");
            Assert.Equal(NotificationSeverity.Warning, conflict.Severity);
            Assert.NotNull(conflict.Action);
            Assert.NotNull(conflict.SecondaryAction);
            Assert.Equal("Guardar encima", conflict.Action!.Text);

            string bPath = dir.File("De la ventana B.rodaje");
            Assert.True(await b.SaveAsAsync(bPath));
            Assert.Equal(aHash, HashFile(path));
            Assert.Equal(originalHash, HashFile(backupPath));
            Assert.Equal("De la ventana B", ProjectSerializer.Load(bPath).Name);
            Assert.Equal(bPath, b.FilePath);
            Assert.False(b.IsDirty);
        }
        finally
        {
            release.TrySetResult();
            if (savingB is not null)
            {
                try
                {
                    await savingB.WaitAsync(ProbeTimeout);
                }
#pragma warning disable CA1031 // La limpieza no debe tapar el fallo original de la prueba.
                catch (Exception)
#pragma warning restore CA1031
                {
                }
            }

            b.BeforeSaveProbe = null;
        }
    }, TimeSpan.FromSeconds(60));

    /// <summary>
    /// Si el destino esperado desaparece después del prechequeo (la sonda lo mueve antes de la exclusión), el conflicto se
    /// detecta bajo lock sin recrear el destino, crear temporales ni tocar el respaldo; Guardar como explícito sigue igual.
    /// </summary>
    [Fact]
    public void SiElArchivoEsperadoDesapareceTrasElPrechequeo_NoSeRecreaNiSeTocaElRespaldo() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("desaparece.rodaje");
        string moved = dir.File("desaparece-movido.rodaje");
        string backup = path + ProjectSerializer.BackupSuffix;
        (EditorSession first, _) = NewSession(new FakeDialogs { SavePath = path });
        Assert.True(await first.SaveAsync());
        byte[] original = File.ReadAllBytes(path);
        File.WriteAllBytes(backup, [1, 2, 3, 4]);
        byte[] previousBackup = File.ReadAllBytes(backup);

        (EditorSession session, List<EditorNotification> notices) = NewSession(new FakeDialogs { OpenPath = path });
        Assert.True(await session.OpenProjectAsync(path));
        Assert.False(await session.ChangedOnDiskAsync());
        session.Execute(new RenameProjectCommand("Cambio que no debe recrear"));

        session.BeforeSaveProbe = () => File.Move(path, moved);
        Assert.False(await session.SaveAsync());

        Assert.True(session.IsDirty);
        Assert.Equal(path, session.FilePath);
        Assert.False(File.Exists(path));
        Assert.Equal(original, File.ReadAllBytes(moved));
        Assert.Equal(previousBackup, File.ReadAllBytes(backup));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
        Assert.False(File.Exists(moved + ProjectSerializer.TempSuffix));

        Assert.Equal(1, notices.Count(n => n.Title == "El proyecto cambió fuera de esta ventana"));
        EditorNotification conflict = notices.Single(n => n.Title == "El proyecto cambió fuera de esta ventana");
        Assert.Equal(NotificationSeverity.Warning, conflict.Severity);
        Assert.DoesNotContain("guardó", conflict.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(conflict.Action);
        Assert.Equal("Guardar encima", conflict.Action!.Text);
        Assert.NotNull(conflict.SecondaryAction);

        // Guardar como explícito (expected=null por rename) sigue creando el archivo nuevo sin tocar el ausente.
        session.BeforeSaveProbe = null;
        string copyPath = dir.File("guardado-como.rodaje");
        Assert.True(await session.SaveAsAsync(copyPath));
        Assert.Equal(copyPath, session.FilePath);
        Assert.True(File.Exists(copyPath));
        Assert.False(File.Exists(path));
        Assert.Equal(original, File.ReadAllBytes(moved));
        Assert.Equal(previousBackup, File.ReadAllBytes(backup));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
    }, TimeSpan.FromSeconds(30));

    [Fact]
    public void ArchivoDeSoloLectura_AvisaYSigueConCambios() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string path = dir.File("bloqueado.rodaje");
        (EditorSession session, List<EditorNotification> notices) = NewSession(new FakeDialogs { SavePath = path });
        Assert.True(await session.SaveAsync());
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            session.Execute(new RenameProjectCommand("Cambiado"));
            Assert.False(await session.SaveAsync());
            Assert.Contains(notices, n => n.Title == "No se pudo guardar");
            Assert.True(session.IsDirty);
            Assert.Equal(path, session.FilePath);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    });

    [Theory]
    [InlineData("con\0nulo")]
    [InlineData("tubo|raro")]
    [InlineData("dos:puntos")]
    [InlineData("pregunta?")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    public void NombresQueWindowsNoAdmite_AvisanSinLanzar(string name) => UiThread.Run(async () =>
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDirectory();
        (EditorSession session, List<EditorNotification> notices) = NewSession();
        session.Execute(new RenameProjectCommand("x"));
        Assert.False(await session.SaveAsAsync(Path.Combine(dir.Path, name)));
        Assert.Contains(notices, n => n.Title == "No se pudo guardar");
        Assert.Null(session.FilePath);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir.Path));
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
