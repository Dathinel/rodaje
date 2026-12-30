using System.Text;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

/// <summary>
/// Controles de Core para el GREEN de conflicto. Todos usan el ProjectSerializer real y archivos reales; el
/// SaveFileSystem inyectable (el mismo mecanismo de SamePathWritersTests) solo añade una barrera en Replace o
/// registra la marca recién publicada, sin sustituir la escritura ni la comprobación bajo lock.
/// </summary>
[Collection(nameof(TimingSensitiveTestGroup))]
public sealed class SaveIfUnchangedUnderLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "Rodaje pruebas", $"SaveIfUnchanged bajo lock ñ {Guid.NewGuid():N}");

    public SaveIfUnchangedUnderLockTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// A queda detenida en Replace con SaveGate y mutex ya tomados; B entra mientras tanto con la marca antigua.
    /// La única forma de que B no pise a A es que revalide la marca después de obtener la misma exclusión.
    /// </summary>
    [Fact]
    public async Task ConflictoBajoExclusion_NoPublicaNiDejaTemporales()
    {
        string path = Path.Combine(_dir, "barrera.rodaje");
        Project o = Named("Original O");
        Project a = Named("Proyecto A");
        Project b = Named("Proyecto B");
        ProjectSerializer.Save(o, path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        DateTimeOffset expected = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        byte[] bytesO = File.ReadAllBytes(path);

        using var barrierA = new BarrierFileSystem();
        Task<ProjectSerializer.SaveResult> taskA = Task.Run(() => ProjectSerializer.SaveIfUnchanged(
            a, path, barrierA, TimeSpan.FromSeconds(10), expected, CancellationToken.None));
        Task<ProjectSerializer.SaveResult>? taskB = null;
        try
        {
            Assert.True(barrierA.Entered.Wait(TimeSpan.FromSeconds(5)), "A no llegó a la barrera de Replace.");

            var filesB = new NoDelay();
            taskB = Task.Run(() => ProjectSerializer.SaveIfUnchanged(
                b, path, filesB, TimeSpan.FromSeconds(10), expected, CancellationToken.None));
            await Task.Delay(150);
            Assert.False(taskB.IsCompleted, "B debió quedar esperando la exclusión de A.");

            barrierA.Release.Set();
            ProjectSerializer.SaveResult resultA = await Completes(taskA);
            Assert.True(resultA.Saved);
            Assert.NotNull(resultA.LastWrite);
            Assert.True(resultA.LastWrite is { } published && published != expected);
            Assert.Equal(Expected(a), File.ReadAllBytes(path));
            Assert.Equal(bytesO, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));

            ProjectSerializer.SaveResult resultB = await Completes(taskB);
            Assert.False(resultB.Saved, "B debió detectar el conflicto bajo la exclusión, no publicar encima de A.");
            Assert.Equal(resultA.LastWrite, resultB.LastWrite);
            Assert.Equal(0, filesB.ReplaceCalls);
            Assert.Equal(Expected(a), File.ReadAllBytes(path));
            Assert.Equal(bytesO, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));
            Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
        }
        finally
        {
            barrierA.Release.Set();
            await Completes(taskA);
            if (taskB is not null)
            {
                await Completes(taskB);
            }
        }
    }

    /// <summary>
    /// La marca devuelta por A es la misma que se lee en Replace justo después de publicar, y sirve como marca
    /// esperada del guardado siguiente; con una marca vieja el mismo camino real devuelve conflicto sin escribir.
    /// </summary>
    [Fact]
    public void MarcaPublicada_SeLeeBajoExclusionYEsLaEsperadaDelSiguienteGuardado()
    {
        string path = Path.Combine(_dir, "marca.rodaje");
        Project o = Named("Original O");
        Project a = Named("Proyecto A");
        Project b = Named("Proyecto B");
        ProjectSerializer.Save(o, path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        DateTimeOffset expectedOld = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        byte[] bytesO = File.ReadAllBytes(path);

        var capture = new MarkCapturingFileSystem();
        ProjectSerializer.SaveResult first = ProjectSerializer.SaveIfUnchanged(
            a, path, capture, TimeSpan.FromSeconds(10), expectedOld, CancellationToken.None);
        Assert.True(first.Saved);
        Assert.NotNull(capture.MarkAtPublish);
        Assert.Equal(capture.MarkAtPublish, first.LastWrite);
        Assert.True(first.LastWrite is { } published && published != expectedOld);
        Assert.Equal(Expected(a), File.ReadAllBytes(path));
        Assert.Equal(bytesO, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));

        ProjectSerializer.SaveResult second = ProjectSerializer.SaveIfUnchanged(
            b, path, new NoDelay(), TimeSpan.FromSeconds(10), first.LastWrite, CancellationToken.None);
        Assert.True(second.Saved);
        Assert.NotNull(second.LastWrite);
        Assert.Equal(Expected(b), File.ReadAllBytes(path));
        Assert.Equal(Expected(a), File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));

        // Fijar una marca distinta no depende de la resolución del reloj del sistema de archivos y evita inferir
        // detección de marcas idénticas (nota 04:30): el conflicto se prueba con una marca observada diferente.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        DateTimeOffset changedMark = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        Assert.NotEqual(changedMark, first.LastWrite);
        ProjectSerializer.SaveResult stale = ProjectSerializer.SaveIfUnchanged(
            a, path, new NoDelay(), TimeSpan.FromSeconds(10), first.LastWrite, CancellationToken.None);
        Assert.False(stale.Saved);
        Assert.Equal(changedMark, stale.LastWrite);
        Assert.Equal(Expected(b), File.ReadAllBytes(path));
        Assert.Equal(Expected(a), File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
    }

    /// <summary>API pública y SaveFileSystem.Real, sin barrera: estado de conflicto y marca observada.</summary>
    [Fact]
    public void APIpublica_DevuelveConflictoYMarcaObservadaSinTocarElDestino()
    {
        string path = Path.Combine(_dir, "publica.rodaje");
        Project o = Named("Original O");
        Project a = Named("Proyecto A");
        Project b = Named("Proyecto B");
        ProjectSerializer.Save(o, path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        DateTimeOffset oldMark = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        byte[] bytesO = File.ReadAllBytes(path);

        ProjectSerializer.Save(a, path);
        byte[] bytesA = File.ReadAllBytes(path);
        DateTimeOffset markA = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        Assert.NotEqual(oldMark, markA);
        Assert.Equal(bytesO, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));

        ProjectSerializer.SaveResult conflict = ProjectSerializer.SaveIfUnchanged(b, path, oldMark);
        Assert.False(conflict.Saved);
        Assert.Equal(markA, conflict.LastWrite);
        Assert.Equal(bytesA, File.ReadAllBytes(path));
        Assert.Equal(bytesO, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));

        ProjectSerializer.SaveResult saved = ProjectSerializer.SaveIfUnchanged(b, path, conflict.LastWrite);
        Assert.True(saved.Saved);
        Assert.NotNull(saved.LastWrite);
        Assert.Equal(Expected(b), File.ReadAllBytes(path));
        Assert.Equal(bytesA, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
    }

    /// <summary>
    /// Si se esperaba una marca concreta y el archivo se movió antes de SaveLocked, el conflicto no recrea el destino ni
    /// toca el movido, el respaldo ni el temporal centinela.
    /// </summary>
    [Fact]
    public void MarcaConcretaConDestinoMovido_DevuelveConflictoSinTocarCentinelas()
    {
        string path = Path.Combine(_dir, "movido.rodaje");
        string moved = Path.Combine(_dir, "movido-fuera.rodaje");
        string backup = path + ProjectSerializer.BackupSuffix;
        string temp = path + ProjectSerializer.TempSuffix;
        Project present = Named("Presente");
        ProjectSerializer.Save(present, path);
        DateTimeOffset expected = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        File.WriteAllBytes(backup, [0xB1, 0x02]);
        File.WriteAllBytes(temp, [0xC3, 0x04]);
        File.Move(path, moved);
        byte[] movedBytes = File.ReadAllBytes(moved);
        byte[] backupBytes = File.ReadAllBytes(backup);
        byte[] tempBytes = File.ReadAllBytes(temp);

        ProjectSerializer.SaveResult result = ProjectSerializer.SaveIfUnchanged(Named("Otro"), path, expected);

        Assert.False(result.Saved);
        Assert.Null(result.LastWrite);
        Assert.False(File.Exists(path));
        Assert.Equal(movedBytes, File.ReadAllBytes(moved));
        Assert.Equal(backupBytes, File.ReadAllBytes(backup));
        Assert.Equal(tempBytes, File.ReadAllBytes(temp));
    }

    /// <summary>Guardado normal incondicional: expectedLastWrite null no exige que el destino exista ni compara marca.</summary>
    [Fact]
    public void ExpectedNull_GuardaIncondicionalAunqueElDestinoNoExista()
    {
        string path = Path.Combine(_dir, "incondicional.rodaje");
        Project project = Named("Proyecto nuevo");
        Assert.False(File.Exists(path));

        ProjectSerializer.SaveResult result = ProjectSerializer.SaveIfUnchanged(project, path, expectedLastWrite: null);

        Assert.True(result.Saved);
        Assert.NotNull(result.LastWrite);
        Assert.Equal(Expected(project), File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix));
        Assert.False(File.Exists(path + ProjectSerializer.BackupSuffix));
    }

    private static async Task<T> Completes<T>(Task<T> task)
    {
        Assert.Same(task, await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(15))));
        return await task;
    }

    private static Project Named(string name) => ProjectFactory.CreateDefault(name, new SequentialIdGenerator());

    private static byte[] Expected(Project project) =>
        Encoding.UTF8.GetBytes(ProjectSerializer.Serialize(project) + "\n");

    private class NoDelay : ProjectSerializer.SaveFileSystem
    {
        public int ReplaceCalls { get; private set; }

        public override IReadOnlyList<TimeSpan> RetryDelays => [];

        public override void Replace(string source, string destination, string backup)
        {
            ReplaceCalls++;
            base.Replace(source, destination, backup);
        }
    }

    private sealed class BarrierFileSystem : NoDelay, IDisposable
    {
        public ManualResetEventSlim Entered { get; } = new(false);

        public ManualResetEventSlim Release { get; } = new(false);

        public override void Replace(string source, string destination, string backup)
        {
            Entered.Set();
            if (!Release.Wait(TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException("La barrera de Replace no se liberó dentro del plazo.");
            }

            base.Replace(source, destination, backup);
        }

        public void Dispose()
        {
            Entered.Dispose();
            Release.Dispose();
        }
    }

    private sealed class MarkCapturingFileSystem : NoDelay
    {
        public DateTimeOffset? MarkAtPublish { get; private set; }

        public override void Replace(string source, string destination, string backup)
        {
            base.Replace(source, destination, backup);
            MarkAtPublish = new DateTimeOffset(File.GetLastWriteTimeUtc(destination), TimeSpan.Zero);
        }
    }
}
