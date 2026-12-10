using System.Diagnostics;

namespace Rodaje.App.Services;

internal static class ExplorerLocation
{
    public static ProcessStartInfo StartInfo(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (full.Contains('"', StringComparison.Ordinal)) throw new ArgumentException("La ruta contiene comillas.", nameof(path));
        if (File.Exists(full) || Directory.Exists(full))
            return new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = false };
        if (Path.GetDirectoryName(full) is { } folder && Directory.Exists(folder))
            return new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false };
        throw new DirectoryNotFoundException($"Ya no se encuentra la carpeta de «{path}».");
    }
}
