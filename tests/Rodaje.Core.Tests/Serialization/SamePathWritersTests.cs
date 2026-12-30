using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Hardened;

namespace Rodaje.Core.Tests.Serialization;

/// <summary>
/// P1: dos guardados simultáneos sobre la misma ruta comparten <c>ruta.tmp</c> y se serializan por franja local.
/// El caso de dos tareas es multiplataforma. Los casos de dos procesos reales con mutex con nombre de Windows se
/// separan con <see cref="WindowsOnlyFactAttribute"/>: dueño vivo con liberación tardía, abandono controlado,
/// vencimiento del presupuesto de adquisición y cancelación antes de escribir.
/// </summary>
[Collection(nameof(TimingSensitiveTestGroup))]
public sealed class SamePathWritersTests : IDisposable
{
    private static readonly TimeSpan BarrierTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DiagnosticWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ShortAcquisitionBudget = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan LatePublicationProbe = TimeSpan.FromMilliseconds(250);

    private const string MutexHolderScript = """
        $ErrorActionPreference = 'Stop'
        $name = $env:RODAJE_TEST_MUTEX_NAME
        $mutex = [System.Threading.Mutex]::new($false, $name)
        if (-not $mutex.WaitOne([TimeSpan]::FromSeconds(20))) {
            [Console]::Error.WriteLine('ACQUIRE_TIMEOUT')
            exit 2
        }
        [Console]::Out.WriteLine('READY')
        [Console]::Out.Flush()
        $line = [Console]::In.ReadLine()
        if ($line -eq 'RELEASE') {
            $mutex.ReleaseMutex()
            [Console]::Out.WriteLine('RELEASED')
            [Console]::Out.Flush()
        }
        $mutex.Dispose()
        exit 0
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "Rodaje pruebas", $"Dos escritores ñ {Guid.NewGuid():N}");

    public SamePathWritersTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Una carpeta temporal sobrante no afecta a otras pruebas.
        }
        catch (UnauthorizedAccessException)
        {
            // Igual: el antivirus puede tener abierto un archivo recién escrito.
        }
    }

    [Fact]
    public async Task SamePathWriters_KeepOwnPayload()
    {
        string path = Path.Combine(_dir, "escritores concurrentes.rodaje");
        Project original = ProjectNamed("Original O");
        Project projectA = ProjectNamed("Proyecto A");
        Project projectB = ProjectNamed("Proyecto B");

        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesA = ExpectedPayload(projectA);
        byte[] bytesB = ExpectedPayload(projectB);
        Assert.NotEqual(bytesO, bytesA);
        Assert.NotEqual(bytesA, bytesB);

        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        using var fsA = new BarrierFileSystem();
        using var fsB = new BarrierFileSystem();
        Task<Exception?> taskA = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(projectA, path, fsA)));
        Task<Exception?>? taskB = null;
        Exception? errorA = null;
        Exception? errorB = null;
        byte[]? destinationWhenAReturned = null;
        byte[]? backupWhenAReturned = null;
        bool bReachedReplaceWhileAHeld = false;
        bool bReachedReplaceAfterA = false;

        try
        {
            // Iniciar A y esperar su barrera dentro de Replace, antes de base.Replace.
            Assert.True(fsA.Entered.Wait(BarrierTimeout), "A no llegó a la barrera de Replace dentro del plazo.");

            // Iniciar B solo cuando A ya está detenido en su barrera.
            taskB = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(projectB, path, fsB)));

            // Si una solución serializa los guardados, B quedará bloqueado antes de Replace y esta espera acotada
            // expirará; ese caso se admite más abajo. En el código sin serializar, B llega aquí enseguida.
            bReachedReplaceWhileAHeld = fsB.Entered.Wait(BarrierTimeout);

            if (bReachedReplaceWhileAHeld)
            {
                // Liberar primero A; B sigue detenido en su propia barrera mientras se lee el destino.
                fsA.Release.Set();
                Assert.True(await CompletesWithin(taskA, BarrierTimeout), "A no terminó tras liberar su barrera.");
                errorA = await taskA;
                destinationWhenAReturned = File.Exists(path) ? File.ReadAllBytes(path) : null;
                backupWhenAReturned = File.Exists(path + ProjectSerializer.BackupSuffix)
                    ? File.ReadAllBytes(path + ProjectSerializer.BackupSuffix)
                    : null;

                // Liberar B después de observar el resultado de A.
                fsB.Release.Set();
                Assert.True(await CompletesWithin(taskB, BarrierTimeout), "B no terminó tras liberar su barrera.");
                errorB = await taskB;
            }
            else
            {
                // B quedó bloqueado antes de Replace (serialización admitida) o terminó rechazado antes de llegar.
                fsA.Release.Set();
                Assert.True(await CompletesWithin(taskA, BarrierTimeout), "A no terminó tras liberar su barrera.");
                errorA = await taskA;
                destinationWhenAReturned = File.Exists(path) ? File.ReadAllBytes(path) : null;
                backupWhenAReturned = File.Exists(path + ProjectSerializer.BackupSuffix)
                    ? File.ReadAllBytes(path + ProjectSerializer.BackupSuffix)
                    : null;

                bReachedReplaceAfterA = fsB.Entered.Wait(BarrierTimeout);
                if (bReachedReplaceAfterA)
                {
                    fsB.Release.Set();
                    Assert.True(await CompletesWithin(taskB, BarrierTimeout), "B no terminó tras liberar su barrera.");
                    errorB = await taskB;
                }
                else
                {
                    // Rechazo explícito antes de Replace, o fin sin pasar por la barrera.
                    Assert.True(await CompletesWithin(taskB, BarrierTimeout), "B no llegó a Replace ni terminó dentro del plazo.");
                    errorB = await taskB;
                }
            }

            string diagnostic =
                $"O={Hash(bytesO)} A={Hash(bytesA)} B={Hash(bytesB)}\n" +
                $"barrera A: {fsA.Snapshot?.ToString() ?? "(no llegó)"}\n" +
                $"barrera B: {fsB.Snapshot?.ToString() ?? "(no llegó)"}\n" +
                $"destino al volver A: {HashOrMissing(destinationWhenAReturned)}\n" +
                $"bak al volver A: {HashOrMissing(backupWhenAReturned)}\n" +
                $"error A: {Describe(errorA)}\n" +
                $"error B: {Describe(errorB)}\n" +
                $"destino final: {HashFile(path)}\n" +
                $"bak final: {HashFile(path + ProjectSerializer.BackupSuffix)}";

            // En este escenario no hay propietario externo del mutex: A debe completar sin error y publicar A.
            Assert.True(
                errorA is null,
                "A debió completar el guardado sin error en este escenario sin propietario externo.\n" + diagnostic);
            Assert.True(
                destinationWhenAReturned is not null && destinationWhenAReturned.AsSpan().SequenceEqual(bytesA),
                "A informó éxito pero el destino no publicó los bytes de A mientras B seguía detenido.\n" + diagnostic);
            Assert.True(
                backupWhenAReturned is not null && backupWhenAReturned.AsSpan().SequenceEqual(bytesO),
                "A informó éxito pero la copia .bak no conservó el original O.\n" + diagnostic);

            if (errorB is null)
            {
                // Si B también informó éxito, su publicación debe ser la versión B y el .bak la versión A.
                Assert.True(
                    File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytesB),
                    "B informó éxito pero el destino final no contiene los bytes de B.\n" + diagnostic);
                Assert.True(
                    File.Exists(path + ProjectSerializer.BackupSuffix)
                        && File.ReadAllBytes(path + ProjectSerializer.BackupSuffix).AsSpan().SequenceEqual(bytesA),
                    "B informó éxito pero la copia .bak final no conserva la versión A.\n" + diagnostic);
            }
            else
            {
                // Solo se admite un rechazo de B si es el error de contención previsto; nunca una excepción arbitraria.
                Assert.True(
                    IsExpectedContention(errorB),
                    $"B falló con una excepción no prevista para contención.\n{diagnostic}\nerror B: {Describe(errorB)}");
                Assert.True(
                    File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytesA),
                    "B fue rechazado pero alteró los bytes publicados por A.\n" + diagnostic);
                Assert.True(
                    File.Exists(path + ProjectSerializer.BackupSuffix)
                        && File.ReadAllBytes(path + ProjectSerializer.BackupSuffix).AsSpan().SequenceEqual(bytesO),
                    "B fue rechazado pero alteró la copia .bak original.\n" + diagnostic);
            }

            // No deben quedar temporales de ninguno de los dos escritores al terminar ambos.
            Assert.False(File.Exists(path + ProjectSerializer.TempSuffix), "Quedó un temporal tras terminar ambos escritores.\n" + diagnostic);
        }
        finally
        {
            // Liberar siempre las barreras para no dejar tareas colgadas si una aserción falla.
            fsA.Release.Set();
            fsB.Release.Set();
            if (await CompletesWithin(taskA, BarrierTimeout))
            {
                await taskA;
            }

            if (taskB is not null && await CompletesWithin(taskB, BarrierTimeout))
            {
                await taskB;
            }
        }

        await RunLocalGateBudgetScenariosAsync();
    }

    [WindowsOnlyFact("El auxiliar PowerShell y el mutex con nombre Local\\ solo existen en Windows.")]
    [Trait("Categoria", "SoloWindows")]
    public async Task SamePathWriters_WindowsProcessOwnerWaitAndAbandonedRecovery()
    {
        await RunLiveOwnerProcessScenarioAsync();
        await RunAbandonedOwnerProcessScenarioAsync();
    }

    [WindowsOnlyFact("El auxiliar PowerShell y el mutex con nombre Local\\ solo existen en Windows.")]
    [Trait("Categoria", "SoloWindows")]
    public async Task SamePathWriters_WindowsProcessAcquisitionTimeoutDoesNotPublishLate()
    {
        await RunTimeoutOwnerProcessScenarioAsync();
        await RunDelayedWaitProbeBudgetScenarioAsync();
    }

    private async Task RunDelayedWaitProbeBudgetScenarioAsync()
    {
        string path = Path.Combine(_dir, "sonda demorada presupuesto.rodaje");
        Project original = ProjectNamed("Original sonda demorada O");
        Project projectB = ProjectNamed("Sonda demorada B");
        Project projectC = ProjectNamed("Sonda demorada C posterior");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesB = ExpectedPayload(projectB);
        byte[] bytesC = ExpectedPayload(projectC);
        Assert.NotEqual(bytesO, bytesB);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        using var probe = new BlockingWaitProbeFileSystem();
        Task<Exception?>? saveTask = null;
        try
        {
            saveTask = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(
                projectB,
                path,
                probe,
                ShortAcquisitionBudget,
                CancellationToken.None)));
            Assert.True(probe.WaitEntered.Wait(BarrierTimeout), "B no alcanzó la sonda de espera antes del mutex.");
            Assert.False(saveTask.IsCompleted, "B terminó antes de retener la sonda de espera.");

            // Cronómetro externo: la sonda se retiene hasta superar con holgura el presupuesto de 300 ms.
            var waitWatch = Stopwatch.StartNew();
            while (waitWatch.Elapsed <= ShortAcquisitionBudget)
            {
                await Task.Delay(10);
            }

            Assert.True(
                waitWatch.Elapsed > ShortAcquisitionBudget,
                $"El cronómetro externo no superó el presupuesto: {waitWatch.Elapsed.TotalMilliseconds:0} ms.");
            Assert.False(saveTask.IsCompleted, "B debió seguir detenido en la sonda de espera.");
            probe.ReleaseWait.Set();

            Assert.True(
                await CompletesWithin(saveTask, BarrierTimeout),
                "B no terminó después de liberar la sonda de espera con el presupuesto vencido.");
            Exception? errorB = await saveTask;
            string diagnostic =
                $"O={Hash(bytesO)} B={Hash(bytesB)} C={Hash(bytesC)} " +
                $"destino={HashFile(path)} tmp={File.Exists(path + ProjectSerializer.TempSuffix)} " +
                $"bak={HashFile(path + ProjectSerializer.BackupSuffix)}";
            Assert.True(
                errorB is SaveAcquisitionTimeoutException,
                $"Se esperaba SaveAcquisitionTimeoutException tras vencer el presupuesto en la sonda demorada; fue {Describe(errorB)}. {diagnostic}");
            AssertUntouchedWhileWaiting(path, bytesO, "sonda demorada con presupuesto vencido");
            await Task.Delay(LatePublicationProbe);
            AssertUntouchedWhileWaiting(path, bytesO, "sonda demorada sin publicación tardía");

            ProjectSerializer.Save(projectC, path);
            AssertPublished(path, bytesC, bytesO, "guardado posterior a sonda demorada");
        }
        finally
        {
            probe.ReleaseWait.Set();
            await ObserveTaskWithinAsync(saveTask);
        }
    }

    [WindowsOnlyFact("El auxiliar PowerShell y el mutex con nombre Local\\ solo existen en Windows.")]
    [Trait("Categoria", "SoloWindows")]
    public async Task SamePathWriters_WindowsProcessCancellationDoesNotPublishLate()
    {
        await RunCancellationOwnerProcessScenarioAsync();
    }

    private async Task RunLocalGateBudgetScenariosAsync()
    {
        await RunLocalGateTimeoutScenarioAsync();
        await RunLocalGateCancellationScenarioAsync();
        await RunCancellationAfterPublicationStartedScenarioAsync();
    }

    private async Task RunLocalGateTimeoutScenarioAsync()
    {
        string path = Path.Combine(_dir, "franja local timeout.rodaje");
        Project original = ProjectNamed("Original timeout franja O");
        Project projectA = ProjectNamed("Timeout franja A");
        Project projectB = ProjectNamed("Timeout franja B");
        Project projectC = ProjectNamed("Timeout franja C posterior");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesA = ExpectedPayload(projectA);
        byte[] bytesB = ExpectedPayload(projectB);
        byte[] bytesC = ExpectedPayload(projectC);
        Assert.NotEqual(bytesA, bytesB);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        using var fsA = new BarrierFileSystem();
        Task<Exception?> taskA = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(projectA, path, fsA)));
        Task<Exception?>? taskB = null;
        try
        {
            Assert.True(fsA.Entered.Wait(BarrierTimeout), "A no llegó a la barrera de Replace de la franja local.");
            taskB = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(
                projectB,
                path,
                new ProjectSerializer.SaveFileSystem(),
                ShortAcquisitionBudget,
                CancellationToken.None)));
            Assert.True(
                await CompletesWithin(taskB, BarrierTimeout),
                "B no agotó el presupuesto de adquisición esperando la franja local.");
            Exception? errorB = await taskB;
            Assert.True(
                errorB is SaveAcquisitionTimeoutException,
                $"Se esperaba SaveAcquisitionTimeoutException al agotar el presupuesto de la franja local; fue {Describe(errorB)}.");
            AssertOnlyOwnerTempPresent(path, bytesO, bytesA, "timeout de franja local");

            fsA.Release.Set();
            Assert.True(await CompletesWithin(taskA, BarrierTimeout), "A no terminó tras liberar su barrera.");
            Exception? errorA = await taskA;
            Assert.True(errorA is null, $"A falló tras liberar su barrera: {Describe(errorA)}");
            AssertPublished(path, bytesA, bytesO, "timeout de franja local tras liberar A");
            await Task.Delay(LatePublicationProbe);
            AssertPublished(path, bytesA, bytesO, "timeout de franja local sin publicación tardía");

            ProjectSerializer.Save(projectC, path);
            AssertPublished(path, bytesC, bytesA, "guardado posterior a timeout de franja local");
        }
        finally
        {
            fsA.Release.Set();
            if (await CompletesWithin(taskA, BarrierTimeout))
            {
                await taskA;
            }

            await ObserveTaskWithinAsync(taskB);
        }
    }

    private async Task RunLocalGateCancellationScenarioAsync()
    {
        string path = Path.Combine(_dir, "franja local cancelacion.rodaje");
        Project original = ProjectNamed("Original cancelacion franja O");
        Project projectA = ProjectNamed("Cancelacion franja A");
        Project projectB = ProjectNamed("Cancelacion franja B");
        Project projectC = ProjectNamed("Cancelacion franja C posterior");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesA = ExpectedPayload(projectA);
        byte[] bytesB = ExpectedPayload(projectB);
        byte[] bytesC = ExpectedPayload(projectC);
        Assert.NotEqual(bytesA, bytesB);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        using var fsA = new BarrierFileSystem();
        using var cts = new CancellationTokenSource();
        using var started = new ManualResetEventSlim(false);
        Task<Exception?> taskA = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(projectA, path, fsA)));
        Task<Exception?>? taskB = null;
        try
        {
            Assert.True(fsA.Entered.Wait(BarrierTimeout), "A no llegó a la barrera de Replace de la franja local.");
            taskB = Task.Run<Exception?>(() =>
            {
                started.Set();
                return Record.Exception(() => ProjectSerializer.Save(
                    projectB,
                    path,
                    new ProjectSerializer.SaveFileSystem(),
                    TimeSpan.FromSeconds(10),
                    cts.Token));
            });
            Assert.True(started.Wait(BarrierTimeout), "B no arrancó su intento de guardado.");
            await Task.Delay(150);
            Assert.False(taskB.IsCompleted, "B terminó antes de cancelar la espera de la franja local.");
            cts.Cancel();
            Assert.True(await CompletesWithin(taskB, BarrierTimeout), "La cancelación no interrumpió la espera de la franja local.");
            Exception? errorB = await taskB;
            Assert.True(
                errorB is OperationCanceledException,
                $"Se esperaba OperationCanceledException al cancelar la franja local; fue {Describe(errorB)}.");
            AssertOnlyOwnerTempPresent(path, bytesO, bytesA, "cancelación de franja local");

            fsA.Release.Set();
            Assert.True(await CompletesWithin(taskA, BarrierTimeout), "A no terminó tras liberar su barrera.");
            Exception? errorA = await taskA;
            Assert.True(errorA is null, $"A falló tras liberar su barrera: {Describe(errorA)}");
            AssertPublished(path, bytesA, bytesO, "cancelación de franja local tras liberar A");
            await Task.Delay(LatePublicationProbe);
            AssertPublished(path, bytesA, bytesO, "cancelación de franja local sin publicación tardía");

            ProjectSerializer.Save(projectC, path);
            AssertPublished(path, bytesC, bytesA, "guardado posterior a cancelación de franja local");
        }
        finally
        {
            cts.Cancel();
            fsA.Release.Set();
            if (await CompletesWithin(taskA, BarrierTimeout))
            {
                await taskA;
            }

            await ObserveTaskWithinAsync(taskB);
        }
    }

    private async Task RunCancellationAfterPublicationStartedScenarioAsync()
    {
        string path = Path.Combine(_dir, "cancelacion tras iniciar publicacion.rodaje");
        Project original = ProjectNamed("Original cancelacion publicacion O");
        Project projectA = ProjectNamed("Cancelacion publicacion A");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesA = ExpectedPayload(projectA);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        using var fsA = new BarrierFileSystem();
        using var cts = new CancellationTokenSource();
        Task<Exception?> taskA = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(
            projectA,
            path,
            fsA,
            TimeSpan.FromSeconds(10),
            cts.Token)));
        try
        {
            Assert.True(fsA.Entered.Wait(BarrierTimeout), "A no llegó a Replace antes de cancelar la publicación ya iniciada.");
            cts.Cancel();
            fsA.Release.Set();
            Assert.True(await CompletesWithin(taskA, BarrierTimeout), "A no resolvió la publicación ya iniciada.");
            Exception? errorA = await taskA;
            Assert.True(
                errorA is null,
                $"La cancelación tras iniciar la publicación no debe cambiar el resultado real: {Describe(errorA)}");
            AssertPublished(path, bytesA, bytesO, "publicación ya iniciada");
        }
        finally
        {
            cts.Cancel();
            fsA.Release.Set();
            if (await CompletesWithin(taskA, BarrierTimeout))
            {
                await taskA;
            }
        }
    }

    private async Task RunTimeoutOwnerProcessScenarioAsync()
    {
        string path = Path.Combine(_dir, "dos procesos timeout.rodaje");
        Project original = ProjectNamed("Original timeout proceso O");
        Project projectB = ProjectNamed("Timeout proceso B");
        Project projectC = ProjectNamed("Timeout proceso C posterior");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesB = ExpectedPayload(projectB);
        byte[] bytesC = ExpectedPayload(projectC);
        Assert.NotEqual(bytesB, bytesO);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        string mutexName = MutexNameFor(path);
        Process? holder = null;
        Task<Exception?>? saveTask = null;
        using var probe = new WaitProbeFileSystem();
        try
        {
            holder = await StartMutexHolderAsync(mutexName);
            saveTask = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(
                projectB,
                path,
                probe,
                ShortAcquisitionBudget,
                CancellationToken.None)));
            Assert.True(probe.WaitEntered.Wait(BarrierTimeout), "B no alcanzó el punto de espera del mutex entre procesos.");
            Assert.True(
                await CompletesWithin(saveTask, BarrierTimeout),
                "B no agotó el presupuesto de adquisición esperando el mutex del dueño vivo.");
            Exception? errorB = await saveTask;
            Assert.True(
                errorB is SaveAcquisitionTimeoutException,
                $"Se esperaba SaveAcquisitionTimeoutException al agotar el presupuesto del mutex; fue {Describe(errorB)}.");
            Assert.False(holder.HasExited, "El auxiliar propietario terminó antes de tiempo.");
            AssertUntouchedWhileWaiting(path, bytesO, "timeout dueño vivo");

            await ReleaseMutexHolderAsync(holder);
            await Task.Delay(LatePublicationProbe);
            AssertUntouchedWhileWaiting(path, bytesO, "timeout dueño vivo tras liberar");

            ProjectSerializer.Save(projectC, path);
            AssertPublished(path, bytesC, bytesO, "guardado posterior a timeout de proceso");
        }
        finally
        {
            if (holder is not null)
            {
                await TerminateOwnedProcessAsync(holder);
                holder.Dispose();
            }

            await ObserveTaskWithinAsync(saveTask);
        }
    }

    private async Task RunCancellationOwnerProcessScenarioAsync()
    {
        string path = Path.Combine(_dir, "dos procesos cancelacion.rodaje");
        Project original = ProjectNamed("Original cancelacion proceso O");
        Project projectB = ProjectNamed("Cancelacion proceso B");
        Project projectC = ProjectNamed("Cancelacion proceso C posterior");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesB = ExpectedPayload(projectB);
        byte[] bytesC = ExpectedPayload(projectC);
        Assert.NotEqual(bytesB, bytesO);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        string mutexName = MutexNameFor(path);
        Process? holder = null;
        Task<Exception?>? saveTask = null;
        using var probe = new WaitProbeFileSystem();
        using var cts = new CancellationTokenSource();
        try
        {
            holder = await StartMutexHolderAsync(mutexName);
            saveTask = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(
                projectB,
                path,
                probe,
                TimeSpan.FromSeconds(10),
                cts.Token)));
            Assert.True(probe.WaitEntered.Wait(BarrierTimeout), "B no alcanzó el punto de espera del mutex entre procesos.");
            Assert.False(saveTask.IsCompleted, "B terminó antes de cancelar la espera del mutex.");
            cts.Cancel();
            Assert.True(
                await CompletesWithin(saveTask, BarrierTimeout),
                "La cancelación no interrumpió la espera del mutex del dueño vivo.");
            Exception? errorB = await saveTask;
            Assert.True(
                errorB is OperationCanceledException,
                $"Se esperaba OperationCanceledException al cancelar la espera del mutex; fue {Describe(errorB)}.");
            Assert.False(holder.HasExited, "El auxiliar propietario terminó antes de tiempo.");
            AssertUntouchedWhileWaiting(path, bytesO, "cancelación dueño vivo");

            await ReleaseMutexHolderAsync(holder);
            await Task.Delay(LatePublicationProbe);
            AssertUntouchedWhileWaiting(path, bytesO, "cancelación dueño vivo tras liberar");

            ProjectSerializer.Save(projectC, path);
            AssertPublished(path, bytesC, bytesO, "guardado posterior a cancelación de proceso");
        }
        finally
        {
            cts.Cancel();
            if (holder is not null)
            {
                await TerminateOwnedProcessAsync(holder);
                holder.Dispose();
            }

            await ObserveTaskWithinAsync(saveTask);
        }
    }

    private async Task RunLiveOwnerProcessScenarioAsync()
    {
        string path = Path.Combine(_dir, "dos procesos dueño vivo.rodaje");
        Project original = ProjectNamed("Original proceso dueño vivo O");
        Project projectB = ProjectNamed("Proceso dueño vivo B");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesB = ExpectedPayload(projectB);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        string mutexName = MutexNameFor(path);
        Process? holder = null;
        Task<Exception?>? saveTask = null;
        using var probe = new WaitProbeFileSystem();
        try
        {
            holder = await StartMutexHolderAsync(mutexName);
            Assert.False(holder.HasExited, "El auxiliar propietario terminó antes de intentar guardar.");

            saveTask = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(projectB, path, probe)));
            Assert.True(probe.WaitEntered.Wait(BarrierTimeout), "B no alcanzó el punto de espera del mutex entre procesos.");

            // Observador diagnóstico externo de 5 s: no es un plazo del producto, solo evidencia que B sigue esperando.
            await Task.Delay(DiagnosticWait);
            Assert.False(saveTask.IsCompleted,
                $"B terminó mientras el proceso propietario vivo mantenía el mutex. Resultado: {(saveTask.IsCompleted ? Describe(await saveTask) : "pendiente")}.");
            Assert.False(holder.HasExited, "El auxiliar propietario terminó antes de liberar el mutex.");
            AssertUntouchedWhileWaiting(path, bytesO, "dueño vivo");

            await ReleaseMutexHolderAsync(holder);
            Assert.True(await CompletesWithin(saveTask, HelperTimeout), "B no terminó después de la liberación tardía del mutex.");
            Exception? errorB = await saveTask;
            Assert.True(errorB is null, $"B falló después de la liberación tardía: {Describe(errorB)}");
            AssertPublished(path, bytesB, bytesO, "dueño vivo");
        }
        finally
        {
            if (holder is not null)
            {
                await TerminateOwnedProcessAsync(holder);
                holder.Dispose();
            }

            await ObserveTaskWithinAsync(saveTask);
        }
    }

    private async Task RunAbandonedOwnerProcessScenarioAsync()
    {
        string path = Path.Combine(_dir, "dos procesos dueño abandonado.rodaje");
        Project original = ProjectNamed("Original proceso abandonado O");
        Project projectB = ProjectNamed("Proceso abandonado B");
        Project projectC = ProjectNamed("Proceso abandonado C posterior");
        byte[] bytesO = ExpectedPayload(original);
        byte[] bytesB = ExpectedPayload(projectB);
        byte[] bytesC = ExpectedPayload(projectC);
        ProjectSerializer.Save(original, path);
        Assert.Equal(bytesO, File.ReadAllBytes(path));

        string mutexName = MutexNameFor(path);
        Process? holder = null;
        Task<Exception?>? saveTask = null;
        using var probe = new WaitProbeFileSystem();
        try
        {
            holder = await StartMutexHolderAsync(mutexName);
            Assert.False(holder.HasExited, "El auxiliar propietario terminó antes de intentar guardar.");

            saveTask = Task.Run<Exception?>(() => Record.Exception(() => ProjectSerializer.Save(projectB, path, probe)));
            Assert.True(probe.WaitEntered.Wait(BarrierTimeout), "B no alcanzó el punto de espera del mutex entre procesos.");

            // Mismo observador diagnóstico de 5 s: B sigue pendiente y no toca archivos mientras el dueño vive.
            await Task.Delay(DiagnosticWait);
            Assert.False(saveTask.IsCompleted,
                $"B terminó mientras el proceso propietario vivo mantenía el mutex. Resultado: {(saveTask.IsCompleted ? Describe(await saveTask) : "pendiente")}.");
            Assert.False(holder.HasExited, "El auxiliar propietario terminó antes del abandono controlado.");
            AssertUntouchedWhileWaiting(path, bytesO, "dueño abandonado");

            // Matar solo este proceso propio sin ReleaseMutex deja el mutex abandonado para B.
            await TerminateOwnedProcessAsync(holder);
            Assert.True(await CompletesWithin(saveTask, HelperTimeout), "B no se recuperó tras el abandono del mutex.");
            Exception? errorB = await saveTask;
            Assert.True(errorB is null, $"B falló tras el abandono controlado del mutex: {Describe(errorB)}");
            AssertPublished(path, bytesB, bytesO, "abandono controlado");

            // Guardado posterior normal: debe seguir funcionando y rotar el respaldo a la versión B.
            ProjectSerializer.Save(projectC, path);
            AssertPublished(path, bytesC, bytesB, "guardado posterior");
        }
        finally
        {
            if (holder is not null)
            {
                await TerminateOwnedProcessAsync(holder);
                holder.Dispose();
            }

            await ObserveTaskWithinAsync(saveTask);
        }
    }

    private static bool IsExpectedContention(Exception error) =>
        error is UnauthorizedAccessException
        || (error is IOException && error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021));

    private static string MutexNameFor(string path)
    {
        string fullPath = Path.GetFullPath(path);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
        return @"Local\Rodaje.Save." + Convert.ToHexString(hash);
    }

    private static async Task<Process> StartMutexHolderAsync(string mutexName)
    {
        string powershell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        var info = new ProcessStartInfo
        {
            FileName = File.Exists(powershell) ? powershell : "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-EncodedCommand");
        info.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(MutexHolderScript)));
        info.Environment["RODAJE_TEST_MUTEX_NAME"] = mutexName;

        Process started = Process.Start(info) ?? throw new InvalidOperationException("No se pudo iniciar el auxiliar propio del mutex.");
        try
        {
            Task<string?> readyTask = started.StandardOutput.ReadLineAsync();
            Assert.True(await CompletesWithin(readyTask, HelperTimeout), "El auxiliar propio no señaló READY dentro del plazo.");
            Assert.Equal("READY", await readyTask);
            return started;
        }
        catch
        {
            await TerminateOwnedProcessAsync(started);
            started.Dispose();
            throw;
        }
    }

    private static async Task ReleaseMutexHolderAsync(Process holder)
    {
        await holder.StandardInput.WriteLineAsync("RELEASE");
        await holder.StandardInput.FlushAsync();
        Assert.True(await CompletesWithin(holder.WaitForExitAsync(), HelperTimeout), "El auxiliar propio no terminó tras RELEASE.");
        Assert.Equal(0, holder.ExitCode);
    }

    private static async Task TerminateOwnedProcessAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
            // El proceso propio ya había terminado.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Solo puede ocurrir si el proceso propio acaba de terminar.
        }

        await CompletesWithin(process.WaitForExitAsync(), CleanupTimeout);
    }

    private static async Task ObserveTaskWithinAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }

        if (await CompletesWithin(task, CleanupTimeout))
        {
            await task;
        }
    }

    private static void AssertUntouchedWhileWaiting(string path, byte[] bytesO, string scenario)
    {
        Assert.True(File.Exists(path), $"Desapareció el original durante la espera ({scenario}).");
        Assert.Equal(bytesO, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix), $"Apareció un .tmp durante la espera ({scenario}).");
        Assert.False(File.Exists(path + ProjectSerializer.BackupSuffix), $"Apareció un .bak durante la espera ({scenario}).");
    }

    private static void AssertOnlyOwnerTempPresent(string path, byte[] bytesO, byte[] ownerBytes, string scenario)
    {
        Assert.True(File.Exists(path), $"Desapareció el original durante la espera ({scenario}).");
        Assert.Equal(bytesO, File.ReadAllBytes(path));
        Assert.True(File.Exists(path + ProjectSerializer.TempSuffix), $"Desapareció el .tmp del dueño durante la espera ({scenario}).");
        Assert.Equal(ownerBytes, File.ReadAllBytes(path + ProjectSerializer.TempSuffix));
        Assert.False(File.Exists(path + ProjectSerializer.BackupSuffix), $"Apareció un .bak durante la espera ({scenario}).");
    }

    private static void AssertPublished(string path, byte[] expectedPublished, byte[] expectedBackup, string scenario)
    {
        Assert.True(File.Exists(path), $"No existe el destino tras publicar ({scenario}).");
        Assert.Equal(expectedPublished, File.ReadAllBytes(path));
        Assert.True(File.Exists(path + ProjectSerializer.BackupSuffix), $"No existe .bak tras publicar ({scenario}).");
        Assert.Equal(expectedBackup, File.ReadAllBytes(path + ProjectSerializer.BackupSuffix));
        Assert.False(File.Exists(path + ProjectSerializer.TempSuffix), $"Quedó .tmp tras publicar ({scenario}).");
    }

    private sealed class WaitProbeFileSystem : ProjectSerializer.SaveFileSystem, IDisposable
    {
        public ManualResetEventSlim WaitEntered { get; } = new(false);

        public override void EnteringCrossProcessWait() => WaitEntered.Set();

        public void Dispose() => WaitEntered.Dispose();
    }

    private sealed class BlockingWaitProbeFileSystem : ProjectSerializer.SaveFileSystem, IDisposable
    {
        private static readonly TimeSpan ReleaseGuard = TimeSpan.FromSeconds(30);

        public ManualResetEventSlim WaitEntered { get; } = new(false);

        public ManualResetEventSlim ReleaseWait { get; } = new(false);

        public override void EnteringCrossProcessWait()
        {
            WaitEntered.Set();
            if (!ReleaseWait.Wait(ReleaseGuard))
            {
                throw new TimeoutException("La sonda de espera no se liberó dentro del plazo.");
            }
        }

        public void Dispose()
        {
            WaitEntered.Dispose();
            ReleaseWait.Dispose();
        }
    }

    private static async Task<bool> CompletesWithin(Task task, TimeSpan timeout)
    {
        Task winner = await Task.WhenAny(task, Task.Delay(timeout));
        return winner == task;
    }

    private static Project ProjectNamed(string name)
    {
        Project project = SerializationSamples.Rich();
        project.Name = name;
        return project;
    }

    private static byte[] ExpectedPayload(Project project) =>
        Encoding.UTF8.GetBytes(ProjectSerializer.Serialize(project) + "\n");

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static string HashOrMissing(byte[]? bytes) => bytes is null ? "(ausente)" : Hash(bytes);

    private static string HashFile(string path) => File.Exists(path) ? Hash(File.ReadAllBytes(path)) : "(ausente)";

    private static string Describe(Exception? error) => error is null ? "ninguno" : $"{error.GetType().Name}: {error.Message}";

    private sealed record BarrierSnapshot(
        string DestinationHash,
        string TempHash,
        bool TempExists,
        bool BackupExists,
        string BackupHash)
    {
        public override string ToString() =>
            $"destino={DestinationHash}, tmp={TempHash} (existe={TempExists}), bak={BackupHash} (existe={BackupExists})";
    }

    /// <summary>Barrera separada al entrar en Replace, antes de llamar a <c>base.Replace</c>; registra hashes.</summary>
    private sealed class BarrierFileSystem : ProjectSerializer.SaveFileSystem, IDisposable
    {
        // Mayor que la espera de observación de la prueba: la barrera solo se rinde si algo deja de liberarla.
        private static readonly TimeSpan ReleaseGuard = TimeSpan.FromSeconds(30);

        public ManualResetEventSlim Entered { get; } = new(initialState: false);

        public ManualResetEventSlim Release { get; } = new(initialState: false);

        public BarrierSnapshot? Snapshot { get; private set; }

        public override void Replace(string source, string destination, string backup)
        {
            Snapshot = Capture(source, destination, backup);
            Entered.Set();
            if (!Release.Wait(ReleaseGuard))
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

        private static BarrierSnapshot Capture(string source, string destination, string backup)
        {
            bool tempExists = File.Exists(source);
            bool backupExists = File.Exists(backup);
            return new BarrierSnapshot(
                HashFile(destination),
                tempExists ? Hash(File.ReadAllBytes(source)) : "(ausente)",
                tempExists,
                backupExists,
                backupExists ? Hash(File.ReadAllBytes(backup)) : "(ausente)");
        }
    }
}
