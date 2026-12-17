using System.Buffers;
using System.Globalization;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Services.Versions;

internal sealed record ProjectVersion(string Path, string Name, DateTimeOffset Created)
{
    public string Label => string.Create(CultureInfo.InvariantCulture, $"{Name}  ·  {Created.ToLocalTime():dd/MM/yyyy HH:mm:ss.fff}");
}

/// <summary>Copias con nombre junto al proyecto. Son proyectos normales, independientes del historial de autoguardado.</summary>
internal sealed class ProjectVersions
{
    internal const int MaxNameLength = 64;
    private const string Stamp = "yyyyMMdd-HHmmssfff";
    private static readonly SearchValues<char> Reserved = SearchValues.Create("/\\:*?\"<>|");
    private readonly string _directory;
    private readonly string _stem;
    private readonly TimeProvider _clock;

    internal ProjectVersions(string projectPath, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        string full = Path.GetFullPath(projectPath);
        _directory = Path.GetDirectoryName(full) ?? throw new ArgumentException("Falta la carpeta del proyecto.", nameof(projectPath));
        _stem = Path.GetFileNameWithoutExtension(full);
        Folder = Path.Combine(_directory, _stem + ".versiones");
        _clock = clock ?? TimeProvider.System;
    }

    internal string Folder { get; }

    internal static bool IsValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength && !name.TrimEnd().EndsWith('.')
        && !name.AsSpan().ContainsAny(Reserved)
        && !name.Any(char.IsControl);

    internal List<ProjectVersion> List()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }

        CheckFolder();
        var versions = new List<ProjectVersion>();
        foreach (string path in Directory.EnumerateFiles(Folder, "*" + ProjectSerializer.FileExtension,
            new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            if (stem.Length <= Stamp.Length + 1 || stem[Stamp.Length] != ' '
                || !DateTimeOffset.TryParseExact(stem.AsSpan(0, Stamp.Length), Stamp, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset created))
            {
                continue;
            }

            versions.Add(new ProjectVersion(path, stem[(Stamp.Length + 1)..], created));
        }

        versions.Sort((a, b) => string.CompareOrdinal(b.Path, a.Path));
        return versions;
    }

    // El llamador captura el estado en el hilo del editor. La preparación y la escritura pueden hacerse en el fondo.
    internal ProjectVersion Save(Project snapshot, string name)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsValidName(name))
        {
            throw new ArgumentException("Escribe un nombre breve sin barras ni caracteres reservados.", nameof(name));
        }

        Directory.CreateDirectory(Folder);
        CheckFolder();
        DateTimeOffset now = DateTimeOffset.FromUnixTimeMilliseconds(_clock.GetUtcNow().ToUnixTimeMilliseconds());
        string prefix = now.ToString(Stamp, CultureInfo.InvariantCulture) + " ";
        Project copy = ProjectFilePaths.ForSaving(snapshot, Folder, _directory);
        string saved = WriteNew(copy, Folder, prefix + name.Trim());
        return new ProjectVersion(saved, Path.GetFileNameWithoutExtension(saved)[prefix.Length..], now);
    }

    internal Project Load(ProjectVersion version)
    {
        CheckFolder();
        string path = Path.GetFullPath(version.Path);
        if (Path.GetDirectoryName(path) != Folder || !ProjectPaths.IsProjectFile(path)
            || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("La versión no está en la carpeta del montaje.");
        }

        Project project = ProjectSerializer.Load(path);
        ProjectFilePaths.MakeAbsolute(project, Folder);
        return project;
    }

    internal string RestoreCopy(ProjectVersion version)
    {
        Project restored = ProjectFilePaths.ForSaving(Load(version), _directory, Folder);
        // El nombre sale del archivo de la versión. La ruta y el directorio de destino no los elige su contenido.
        string stem = Path.GetFileNameWithoutExtension(version.Path);
        string label = stem[(stem.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        return WriteNew(restored, _directory, $"{_stem} ({label})");
    }

    private void CheckFolder()
    {
        if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("La carpeta de versiones debe estar junto al proyecto, sin enlaces a otra carpeta.");
        }
    }

    private static string WriteNew(Project project, string directory, string stem)
    {
        // Guardar valida la ida y vuelta. Publicamos el resultado sin reemplazar ni siquiera si otra ventana
        // acaba de elegir el mismo nombre mientras se escribía la copia.
        string pending = Path.Combine(directory, $".rodaje-{Guid.NewGuid():N}.pendiente");
        ProjectSerializer.Save(project, pending);
        try
        {
            for (int index = 1; ; index++)
            {
                string suffix = index == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $" ({index})");
                string path = Path.Combine(directory, stem + suffix + ProjectSerializer.FileExtension);
                try
                {
                    File.Move(pending, path, overwrite: false);
                    return path;
                }
                catch (IOException) when (index < 1000 && Path.Exists(path))
                {
                    // La copia anterior se conserva intacta. Probar con un sufijo libre.
                }
            }
        }
        catch
        {
            File.Delete(pending);
            throw;
        }
    }
}
