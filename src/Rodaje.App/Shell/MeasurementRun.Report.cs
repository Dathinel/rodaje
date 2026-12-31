namespace Rodaje.App.Shell;

internal sealed partial class MeasurementRun
{
    internal static bool WriteReport(string path, string report)
    {
        try
        {
            File.WriteAllText(path, report, new System.Text.UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"No se pudo escribir el registro de medidas: {ex.Message}");
            return false;
        }
    }
}
