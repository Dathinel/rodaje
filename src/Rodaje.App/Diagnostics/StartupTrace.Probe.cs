namespace Rodaje.App.Diagnostics;

internal static partial class StartupTrace
{
    /// <summary>
    /// <c>--arranque</c>: con la interfaz lista (y, si se abrieron archivos, con el primer cuadro del video) escribe las
    /// marcas en el registro y cierra.
    /// </summary>
    public static async Task FinishProbeAsync(Metrics metrics, string? logPath, bool waitForFrame, Func<string?> failure, Action close, Action<int> setExitCode)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while ((!metrics.HasMilestone("interfaz_usable") || (waitForFrame && !metrics.HasMilestone("primer_cuadro")))
            && failure() is null && deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(10);
        }

        // Lo que se difirió al arrancar también cuenta: se espera un momento para que quede su marca.
        await Task.Delay(1500);
        string path = logPath ?? Path.Combine(AppContext.BaseDirectory, "arranque.txt");
        try
        {
            File.WriteAllText(path, metrics.Report(failure() is { } f ? ["error: " + f] : []), new System.Text.UTF8Encoding(false));
            if (failure() is not null || !metrics.HasMilestone("interfaz_usable")
                || (waitForFrame && !metrics.HasMilestone("primer_cuadro")))
            {
                setExitCode(1);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            setExitCode(1);
            Console.Error.WriteLine($"No se pudo escribir el registro de arranque: {ex.Message}");
        }
        finally
        {
            close();
        }
    }
}
