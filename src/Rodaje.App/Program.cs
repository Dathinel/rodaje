using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Rodaje.App.Diagnostics;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Settings;
using Rodaje.App.Shell;
using Rodaje.App.Views.Player;
using Rodaje.Engine.Timeline;

namespace Rodaje.App;

/// <summary>Entrada propia (DISABLE_XAML_GENERATED_MAIN) para medir el arranque y poner el motor en marcha antes que WinUI.</summary>
internal static partial class Program
{
    public static Metrics Metrics => RuntimeState.Metrics;

    public static int ExitCode { get; set; }

    private static string? s_errorFolder = AppContext.BaseDirectory;

    public static App? Instance { get; private set; }

    /// <summary>Las últimas líneas de la sesión, para el informe de un fallo.</summary>
    public static SessionLog Log => RuntimeState.Log;

    /// <summary>Informes de fallo en <c>%LOCALAPPDATA%\Rodaje\fallos\</c>.</summary>
    public static CrashReporter Crashes => RuntimeState.Crashes;

    private static class RuntimeState
    {
        internal static readonly Metrics Metrics = new();
        internal static readonly SessionLog Log = new();
        internal static readonly CrashReporter Crashes = new(CrashReporter.DefaultFolder, ReadVersion(), Log, DescribeGpu);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        bool mcp = args.Contains("--mcp", StringComparer.OrdinalIgnoreCase);
        if (mcp || args.Contains("--cli", StringComparer.OrdinalIgnoreCase))
        {
            using StreamWriter output = new(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            using StreamWriter error = new(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
            using StreamReader input = new(Console.OpenStandardInput(), Encoding.UTF8);
            try
            {
                Console.SetOut(error);
                Console.SetError(error);
                AgentCli.Options? background = null;
                int code = AgentCli.RunAsync(args, input, output, error, background: options => background = options).GetAwaiter().GetResult();
                if (background is null) return code;
                // El hilo STA que entró en Main arranca WinUI; los hijos heredan NUL, no la salida JSON.
                using var silence = new AgentCliOutput();
                return RunApplication([], new(background, input, output, error));
            }
            catch (Exception)
            {
                return AgentCli.InternalFailure(output, error, mcp);
            }
        }

        return RunApplication(args);
    }

    static partial void InitializeWindowsAppSdk();

    // El JIT tampoco debe resolver tipos de WinUI cuando solo se pide el cliente.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApplication(string[] args, AgentCli.BackgroundRun? cliRun = null)
    {
        InitializeWindowsAppSdk();
        Metrics.Milestone("main");
        if (args.Contains("--guion", StringComparer.OrdinalIgnoreCase))
        {
            s_errorFolder = Rodaje.Media.EnvironmentVariables.Read(AppDataPaths.OverrideVariable);
            if (s_errorFolder is null)
            {
                Console.Error.WriteLine("--guion exige RODAJE_DATOS (la carpeta de la corrida).");
                return 3;
            }

            // Los proxies y el render en caché tampoco salen de la carpeta de la corrida.
            foreach (string name in new[] { Rodaje.Media.EnvironmentVariables.Proxies, Rodaje.Media.EnvironmentVariables.Render })
            {
                if (Rodaje.Media.EnvironmentVariables.Read(name) is null)
                {
                    Environment.SetEnvironmentVariable(name, Path.Combine(s_errorFolder, name.ToLowerInvariant()));
                }
            }
        }
        InstallCrashReporting();
        try
        {
            AppOptions options = AppOptions.Parse(args) with { CliRun = cliRun };
            Metrics.RecordSamples = options.MeasureSeconds is not null || options.SelfTest || options.StartupProbe;
            if (options.ChaosSeed is not null || options.ScriptPath is not null)
            {
                // El caos no deja rastro fuera de su carpeta: sin RODAJE_DATOS escribiría en los datos del usuario.
                AppDataPaths.Sandbox = Rodaje.Media.EnvironmentVariables.Read(AppDataPaths.OverrideVariable) is not null
                    ? AppDataPaths.Root
                    : throw new InvalidOperationException("--caos y --guion exigen RODAJE_DATOS (la carpeta de la corrida).");
            }

            // Con las opciones ya leídas: una corrida automática no abre la copia del registro ni recupera sesiones.
            _ = Crashes.BeginSession(options.IsAutomated);
            if (options.SelfTest && Crashes.Version == "?")
            {
                // Sin la versión, los informes de fallo no sirven para saber qué compilación falló (AOT recorta atributos).
                AppendErrorFile("autoprueba: la versión del informe de fallos es «?» (falta AssemblyInformationalVersionAttribute en el exe).");
            }

            var settings = new SettingsStore(SettingsStore.DefaultPath) { ReadOnly = cliRun is not null };
            string? settingsWarning = settings.Load();
            Metrics.Milestone("ajustes");
            if (OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                // Antes del primer dispositivo y del perfil de la GPU: los dos usan el adaptador elegido.
                Rodaje.Media.Gpu.GpuAdapterChoice.Preferred = settings.Current.GpuAdapter;
            }

            StartupSplash.Show(settings.Current, options.RunsInBackground);
            // Sin archivos que abrir, el motor (FFmpeg y la GPU) arranca después del primer cuadro de la ventana (MainWindow):
            // cargar sus DLL a la vez que las de WinUI se disputa el cargador de Windows y el disco, y en frío retrasaba la
            // ventana medio segundo. Con archivos, el primer cuadro del video manda: arranca ya (200 ms antes).
            using var engine = new PlayerEngine(options.EnableAudio, options.NoProxies ? ProxyUsage.Never : settings.Current.ProxyUsage, Metrics);
            if (options.Files.Count > 0)
            {
                engine.Start();
                Metrics.Milestone("motor_lanzado");
            }
            // Los archivos de la línea de comandos se leen mientras WinUI levanta la ventana.
            var prober = new PrefetchingProber(new FfmpegMediaProber());
            prober.Prefetch(options.Files.Where(f => !ProjectPaths.IsProjectFile(f)));
            RunInterface(() => Instance = new App(options, engine, prober, settings, settingsWarning));
            ChaosRun.Mark("interfaz terminada");
            // Application.Exit (o la última ventana cerrada) vuelve aquí: cierre limpio antes de soltar el motor, que
            // puede tardar o quedar a medias si alguien mata el proceso mientras tanto.
            Crashes.EndSession();
        }
#pragma warning disable CA1031 // Último recurso: deja el motivo en un archivo junto al exe.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            StartupSplash.Close();
            AppendErrorFile(ex.ToString());
            Crashes.Write(CrashKind.Startup, ex, fatal: true);
            if (cliRun is not null) return AgentCli.InternalFailure(cliRun.Output, cliRun.Error, cliRun.Options.Mcp);
            return 3;
        }

        Crashes.EndSession();
        ChaosRun.Mark("Main termina");
        return ExitCode;
    }

    /// <summary>
    /// Deja el error en <c>rodaje-error.txt</c> junto al exe (una app de ventana no tiene consola) y un informe
    /// «recuperado» en <c>fallos\</c>, que se puede escribir aunque la carpeta del exe no (Archivos de programa).
    /// </summary>
    /// <returns>La ruta del informe, o nulo si no se pudo escribir.</returns>
    public static string? WriteCrash(string? text)
    {
        string? path = Crashes.Write(CrashKind.Caught, text, fatal: false, out bool repeated);
        if (!repeated)
        {
            AppendErrorFile(text);
        }

        return path;
    }

    /// <summary>Informa una excepción que llegó por una de las vías sin atrapar (también en <c>rodaje-error.txt</c>).</summary>
    public static string? ReportException(CrashKind kind, Exception exception, bool fatal) => ReportException(kind, exception, fatal, out _);

    /// <summary>
    /// Como <see cref="ReportException(CrashKind, Exception, bool)"/>; <paramref name="repeated"/> dice que era una
    /// repetición sin informe propio (ráfaga): ni <c>rodaje-error.txt</c> ni aviso otra vez.
    /// </summary>
    public static string? ReportException(CrashKind kind, Exception exception, bool fatal, out bool repeated)
    {
        string? path = Crashes.Write(kind, exception, fatal, out repeated);
        if (!repeated)
        {
            AppendErrorFile(exception.ToString());
        }

        return path;
    }

    // Las vías de excepción y el filtro nativo, antes que nada; la recuperación de sesiones y la copia en disco del
    // registro esperan a las opciones (Crashes.BeginSession en Main).
    private static void InstallCrashReporting()
    {
        CrashRouting.Install(Crashes, new CrashHooks(), AppendErrorFile, Environment.CommandLine);
        // Las tareas sueltas de los manejadores y las excepciones que atrapan (UiTask).
        UiTask.Reporter = ReportHandlerException;
    }

    /// <summary>
    /// Excepción de una tarea suelta de un manejador o atrapada en él (<see cref="UiTask"/>): informe «recuperado» y, si
    /// <paramref name="notify"/> y no es una repetición de la ráfaga, aviso en la ventana; la app sigue. Desde cualquier hilo.
    /// </summary>
    private static void ReportHandlerException(Exception exception, bool notify)
    {
        if (IgnoreAfterWindowClosed(exception))
        {
            return;
        }

        string? path = ReportException(CrashKind.DispatcherCallback, exception, fatal: false, out bool repeated);
        if (notify && !repeated)
        {
            Instance?.NotifyUnexpectedError(path);
        }
    }

    /// <summary>
    /// Con la ventana cerrada el árbol de XAML está desmontado y tocarlo lanza E_UNEXPECTED: es el final tardío de una tarea
    /// (una descarga que falla, una miniatura), no un fallo de la app. Solo va al registro (modo caos, rondas 1 y 3).
    /// </summary>
    /// <summary>Cierra la sesión del registro y termina el proceso con <see cref="ExitCode"/> sin desmontar la interfaz.</summary>
    internal static void ExitAfterWindowClosed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Crashes.EndSession();
        ChaosRun.Mark("salida sin desmontar XAML");
        Services.Crashes.NativeCrashHandler.TerminateNow(ExitCode);
    }

    internal static bool IgnoreAfterWindowClosed(Exception exception)
    {
        if (!Views.Inspector.DispatcherQueueLater.WindowClosed || exception is not System.Runtime.InteropServices.COMException { HResult: unchecked((int)0x8000FFFF) })
        {
            return false;
        }

        Log.Append("Tras cerrar la ventana: " + exception.Message);
        return true;
    }

    internal static bool OnDispatcherException(Exception exception) =>
        Instance is { } app
            ? app.HandleDispatcherException(exception)
            // Sin ventana todavía, sigue su camino (y la app se cierra), pero con informe.
            : CrashRouting.OnDispatcherException(exception, null, ReportException);

    private static void AppendErrorFile(string? text)
    {
        Log.Append("Error: " + FirstLine(text));
        try
        {
            if (s_errorFolder is not { } folder)
            {
                Console.Error.WriteLine(text);
                return;
            }

            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "rodaje-error.txt"), $"{DateTime.Now:O}\n{text}\n\n");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string FirstLine(string? text)
    {
        string value = text ?? "(sin detalles)";
        int end = value.IndexOfAny(['\r', '\n']);
        return end < 0 ? value : value[..end];
    }

    private static string ReadVersion() =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    private static string? DescribeGpu()
    {
        Rodaje.Media.Gpu.GpuProfile profile = Rodaje.Media.Gpu.GpuProfileReader.Current;
        return profile.Primary is { } gpu
            ? $"{gpu.Name} (controlador {gpu.DriverVersion ?? "?"}, {gpu.DedicatedVideoMemory / (1024 * 1024)} MB de VRAM)"
            : "sin GPU de hardware (WARP o CPU)";
    }
}
