namespace Rodaje.App.Views.Export;

/// <summary>Una lectura por raíz elegida; fuera del hilo de interfaz y sin sondear rutas de red.</summary>
internal sealed class ExportDiskSpace(Func<string, long?>? read = null)
{
    private string? _root;
    private long? _free;
    private int _version;
    private long _readAt;

    public async Task<bool> UpdateAsync(string path)
    {
        string? root = RootOf(path);
        // El espacio libre cambia (otras exportaciones, archivos borrados): la lectura caduca a los 5 s.
        if (string.Equals(root, _root, StringComparison.OrdinalIgnoreCase) && (root is null || Environment.TickCount64 - _readAt < 5000)) return false;
        _root = root;
        _readAt = Environment.TickCount64;
        _free = null;
        int version = ++_version;
        long? free = null;
        try
        {
            if (root is not null) free = await Task.Run(() => (read ?? ReadFree)(root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // Una unidad no disponible no impide exportar: la comprobación definitiva sigue en el trabajo.
        }

        if (version != _version) return false;
        _free = free;
        return true;
    }

    public string? Warning(string path, long estimatedBytes) =>
        string.Equals(RootOf(path), _root, StringComparison.OrdinalIgnoreCase) && _free is { } free && estimatedBytes > free
            ? $"En {_root!.TrimEnd(Path.DirectorySeparatorChar)} quedan {ExportText.Bytes(free)} libres: puede no caber. Elige otra carpeta o un preajuste más ligero."
            : null;

    private static string? RootOf(string path)
    {
        try
        {
            return Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) ? Path.GetPathRoot(path) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static long? ReadFree(string root)
    {
        var drive = new DriveInfo(root);
        return drive.DriveType != DriveType.Network && drive.IsReady ? drive.AvailableFreeSpace : null;
    }
}
