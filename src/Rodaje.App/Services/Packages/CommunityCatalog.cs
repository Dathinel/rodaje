using System.Text;
using Rodaje.App.Services.Shortcuts;
using Rodaje.Packages;
using Rodaje.Packages.Content;

namespace Rodaje.App.Services.Packages;

internal sealed record CommunityState(string Label, string? Action);

internal sealed record CommunityPackage(string Path, string Sha256, long Bytes, PackageManifest Manifest, IReadOnlyList<CommunitySample> Samples)
{
    private readonly string _search = KeyNames.Fold($"{Manifest.Name} {Manifest.Id} {Manifest.Author} {Manifest.License} {Manifest.Version} {Manifest.Description} " +
        string.Join(' ', Samples.Select(item => $"{item.Title} {item.Detail}")));

    public bool Matches(string[] words) => words.All(word => _search.Contains(word, StringComparison.Ordinal));

    public bool BundledPreview { get; init; }

    public CommunityState State(PackageScan scan)
    {
        if (!Manifest.WorksIn(PackageService.AppId)) return new("Incompatible con Rodaje", null);
        if (!Manifest.RunsOn(PackageManifest.ThisPlatform)) return new($"Requiere {Manifest.Platform}", null);
        if (BundledPreview) return new($"Compatible · Incluido {Manifest.Version}", null);
        if (scan.Find(Manifest.Id) is not { } installed) return new("Compatible · Sin instalar", "Instalar");
        if (installed.Origin != PackageOrigin.Installed || installed.Manifest.Kind != PackageKind.Content)
            return new("Identificador reservado en este equipo", null);
        if (installed.Manifest.Author != Manifest.Author)
            return new("El paquete instalado declara otro autor", null);
        int order = Manifest.Version.CompareTo(installed.Manifest.Version);
        return new($"Compatible · Instalado {installed.Manifest.Version}", order > 0 ? "Actualizar" : null);
    }
}

internal sealed record CommunityScan(IReadOnlyList<CommunityPackage> Packages, IReadOnlyList<string> Problems);

/// <summary>Fuente elegida explícitamente. El archivo recordado es solo una ruta, nunca un catálogo de confianza.</summary>
internal sealed class CommunityCatalog
{
    public const int MaxPackages = 100;
    public const long MaxScanBytes = 512L << 20;
    public const long MaxExpandedBytes = 1L << 30;
    private readonly string _preference;
    private readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase) { PackageLibrary.OwnPackageId };
    private readonly HashSet<string> _officialNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InstalledPackage> _previews = new(StringComparer.Ordinal);

    public CommunityCatalog(PackageService service)
    {
        _preference = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(service.Locations.Packages))!, "comunidad.txt");
        foreach (CatalogEntry entry in PackageService.LoadBundledCatalog().Entries.Concat(service.Catalog.Entries))
        {
            _reserved.Add(entry.Id);
            _officialNames.Add(KeyNames.Fold(entry.Name));
        }

        _reserved.UnionWith(PackageService.RenamedModules.Keys);
        _reserved.UnionWith(PackageService.RenamedModules.Values);
        // Solo durante la consulta se pueden comparar muestras incluidas que no pertenezcan al catálogo oficial.
        foreach (InstalledPackage package in service.Installed.Packages)
        {
            if (package is { Origin: PackageOrigin.Bundled, Manifest.Kind: PackageKind.Content, Manifest.DeclaresModuleEntry: false }
                && !_reserved.Contains(package.Id) && !_officialNames.Contains(KeyNames.Fold(package.Manifest.Name)))
                _previews.Add(package.Id, package);
        }

        _reserved.UnionWith(service.Installed.Packages.Where(p => p.Origin != PackageOrigin.Installed).Select(p => p.Id));
    }

    public string? RememberedFolder()
    {
        if (!File.Exists(_preference)) return null;
        using var stream = new FileStream(_preference, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > 16 * 1024) throw new PackageInstallException("Ruta de la comunidad demasiado larga.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        string path = SafeText.DecodeStrict(bytes);
        if (!Path.IsPathFullyQualified(path) || path.Any(char.IsControl)) throw new PackageInstallException("Vuelve a elegir la carpeta de la comunidad.");
        return path;
    }

    public void Remember(string? folder)
    {
        if (folder is null)
        {
            if (File.Exists(_preference)) File.Delete(_preference);
            return;
        }

        string path = Path.GetFullPath(folder);
        if (path.Any(char.IsControl) || Encoding.UTF8.GetByteCount(path) > 16 * 1024)
            throw new PackageInstallException("No se puede recordar la ruta de esa carpeta.");
        AppDataPaths.WriteAllTextAtomic(_preference, path);
    }

    public CommunityScan Scan(string folder, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var packages = new List<CommunityPackage>();
        var problems = new List<string>();
        long remaining = MaxScanBytes;
        long expanded = MaxExpandedBytes;
        void Reserve(long size)
        {
            expanded -= size;
            if (expanded < 0) throw new PackageInstallException("La consulta supera 1 GiB descomprimido. Divide la carpeta.");
        }
        int count = 0;
        foreach (string path in Directory.EnumerateFiles(Path.GetFullPath(folder), "*" + PackageManifest.FileExtension,
            new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0, IgnoreInaccessible = false }))
        {
            token.ThrowIfCancellationRequested();
            if (++count > MaxPackages)
            {
                problems.Add($"Se consultaron los primeros {MaxPackages} archivos .paquete. Divide la carpeta para consultar el resto.");
                break;
            }

            try
            {
                long length = new FileInfo(path).Length;
                if (length > CommunityArchive.MaxBytes) throw new PackageInstallException($"Supera {CommunityArchive.MaxBytes >> 20} MiB.");
                if (length > remaining)
                {
                    problems.Add($"Se alcanzó el límite de {MaxScanBytes >> 20} MiB por consulta. Divide la carpeta para consultar el resto.");
                    break;
                }

                remaining -= length;
                CommunityPackage package = CommunityArchive.Inspect(path, Reserve, _previews, token);
                if (!package.BundledPreview) VerifyIdentity(package.Manifest);
                packages.Add(package);
            }
            catch (Exception ex) when (ex is PackageInstallException or PackageContentException or InvalidDataException or IOException
                or UnauthorizedAccessException or ArgumentException or NotSupportedException or FormatException or OverflowException or System.Text.Json.JsonException)
            {
                problems.Add($"{SafeText.Clean(Path.GetFileName(path))} · {SafeText.Truncate(SafeText.Clean(ex.Message), 260)}");
                if (expanded < 0) break;
            }
        }

        return new CommunityScan([.. packages.OrderBy(p => p.Manifest.Name, SpanishText.Comparer).ThenByDescending(p => p.Manifest.Version)], problems);
    }

    public CommunityPackage Inspect(string path, CancellationToken token = default)
    {
        CommunityPackage package = CommunityArchive.Inspect(Path.GetFullPath(path), null, null, token);
        VerifyIdentity(package.Manifest);
        return package;
    }

    private void VerifyIdentity(PackageManifest manifest)
    {
        if (manifest.Kind != PackageKind.Content || manifest.DeclaresModuleEntry || manifest.Module is not null)
            throw new PackageInstallException("Solo se admiten paquetes de contenido sin módulos.");
        if (_reserved.Contains(manifest.Id) || _officialNames.Contains(KeyNames.Fold(manifest.Name)))
            throw new PackageInstallException("Ese identificador o nombre corresponde a contenido reservado u oficial.");
    }

    /// <summary>Se llama dentro de la exclusión del servicio. El instalador comprueba el hash y el manifiesto otra vez.</summary>
    public static InstallResult Install(PackageService service, CommunityPackage package, CancellationToken token)
    {
        if (package.BundledPreview) throw new PackageInstallException("El paquete incluido solo admite vista previa.");
        var catalog = new CommunityCatalog(service);
        return catalog.WithSnapshot(package, (snapshot, current, _) =>
        {
            CommunityState state = current.State(service.Installed);
            if (state.Action is null) throw new PackageInstallException(state.Label);
            if (service.Locations.Bundled.Any(root => Directory.Exists(Path.Combine(root, current.Manifest.Id))))
                throw new PackageInstallException("Ese identificador ya está incluido con Rodaje.");
            bool replacing = service.Installed.Find(current.Manifest.Id) is not null;
            if (replacing && service.ActiveInstances() > 1) throw new PackageInstallException(PackageService.OtherInstancesMessage);
            var installer = new PackageInstaller(service.Locations, PackageService.AppId, CommunityArchive.Limits);
            return installer.Install(snapshot, current.Sha256, allowReplace: replacing, cancellationToken: token, beforeCommit: manifest =>
            {
                catalog.VerifyIdentity(manifest);
                if (manifest.Id != current.Manifest.Id || manifest.Version != current.Manifest.Version)
                    throw new PackageInstallException("El manifiesto cambió. Actualiza la carpeta.");
                if (!replacing) return;
                if (service.ActiveInstances() > 1) throw new PackageInstallException(PackageService.OtherInstancesMessage);
                string installed = Path.Combine(service.Locations.Packages, manifest.Id, PackageManifest.FileName);
                PackageManifest? previous = ManifestReader.ReadFile(installed, checkFiles: false).Manifest;
                if (previous?.Id != manifest.Id || previous.Author != manifest.Author || previous.Version != service.Installed.Find(manifest.Id)?.Manifest.Version)
                    throw new PackageInstallException("La versión instalada cambió. Recarga los archivos locales.");
            });
        }, token);
    }

    /// <summary>Verifica la copia en privado, incluso CRC y límites de extracción. En destino solo se publica con nombre libre.</summary>
    public string Share(CommunityPackage package, string folder, CancellationToken token = default)
    {
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (target.Equals(Path.GetDirectoryName(package.Path), StringComparison.OrdinalIgnoreCase))
            throw new PackageInstallException("Elige una carpeta distinta de la del original.");
        return WithSnapshot(package, (snapshot, current, scratch) =>
        {
            string name = $"{current.Manifest.Id}-{current.Manifest.Version}{PackageManifest.FileExtension}";
            if (!SafePaths.TryNormalizeRelative(name, out _)) throw new PackageInstallException("Nombre de archivo no válido.");
            string destination = Path.Combine(target, name);
            if (File.Exists(destination)) throw new PackageInstallException($"Ya existe «{name}». Cambia la versión o elige otra carpeta.");
            var validator = new PackageInstaller(PackageLocations.Under(scratch), PackageService.AppId, CommunityArchive.Limits);
            validator.Install(snapshot, current.Sha256, beforeCommit: VerifyIdentity, cancellationToken: token);
            string temporary = Path.Combine(target, $".comunidad-{Guid.NewGuid():N}.tmp");
            try
            {
                CopyChecked(snapshot, temporary, current.Sha256, token);
                token.ThrowIfCancellationRequested();
                File.Move(temporary, destination, overwrite: false);
                return destination;
            }
            finally
            {
                File.Delete(temporary);
            }
        }, token);
    }

    private T WithSnapshot<T>(CommunityPackage package, Func<string, CommunityPackage, string, T> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DirectoryInfo scratch = Directory.CreateTempSubdirectory("Rodaje-comunidad-");
        try
        {
            string snapshot = Path.Combine(scratch.FullName, "contenido.paquete");
            CopyChecked(package.Path, snapshot, package.Sha256, token);
            CommunityPackage current = Inspect(snapshot, token);
            if (current.Sha256 != package.Sha256 || current.Manifest.Id != package.Manifest.Id || current.Manifest.Version != package.Manifest.Version)
                throw new PackageInstallException("El archivo cambió. Actualiza la carpeta y vuelve a revisar la ficha.");
            return action(snapshot, current, scratch.FullName);
        }
        finally
        {
            // Un antivirus puede mantener abierto el temporal. No ocultar el resultado de una instalación ya confirmada.
            try { scratch.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void CopyChecked(string path, string destination, string expected, CancellationToken token)
    {
        using FileStream input = CommunityArchive.Open(path);
        using var copy = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        if (CommunityArchive.Fingerprint(input, token, copy) != expected)
            throw new PackageInstallException("Cambió el SHA-256 desde la consulta. Actualiza la carpeta y revisa la ficha.");
        copy.Flush(flushToDisk: true);
    }
}
