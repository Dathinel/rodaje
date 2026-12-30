using System.IO.Compression;
using System.Security.Cryptography;

namespace Rodaje.Packages;

/// <summary>Un paquete que no se pudo instalar o desinstalar; el mensaje se le puede mostrar a la persona.</summary>
public class PackageInstallException : Exception
{
    public PackageInstallException()
    {
    }

    public PackageInstallException(string message)
        : base(message)
    {
    }

    public PackageInstallException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Qué pasó al instalar.</summary>
public enum InstallOutcome
{
    Installed,
    Updated,
    Reinstalled,
    Downgraded,
}

/// <summary>El paquete ya está instalado y se pidió no reemplazarlo (por ejemplo, porque otra ventana podría estar usándolo).</summary>
public sealed class PackageReplaceBlockedException : PackageInstallException
{
    public PackageReplaceBlockedException()
    {
    }

    public PackageReplaceBlockedException(string message)
        : base(message)
    {
    }

    public PackageReplaceBlockedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PackageReplaceBlockedException(string packageId, string packageName, PackageVersion? installedVersion)
        : base($"Ya está instalado «{packageName}» y ahora no se puede reemplazar.")
    {
        PackageId = packageId;
        PackageName = packageName;
        InstalledVersion = installedVersion;
    }

    public string PackageId { get; } = "";

    public string PackageName { get; } = "";

    public PackageVersion? InstalledVersion { get; }
}

public sealed record InstallResult(InstalledPackage Package, InstallOutcome Outcome, PackageVersion? PreviousVersion, IReadOnlyList<string> Warnings);

/// <summary>Límites contra zips malformados o «bombas» de compresión.</summary>
public sealed record InstallLimits
{
    public int MaxEntries { get; init; } = 20_000;

    /// <summary>Lo que puede ocupar descomprimido (los módulos de IA traen modelos de varios GB).</summary>
    public long MaxTotalBytes { get; init; } = 8L << 30;

    /// <summary>Tasa de compresión máxima de una entrada de más de 1 MB y del paquete entero si pasa de 16 MB.</summary>
    public int MaxCompressionRatio { get; init; } = 200;

    /// <summary>Lo que debe quedar libre en el disco después de instalar.</summary>
    public long FreeSpaceReserve { get; init; } = 256L << 20;

    public static InstallLimits Default { get; } = new();
}

/// <summary>
/// Instala un <c>.paquete</c> (zip con <c>paquete.json</c>) y desinstala paquetes. Nunca escribe fuera de la carpeta del
/// paquete: cada entrada del zip se valida (<see cref="SafePaths"/>) y se comprueba la ruta final. La carpeta definitiva se
/// reemplaza con un cambio de nombre, así un corte deja la versión anterior o la nueva, nunca una mezcla; si el corte llega
/// entre los dos cambios de nombre, <see cref="CleanUpLeftovers"/> devuelve la anterior a su sitio al arrancar.
/// Instalar, desinstalar y limpiar restos toman <see cref="OperationLockPath"/>, un bloqueo entre procesos: así dos
/// programas (o dos ventanas) con la misma carpeta nunca se cruzan, y la limpieza no ve como resto lo que otro está extrayendo.
/// </summary>
public sealed class PackageInstaller(PackageLocations locations, string appId, InstallLimits? limits = null, ReadOptions? readOptions = null)
{
    private const string InstallingPrefix = ".instalando-";
    private const string RemovingPrefix = ".desinstalando-";
    private const string PreviousPrefix = ".anterior-";
    private const int TagLength = 12;

    public const string OperationLockFileName = ".operacion.lock";

    private readonly InstallLimits _limits = limits ?? InstallLimits.Default;

    public PackageLocations Locations { get; } = locations ?? throw new ArgumentNullException(nameof(locations));

    public string AppId { get; } = string.IsNullOrEmpty(appId) ? throw new ArgumentException("Falta el programa.", nameof(appId)) : appId;

    /// <summary>Cuánto se espera a que otro proceso termine su operación antes de rendirse.</summary>
    public TimeSpan BusyTimeout { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Validación de contenido específica de la aplicación, antes del intercambio atómico.</summary>
    public Action<InstalledPackage>? ValidateContent { get; init; }

    /// <summary>Archivo junto a <see cref="PackageLocations.Packages"/> que se abre sin compartir mientras dura una operación.</summary>
    public string OperationLockPath =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Locations.Packages)) ?? Locations.Packages, OperationLockFileName);

    /// <summary>SHA-256 de un archivo en hexadecimal en minúsculas.</summary>
    public static string ComputeSha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Instala o actualiza desde un archivo local.</summary>
    /// <param name="archivePath">El <c>.paquete</c>.</param>
    /// <param name="expectedSha256">Si se da (hexadecimal), el archivo debe tener ese hash; así se instala lo que se descargó.</param>
    /// <param name="allowDowngrade">Permite reemplazar una versión instalada más nueva.</param>
    /// <param name="allowReplace">Si es falso, un paquete ya instalado no se toca (<see cref="PackageReplaceBlockedException"/>).</param>
    /// <param name="cancellationToken">Cancela la extracción.</param>
    /// <param name="beforeCommit">
    /// Se llama con el manifiesto ya validado justo antes de poner la versión nueva en su sitio (por ejemplo, para cerrar
    /// un módulo abierto cuyos archivos se van a reemplazar).
    /// </param>
    /// <exception cref="PackageInstallException">No se pudo instalar; nada cambió.</exception>
    public InstallResult Install(string archivePath, string? expectedSha256 = null, bool allowDowngrade = false, bool allowReplace = true,
        Action<PackageManifest>? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        try
        {
            using FileStream operation = AcquireOperationLock();
            return InstallCore(Path.GetFullPath(archivePath), expectedSha256, allowDowngrade, allowReplace, beforeCommit, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            throw new PackageInstallException("No se pudo instalar: " + ex.Message, ex);
        }
    }

    private InstallResult InstallCore(string archive, string? expectedSha256, bool allowDowngrade, bool allowReplace, Action<PackageManifest>? beforeCommit,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(archive))
        {
            throw new PackageInstallException($"No existe {archive}.");
        }

        if (expectedSha256 is not null)
        {
            string actual = ComputeSha256(archive);
            if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new PackageInstallException($"El archivo no es el esperado: su SHA-256 es {actual}.");
            }
        }

        // Se extrae primero bajo la carpeta de paquetes (mismo volumen, para mover sin copiar) y luego se decide dónde va.
        Directory.CreateDirectory(Locations.Packages);
        string staging = Path.Combine(Locations.Packages, InstallingPrefix + NewTag());
        try
        {
            Extract(archive, staging, cancellationToken);
            PackageIntegrity.Write(staging);
            var package = ValidatePackage(staging, out var manifestWarnings);
            var manifest = package.Manifest;
            if (!OperatingSystem.IsWindows() && manifest.Module is { } module)
            {
                MakeExecutable(staging, module.Entry);
            }

            List<string> warnings = [.. manifestWarnings];
            if (FontBytes(manifest, staging) is var (families, fontBytes) && families > 0)
            {
                warnings.Add(families == 1
                    ? $"Trae una fuente que ocupa {FormatBytes(fontBytes)}."
                    : $"Trae {families} fuentes que ocupan {FormatBytes(fontBytes)}.");
            }

            string root = Locations.InstallRoot(manifest.Kind);
            Directory.CreateDirectory(root);
            string target = Path.Combine(root, manifest.Id);
            string? movedAside = null;
            PackageVersion? previous = null;
            InstallOutcome outcome = InstallOutcome.Installed;
            if (Directory.Exists(target))
            {
                previous = ManifestReader.ReadFile(Path.Combine(target, PackageManifest.FileName), checkFiles: false, options: readOptions).Manifest?.Version;
                if (!allowReplace)
                {
                    throw new PackageReplaceBlockedException(manifest.Id, manifest.Name, previous);
                }

                int order = previous is null ? 1 : manifest.Version.CompareTo(previous);
                if (order < 0 && !allowDowngrade)
                {
                    throw new PackageInstallException($"Ya está instalada la versión {previous}, más nueva que la {manifest.Version}.");
                }

                outcome = order > 0 ? InstallOutcome.Updated : order == 0 ? InstallOutcome.Reinstalled : InstallOutcome.Downgraded;
                movedAside = Path.Combine(root, PreviousPrefix + NewTag() + "-" + manifest.Id);
            }

            beforeCommit?.Invoke(manifest);
            if (movedAside is not null)
            {
                MoveDirectory(target, movedAside);
            }

            try
            {
                Directory.Move(staging, target);
            }
            catch
            {
                if (movedAside is not null)
                {
                    Directory.Move(movedAside, target);
                }

                throw;
            }

            if (movedAside is not null)
            {
                TryDelete(movedAside);
            }

            return new InstallResult(new InstalledPackage(manifest, Path.GetFullPath(target), PackageOrigin.Installed), outcome, previous, warnings);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                TryDelete(staging);
            }
        }
    }

    /// <summary>
    /// Mueve una carpeta reintentando unos instantes: un proceso recién cerrado (un módulo) o un antivirus pueden tener
    /// todavía abierto algún archivo.
    /// </summary>
    private static void MoveDirectory(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (attempt < MoveAttempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(MoveRetryDelay);
            }
        }
    }

    private const int MoveAttempts = 20;

    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>Borra un paquete instalado por la persona. Los incluidos con el programa y los propios no se tocan.</summary>
    /// <exception cref="PackageInstallException">No está instalado o no se pudo borrar.</exception>
    public void Uninstall(string packageId)
    {
        if (!Identifiers.IsValid(packageId) || packageId == PackageLibrary.OwnPackageId)
        {
            throw new PackageInstallException($"«{packageId}» no es un paquete que se pueda desinstalar.");
        }

        using FileStream operation = AcquireOperationLock();

        foreach (string root in new[] { Locations.Packages, Locations.Modules })
        {
            string target = Path.Combine(root, packageId);
            if (!Directory.Exists(target))
            {
                continue;
            }

            string aside = Path.Combine(root, RemovingPrefix + NewTag());
            try
            {
                foreach (string previous in Directory.EnumerateDirectories(root, PreviousPrefix + "*"))
                {
                    string name = Path.GetFileName(previous);
                    int idStart = PreviousPrefix.Length + TagLength + 1;
                    if (name.Length <= idStart || name[idStart - 1] != '-' || name[idStart..] != packageId) continue;
                    string removing = Path.Combine(root, RemovingPrefix + NewTag());
                    MoveDirectory(previous, removing);
                    TryDelete(removing);
                }
                MoveDirectory(target, aside);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new PackageInstallException($"No se pudo desinstalar «{packageId}»: {ex.Message}", ex);
            }

            TryDelete(aside);
            return;
        }

        throw new PackageInstallException($"«{packageId}» no está instalado.");
    }

    /// <summary>
    /// Restaura respaldos que superen la misma validación que una instalación. Descarta extracciones sin su archivo
    /// original y verificación de procedencia, restos inválidos o redundantes y lo que se estaba desinstalando.
    /// Solo debe llamarse al arrancar, cuando no hay ninguna instalación en curso.
    /// </summary>
    /// <returns>Cuántos restos se resolvieron.</returns>
    /// <exception cref="PackageInstallException">Otro proceso tiene una operación en curso.</exception>
    public int CleanUpLeftovers(Action<string>? warning = null)
    {
        using FileStream operation = AcquireOperationLock();
        int resolved = 0;
        foreach (string root in new[] { Locations.Packages, Locations.Modules })
        {
            List<string> directories;
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                directories = [.. Directory.EnumerateDirectories(root)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // Primero las versiones anteriores: restaurar una puede apartar una nueva incompleta como «desinstalando».
            foreach (string directory in directories.Where(d => Path.GetFileName(d).StartsWith(PreviousPrefix, StringComparison.Ordinal)))
            {
                if (ResolvePrevious(root, directory, warning))
                {
                    resolved++;
                }
            }

            foreach (string directory in directories)
            {
                string name = Path.GetFileName(directory);
                if (name.StartsWith(InstallingPrefix, StringComparison.Ordinal)
                    ? DiscardLeftover(directory, "no se conserva el archivo original ni su verificación; vuelve a instalar el paquete", warning)
                    : name.StartsWith(RemovingPrefix, StringComparison.Ordinal) && TryDelete(directory))
                {
                    resolved++;
                }
            }
        }

        return resolved;
    }

    /// <summary>Solo restaura ante un destino ausente o comprobado inválido; un error de lectura conserva ambas copias.</summary>
    private bool ResolvePrevious(string root, string aside, Action<string>? warning)
    {
        string name = Path.GetFileName(aside);
        int idStart = PreviousPrefix.Length + TagLength + 1;
        string id = name.Length > idStart && name[idStart - 1] == '-' ? name[idStart..] : "";
        if (!Identifiers.IsValid(id))
        {
            return DiscardLeftover(aside, "el nombre del respaldo no identifica un paquete válido", warning);
        }

        string target = Path.Combine(root, id);
        var previous = ReadRecoverable(aside, out string? error, out bool unreadable);
        if (unreadable)
        {
            warning?.Invoke($"Se conservan destino y respaldo de «{id}»: no se pudo leer el respaldo: {error}.");
            return false;
        }
        if (previous is null)
            return DiscardLeftover(aside, error!, warning);
        if (previous.Id != id || !string.Equals(Path.GetFullPath(root), Path.GetFullPath(Locations.InstallRoot(previous.Manifest.Kind)), StringComparison.OrdinalIgnoreCase))
            return DiscardLeftover(aside, "el manifiesto no corresponde al id o tipo del respaldo", warning);
        var current = ReadRecoverable(target, out error, out unreadable, id);
        if (unreadable)
        {
            warning?.Invoke($"Se conservan destino y respaldo de «{id}»: no se pudo leer el destino: {error}.");
            return false;
        }
        if (current is not null)
        {
            return TryDelete(aside);
        }

        return RestoreLeftover(aside, target);
    }

    private static bool DiscardLeftover(string directory, string reason, Action<string>? warning)
    {
        bool deleted = TryDelete(directory);
        warning?.Invoke($"{(deleted ? "Se descartó" : "No se pudo descartar")} «{Path.GetFileName(directory)}»: {reason}.");
        return deleted;
    }

    private static bool RestoreLeftover(string aside, string target)
    {
        try
        {
            string root = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(root);
            if (Directory.Exists(target))
            {
                string broken = Path.Combine(root, RemovingPrefix + NewTag());
                Directory.Move(target, broken);
                TryDelete(broken);
            }

            Directory.Move(aside, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Lee manifiesto y contenido enteros antes de decidir qué copia conservar.</summary>
    private InstalledPackage? ReadRecoverable(string directory, out string? error, out bool unreadable, string? id = null)
    {
        error = null;
        unreadable = false;

        try
        {
            _ = File.GetAttributes(directory);
            var package = ValidatePackage(directory, out _);
            return id is null || package.Id == id ? package : null;
        }
        catch (Exception ex) when (ex is PackageInstallException or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            error = ex.Message;
            for (Exception? cause = ex; cause is not null; cause = cause.InnerException)
            {
                if (cause is UnauthorizedAccessException or System.Security.SecurityException
                    || cause is IOException and not (FileNotFoundException or DirectoryNotFoundException)) unreadable = true;
            }
            return null;
        }
    }

    private InstalledPackage ValidatePackage(string directory, out IReadOnlyList<string> warnings)
    {
        ValidateTree(directory);
        var read = ManifestReader.ReadFileForRecovery(Path.Combine(directory, PackageManifest.FileName), readOptions);
        if (read.Manifest is not { } manifest)
            throw new PackageInstallException("El paquete no es válido: " + string.Join(" ", read.Errors));
        if (!manifest.WorksIn(AppId))
            throw new PackageInstallException($"«{manifest.Name}» funciona en {string.Join(", ", manifest.Apps)}, no en este programa.");
        if (!manifest.RunsOn(PackageManifest.ThisPlatform))
            throw new PackageInstallException($"«{manifest.Name}» es para {manifest.Platform} y este equipo es {PackageManifest.ThisPlatform}: baja el de tu sistema.");
        if (manifest.Id == PackageLibrary.OwnPackageId)
            throw new PackageInstallException($"El id «{PackageLibrary.OwnPackageId}» está reservado para los elementos propios.");
        string otherRoot = manifest.Kind == PackageKind.Module ? Locations.Packages : Locations.Modules;
        if (Directory.Exists(Path.Combine(otherRoot, manifest.Id)))
            throw new PackageInstallException($"Ya hay instalado otro complemento con el id «{manifest.Id}» de distinto tipo; desinstálalo primero.");
        var package = new InstalledPackage(manifest, directory, PackageOrigin.Installed);
        ValidateContent?.Invoke(package);
        warnings = read.Warnings;
        return package;
    }

    private void ValidateTree(string directory)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        while (pending.TryPop(out string? folder))
        {
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new PackageInstallException("El paquete contiene un enlace.");
            foreach (string path in Directory.EnumerateFileSystemEntries(folder))
            {
                string relative = Path.GetRelativePath(directory, path);
                if (!SafePaths.TryNormalizeRelative(relative, out string? normalized) || !SafePaths.IsInside(path, directory))
                    throw new PackageInstallException($"El paquete tiene una ruta no permitida: «{relative}».");
                if (!seen.Add(normalized))
                    throw new PackageInstallException($"El paquete repite el archivo «{relative}».");
                if (seen.Count > _limits.MaxEntries)
                    throw new PackageInstallException($"El paquete tiene más de {_limits.MaxEntries} archivos.");
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new PackageInstallException("El paquete contiene un enlace.");
                if ((attributes & FileAttributes.Directory) != 0)
                    pending.Push(path);
                else
                {
                    long bytes = new FileInfo(path).Length;
                    if (bytes > _limits.MaxTotalBytes - total)
                        throw new PackageInstallException($"El paquete descomprimido ocupa más de {FormatBytes(_limits.MaxTotalBytes)}.");
                    total += bytes;
                }
            }
        }
    }

    /// <summary>Abre el archivo de bloqueo sin compartir; si lo tiene otro proceso, reintenta hasta <see cref="BusyTimeout"/>.</summary>
    /// <exception cref="PackageInstallException">Otro proceso no terminó a tiempo.</exception>
    private FileStream AcquireOperationLock()
    {
        string path = OperationLockPath;
        long deadline = Environment.TickCount64 + (long)BusyTimeout.TotalMilliseconds;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                const int SharingViolation = 32, LockViolation = 33;
                if ((ex.HResult & 0xFFFF) is not (SharingViolation or LockViolation))
                {
                    throw new PackageInstallException("No se pudo empezar: " + ex.Message, ex);
                }

                if (Environment.TickCount64 >= deadline)
                {
                    throw new PackageInstallException("Otra ventana de Rodaje u otro programa está instalando o desinstalando complementos; prueba de nuevo cuando termine.", ex);
                }

                Thread.Sleep(50);
            }
        }
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..TagLength];

    /// <summary>
    /// En Linux y macOS el zip no siempre trae el bit de ejecución (un paquete armado en Windows no lo lleva): el ejecutable
    /// del módulo queda 0755. Nada más cambia de permisos.
    /// </summary>
    internal static void MakeExecutable(string packageDirectory, string entry)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        if (!SafePaths.TryNormalizeRelative(entry, out string? relative))
        {
            return;
        }

        string path = Path.GetFullPath(Path.Combine(packageDirectory, relative));
        if (SafePaths.IsInside(path, packageDirectory) && File.Exists(path) && new FileInfo(path).LinkTarget is null)
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private void Extract(string archive, string destination, CancellationToken cancellationToken)
    {
        using ZipArchive zip = ZipFile.OpenRead(archive);
        CheckTotals(zip, new FileInfo(archive).Length, destination);

        string prefix = CommonWrapperFolder(zip);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();
        Directory.CreateDirectory(destination);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = entry.FullName;
            if (prefix.Length > 0)
            {
                name = name[prefix.Length..];
                if (name.Length == 0)
                {
                    continue;
                }
            }

            bool isDirectory = name.EndsWith('/') || name.EndsWith('\\');
            string trimmed = isDirectory ? name.TrimEnd('/', '\\') : name;
            if (!SafePaths.TryNormalizeRelative(trimmed, out string? relative))
            {
                throw new PackageInstallException($"El paquete tiene una ruta no permitida: «{entry.FullName}».");
            }

            string path = Path.GetFullPath(Path.Combine(destination, relative));
            if (!SafePaths.IsInside(path, destination))
            {
                throw new PackageInstallException($"El paquete intenta escribir fuera de su carpeta: «{entry.FullName}».");
            }

            if (!seen.Add(relative))
            {
                throw new PackageInstallException($"El paquete repite el archivo «{relative}».");
            }

            if (isDirectory)
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using Stream source = entry.Open();
            using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyLimited(source, target, entry.Length, entry.Crc32, cancellationToken);
            written.Add(path);
        }

        // Al disco antes del cambio de nombre, para que un apagón no deje la carpeta nueva con archivos vacíos. En paralelo:
        // de a uno, cada vaciado espera al disco y un paquete de miles de archivos tardaría minutos.
        try
        {
            Parallel.ForEach(written, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 16 }, file =>
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None);
                stream.Flush(flushToDisk: true);
            });
        }
        catch (AggregateException ex)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
        }
    }

    /// <summary>
    /// Antes de escribir nada: número de entradas, tamaño descomprimido declarado, tasa de compresión de cada entrada y del
    /// conjunto (muchas entradas chicas muy comprimidas esquivan la de cada una) y espacio libre. <see cref="CopyLimited"/> asegura que
    /// ninguna entrada pase de lo que declara.
    /// </summary>
    private void CheckTotals(ZipArchive zip, long archiveBytes, string destination)
    {
        if (zip.Entries.Count > _limits.MaxEntries)
        {
            throw new PackageInstallException($"El paquete tiene más de {_limits.MaxEntries} archivos.");
        }

        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.Length < 0 || entry.Length > _limits.MaxTotalBytes - total)
            {
                throw new PackageInstallException($"El paquete descomprimido ocupa más de {FormatBytes(_limits.MaxTotalBytes)}.");
            }

            if (entry.Length > (1 << 20) && entry.CompressedLength > 0 && entry.Length / entry.CompressedLength > _limits.MaxCompressionRatio)
            {
                throw new PackageInstallException($"«{entry.FullName}» está comprimido de forma sospechosa.");
            }

            total += entry.Length;
        }

        if (total > 16L << 20 && total / Math.Max(archiveBytes, 1) > _limits.MaxCompressionRatio)
        {
            throw new PackageInstallException($"El paquete está comprimido de forma sospechosa: {FormatBytes(archiveBytes)} que ocupan {FormatBytes(total)}.");
        }

        long? free = FreeSpace(destination);
        if (free < total + _limits.FreeSpaceReserve)
        {
            throw new PackageInstallException($"No hay espacio en el disco: el paquete necesita {FormatBytes(total)} y quedan {FormatBytes(free.Value)} libres.");
        }
    }

    /// <summary>Espacio libre en la unidad de <paramref name="path"/>, o <c>null</c> si no se puede saber (por ejemplo, en una ruta de red).</summary>
    private static long? FreeSpace(string path)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Cuántas familias tipográficas trae el paquete y cuánto ocupan sus archivos (ya validados por el lector).</summary>
    private static (int Families, long Bytes) FontBytes(PackageManifest manifest, string directory)
    {
        int families = 0;
        long bytes = 0;
        foreach (PackageItem item in manifest.Items.Where(i => i.Kind == ItemKind.Font))
        {
            families++;
            foreach (string relative in item.Files ?? [])
            {
                if (SafePaths.TryNormalizeRelative(relative, out string? normalized))
                {
                    bytes += new FileInfo(Path.Combine(directory, normalized)).Length;
                }
            }
        }

        return (families, bytes);
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.#} MB",
        _ => $"{Math.Max(bytes, 0) / 1024.0:0.#} KB",
    };

    /// <summary>Las releases de GitHub suelen envolver todo en una carpeta: si el manifiesto está ahí y no en la raíz, se quita.</summary>
    private static string CommonWrapperFolder(ZipArchive zip)
    {
        if (zip.Entries.Any(e => string.Equals(e.FullName, PackageManifest.FileName, StringComparison.OrdinalIgnoreCase)))
        {
            return "";
        }

        string? first = null;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            int slash = entry.FullName.IndexOfAny(['/', '\\']);
            if (slash <= 0)
            {
                return "";
            }

            string folder = entry.FullName[..(slash + 1)];
            if (first is null)
            {
                first = folder;
            }
            else if (!string.Equals(first, folder, StringComparison.Ordinal))
            {
                return "";
            }
        }

        return first is not null && zip.Entries.Any(e => string.Equals(e.FullName, first + PackageManifest.FileName, StringComparison.OrdinalIgnoreCase))
            ? first
            : "";
    }

    /// <summary>
    /// Copia sin pasar del tamaño declarado (un zip que miente sobre el tamaño no llena el disco) y exige que lo copiado sea
    /// lo que el zip dice: mismo tamaño y mismo CRC. El lector de .NET no lo comprueba, y según la versión corta en silencio
    /// la entrada al tamaño declarado.
    /// </summary>
    private static void CopyLimited(Stream source, Stream target, long declared, uint declaredCrc, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[81920];
        long copied = 0;
        uint crc = uint.MaxValue;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            copied += read;
            if (copied > declared)
            {
                throw new PackageInstallException("Una entrada del paquete es más grande de lo que declara.");
            }

            for (int i = 0; i < read; i++)
            {
                crc = s_crcTable[(byte)(crc ^ buffer[i])] ^ (crc >> 8);
            }

            target.Write(buffer, 0, read);
        }

        if (copied != declared || ~crc != declaredCrc)
        {
            throw new PackageInstallException("Una entrada del paquete no coincide con lo que declara.");
        }
    }

    // CRC-32 del zip (polinomio 0xEDB88320); a mano para no sumar una dependencia por quince líneas.
    private static readonly uint[] s_crcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static bool TryDelete(string directory)
    {
        try
        {
            DeleteTree(new DirectoryInfo(directory));
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// <c>Directory.Delete</c> recursivo se rinde ante un archivo de solo lectura o una unión dentro de la carpeta, y el resto
    /// (<c>.anterior-*</c>, <c>.desinstalando-*</c>) quedaba para siempre. Aquí el atributo se quita y un enlace se borra
    /// sin entrar en su destino.
    /// </summary>
    private static void DeleteTree(DirectoryInfo directory)
    {
        if ((directory.Attributes & FileAttributes.ReparsePoint) == 0)
        {
            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo child)
                {
                    DeleteTree(child);
                }
                else
                {
                    Delete(entry);
                }
            }
        }

        Delete(directory);

        static void Delete(FileSystemInfo entry)
        {
            if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }

            entry.Delete();
        }
    }
}
