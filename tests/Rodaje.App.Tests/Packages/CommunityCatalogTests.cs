using System.IO.Compression;
using System.Runtime.CompilerServices;
using Rodaje.App.Services.Packages;
using Rodaje.App.Tests.Support;
using Rodaje.Packages;
using Rodaje.Packages.Content;

namespace Rodaje.App.Tests.Packages;

public sealed class CommunityCatalogTests
{
    private static PackageService Service(TempDirectory temp) =>
        new(PackageLocations.Under(temp.File("perfil")), PackageService.LoadBundledCatalog());

    private static string Make(string folder, string id = "equipo.set", string name = "Guías del set", string version = "1.0.0",
        string author = "Ana María", string app = "rodaje")
    {
        string path = Path.Combine(folder, $"{id}-{version}.paquete");
        var package = new SingleItemPackage(id, PackageVersion.Parse(version), name, author, "CC0-1.0", app,
            "movil", ItemKind.SafeZones, "Móvil vertical", "guias/movil.json");
        var zones = new SafeZonePreset("movil", "Móvil vertical", 9, 16, [new SafeZone("Área", SafeZoneKind.Safe, .1, .1, .8, .8)], false);
        File.WriteAllBytes(path, PackageWriter.Write(package, ContentReaders.WriteSafeZones(zones)));
        return path;
    }

    private static string Examples(TempDirectory temp, [CallerFilePath] string here = "")
    {
        if (Environment.GetEnvironmentVariable("RODAJE_PAQUETES_PLANO") is { Length: > 0 } existing) return existing;
        string examples = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "ejemplos", "complementos");
        foreach (string id in new[] { "plano-encuadres", "plano-lectura", "plano-revision", "plano-sonidos" })
            ZipFile.CreateFromDirectory(Path.Combine(examples, id), temp.File($"{id}-1.0.0.paquete"));
        return temp.Path;
    }

    private static string VerticalDirectory([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "ejemplos", "complementos", "corte-vertical");

    [Fact]
    public async Task Corte_vertical_installs_four_text_styles_and_two_composition_guides_from_the_preview()
    {
        using var temp = new TempDirectory();
        string source = VerticalDirectory();
        using (var zip = ZipFile.Open(temp.File("corte-vertical-1.0.0.paquete"), ZipArchiveMode.Create))
        {
            foreach (string entry in Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories))
                zip.CreateEntryFromFile(entry, Path.GetRelativePath(source, entry).Replace('\\', '/'));
        }
        PackageService service = Service(temp);
        CommunityScan scan = new CommunityCatalog(service).Scan(temp.Path);
        Assert.Empty(scan.Problems);
        var package = Assert.Single(scan.Packages);
        Assert.True(package.Matches(["mandarina", "vertical"]));
        Assert.Equal(4, package.Samples.Count(sample => sample.Color is not null));
        Assert.Equal(2, package.Samples.Count(sample => sample.Zones is not null));
        Assert.Equal(InstallOutcome.Installed, (await service.InstallCommunityAsync(package)).Outcome);
        Assert.Equal(4, service.Installed.Items(ItemKind.TextStyle).Count());
        Assert.Equal(2, service.Installed.Items(ItemKind.SafeZones).Count());
    }

    [Fact]
    public async Task Plano_has_searchable_visual_samples_and_installation_leaves_the_official_catalog_alone()
    {
        using var temp = new TempDirectory();
        PackageService service = Service(temp);
        var catalog = new CommunityCatalog(service);
        CommunityScan scan = catalog.Scan(Examples(temp));
        Assert.Empty(scan.Problems);
        Assert.Equal(4, scan.Packages.Count);
        CommunityPackage sound = Assert.Single(scan.Packages, p => p.Matches(["paso", "madera", "cc0"]));
        Assert.Equal(6, sound.Samples.Count);
        Assert.All(sound.Samples, s => Assert.Equal(64, s.Peaks!.Length));
        Assert.All(scan.Packages.Single(p => p.Manifest.Id == "plano-lectura").Samples, s =>
        {
            Assert.NotNull(s.Color);
            Assert.NotNull(s.Background);
        });
        Assert.All(scan.Packages.Single(p => p.Manifest.Id == "plano-encuadres").Samples, s => Assert.NotEmpty(s.Zones!.Zones));
        IReadOnlyList<CommunitySample> presets = scan.Packages.Single(p => p.Manifest.Id == "plano-revision").Samples;
        Assert.Single(presets, s => s.Detail.Contains("Audio", StringComparison.Ordinal));
        Assert.Equal(3, presets.Count(s => s.Detail.Contains("bits", StringComparison.Ordinal)));
        Assert.Equal(PackageInstaller.ComputeSha256(sound.Path), sound.Sha256);
        Assert.Empty(service.Installed.Packages);
        Assert.Equal("Instalar", sound.State(service.Installed).Action);
        InstallResult installed = await service.InstallCommunityAsync(sound);
        Assert.Equal(InstallOutcome.Installed, installed.Outcome);
        Assert.Null(sound.State(service.Installed).Action);
        Assert.Contains("1.0.0", sound.State(service.Installed).Label, StringComparison.Ordinal);
        Assert.Null(service.Catalog.Find("plano-sonidos"));
        Assert.Equal(6, service.Installed.Items(ItemKind.Sound).Count());
        Assert.Equal(sound.Sha256, PackageInstaller.ComputeSha256(sound.Path));
    }

    [Fact]
    public async Task Plano_included_with_the_portable_app_has_identical_previews_but_no_install_or_update_action()
    {
        using var temp = new TempDirectory();
        string examples = Examples(temp);
        string bundled = temp.File("incluidos");
        foreach (string id in new[] { "plano-encuadres", "plano-lectura", "plano-revision", "plano-sonidos" })
            ZipFile.ExtractToDirectory(Path.Combine(examples, $"{id}-1.0.0.paquete"), Path.Combine(bundled, id));
        var service = new PackageService(PackageLocations.Under(temp.File("perfil"), [bundled]), PackageService.LoadBundledCatalog());
        await service.RefreshAsync();
        var catalog = new CommunityCatalog(service);
        CommunityScan scan = catalog.Scan(examples);
        Assert.Empty(scan.Problems);
        Assert.Equal(4, scan.Packages.Count);
        foreach (CommunityPackage entry in scan.Packages)
        {
            Assert.True(entry.BundledPreview);
            Assert.Equal(PackageOrigin.Bundled, service.Installed.Find(entry.Manifest.Id)!.Origin);
            Assert.Equal(entry.Manifest.Items.Count, entry.Samples.Count);
            Assert.Contains("Incluido", entry.State(service.Installed).Label, StringComparison.Ordinal);
            Assert.Null(entry.State(service.Installed).Action);
            Assert.Null(entry.State(PackageScan.Empty).Action);
            await Assert.ThrowsAsync<PackageInstallException>(() => service.InstallCommunityAsync(entry));
        }
        Assert.Empty(Directory.Exists(service.Locations.Packages) ? Directory.GetDirectories(service.Locations.Packages) : []);
        Assert.All(Assert.Single(scan.Packages, p => p.Matches(["paso", "madera"])).Samples, s => Assert.Equal(64, s.Peaks!.Length));
    }

    [Fact]
    public async Task Bundled_preview_requires_the_exact_file_set_and_bytes_and_never_admits_official_ids_or_names()
    {
        using var temp = new TempDirectory();
        string bundled = temp.File("incluidos");
        string package = Make(temp.Path);
        string local = Path.Combine(bundled, "equipo.set");
        ZipFile.ExtractToDirectory(package, local);
        ZipFile.ExtractToDirectory(Make(temp.Path, id: "rodaje-titulos"), Path.Combine(bundled, "rodaje-titulos"));
        ZipFile.ExtractToDirectory(Make(temp.Path, id: "imitacion", name: "TÍTULOS"), Path.Combine(bundled, "imitacion"));
        var service = new PackageService(PackageLocations.Under(temp.File("perfil"), [bundled]), PackageService.LoadBundledCatalog());
        await service.RefreshAsync();
        var catalog = new CommunityCatalog(service);
        CommunityScan exact = catalog.Scan(temp.Path);
        Assert.Equal("equipo.set", Assert.Single(exact.Packages).Manifest.Id);
        Assert.Equal(2, exact.Problems.Count);

        string element = Path.Combine(local, "guias", "movil.json");
        byte[] original = File.ReadAllBytes(element);
        byte[] changed = [.. original];
        int at = changed.AsSpan().IndexOf("vertical"u8);
        Assert.True(at >= 0);
        changed[at] = (byte)'V';
        File.WriteAllBytes(element, changed);
        Assert.Empty(catalog.Scan(temp.Path).Packages);
        File.WriteAllBytes(element, original);
        string extra = Path.Combine(local, "aviso.txt");
        File.WriteAllText(extra, "Solo en la distribución");
        Assert.Empty(catalog.Scan(temp.Path).Packages);
        File.Delete(extra);
        Assert.Single(catalog.Scan(temp.Path).Packages);
        using (ZipArchive zip = ZipFile.Open(package, ZipArchiveMode.Update))
            zip.CreateEntry("origen.txt");
        Make(temp.Path, version: "2.0.0");
        CommunityScan altered = catalog.Scan(temp.Path);
        Assert.Empty(altered.Packages);
        Assert.Equal(4, altered.Problems.Count);
    }

    [Fact]
    public void Remembering_is_explicit_survives_disconnection_and_forgetting_keeps_files()
    {
        using var temp = new TempDirectory();
        PackageService service = Service(temp);
        var catalog = new CommunityCatalog(service);
        string folder = Directory.CreateDirectory(temp.File("edición")).FullName;
        Make(folder);
        Make(Directory.CreateDirectory(Path.Combine(folder, "más")).FullName, id: "otra");
        CommunityPackage entry = Assert.Single(catalog.Scan(folder).Packages);
        Assert.True(entry.Matches(["movil", "ana", "maria", "1.0.0"]));
        Assert.False(entry.Matches(["movil", "ausente"]));
        Assert.Null(catalog.RememberedFolder());
        catalog.Remember(folder);
        var reopened = new CommunityCatalog(service);
        Assert.Equal(folder, reopened.RememberedFolder());
        reopened.Remember(null);
        Assert.Null(catalog.RememberedFolder());
        Assert.True(File.Exists(entry.Path));
        string absent = temp.File("desconectada");
        reopened.Remember(absent);
        Assert.Equal(absent, reopened.RememberedFolder());
        Assert.Throws<DirectoryNotFoundException>(() => reopened.Scan(absent));
        Assert.False(Directory.Exists(absent));
    }

    [Fact]
    public async Task A_new_version_updates_but_same_version_downgrades_and_a_different_author_do_not_replace()
    {
        using var temp = new TempDirectory();
        PackageService service = Service(temp);
        var catalog = new CommunityCatalog(service);
        CommunityPackage first = catalog.Inspect(Make(temp.Path));
        CommunityPackage second = catalog.Inspect(Make(temp.Path, version: "1.1.0"));
        CommunityPackage other = catalog.Inspect(Make(temp.Path, version: "2.0.0", author: "Otro equipo"));
        await service.InstallCommunityAsync(first);
        Assert.Equal("Actualizar", second.State(service.Installed).Action);
        Assert.Equal(InstallOutcome.Updated, (await service.InstallCommunityAsync(second)).Outcome);
        foreach (CommunityPackage refused in new[] { first, second, other })
        {
            Assert.Null(refused.State(service.Installed).Action);
            await Assert.ThrowsAsync<PackageInstallException>(() => service.InstallCommunityAsync(refused));
        }
        Assert.Equal("1.1.0", Assert.Single(service.Installed.Packages).Manifest.Version.Text);
    }

    [Fact]
    public async Task A_modified_file_after_review_cannot_be_installed_or_shared()
    {
        using var temp = new TempDirectory();
        using var destination = new TempDirectory();
        PackageService service = Service(temp);
        var catalog = new CommunityCatalog(service);
        CommunityPackage entry = catalog.Inspect(Make(temp.Path));
        Make(temp.Path, name: "Alternativa");
        PackageInstallException failure = await Assert.ThrowsAsync<PackageInstallException>(() => service.InstallCommunityAsync(entry));
        Assert.Contains("SHA-256", failure.Message, StringComparison.Ordinal);
        Assert.Throws<PackageInstallException>(() => catalog.Share(entry, destination.Path));
        Assert.Empty(service.Installed.Packages);
        Assert.Empty(Directory.GetFiles(destination.Path));
    }

    [Fact]
    public void Sharing_copies_identical_bytes_to_a_chosen_folder_and_never_overwrites_any_destination()
    {
        using var source = new TempDirectory();
        using var folder = new TempDirectory();
        var catalog = new CommunityCatalog(Service(source));
        CommunityPackage package = catalog.Inspect(Make(source.Path));
        byte[] original = File.ReadAllBytes(package.Path);
        Assert.Throws<PackageInstallException>(() => catalog.Share(package, source.Path));
        string copy = catalog.Share(package, folder.Path);
        Assert.Equal(original, File.ReadAllBytes(copy));
        Assert.Equal(package.Sha256, Assert.Single(catalog.Scan(folder.Path).Packages).Sha256);
        File.WriteAllText(copy, "archivo de otra persona");
        Assert.Throws<PackageInstallException>(() => catalog.Share(package, folder.Path));
        Assert.Equal("archivo de otra persona", File.ReadAllText(copy));
        Assert.Equal(original, File.ReadAllBytes(package.Path));
        Assert.Single(Directory.GetFiles(folder.Path));
    }

    [Theory]
    [InlineData("extra.exe", "archivo")]
    [InlineData("calculadora.dll", "biblioteca")]
    [InlineData("notas.txt", "MZcabecera")]
    [InlineData("ciudad.json", "#!/bin/sh")]
    [InlineData("audio.wav", "esto no es un WAV")]
    [InlineData("../escapa.json", "{}")]
    [InlineData("GUIAS/MOVIL.JSON", "{}")]
    public void Invalid_content_does_not_hide_other_packages_in_the_same_folder(string name, string content)
    {
        using var temp = new TempDirectory();
        var catalog = new CommunityCatalog(Service(temp));
        string bad = Make(temp.Path);
        using (ZipArchive zip = ZipFile.Open(bad, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
            writer.Write(content);
        Make(temp.Path, id: "bueno");
        CommunityScan scan = catalog.Scan(temp.Path);
        Assert.Equal("bueno", Assert.Single(scan.Packages).Manifest.Id);
        Assert.Single(scan.Problems);
        Assert.False(File.Exists(temp.File("escapa.json")));
    }

    [Fact]
    public async Task Rejects_disguised_modules_reserved_ids_and_official_names_and_explains_incompatibility()
    {
        using var temp = new TempDirectory();
        PackageService service = Service(temp);
        var catalog = new CommunityCatalog(service);
        Make(temp.Path, id: "rodaje-titulos");
        Make(temp.Path, id: "rodaje-vision");
        Make(temp.Path, id: "imitacion", name: "TITULOS");
        string disguised = Make(temp.Path, id: "con-programa");
        using (ZipArchive zip = ZipFile.Open(disguised, ZipArchiveMode.Update))
        {
            ZipArchiveEntry manifest = zip.GetEntry(PackageManifest.FileName)!;
            string json;
            using (var reader = new StreamReader(manifest.Open())) json = reader.ReadToEnd();
            manifest.Delete();
            using var writer = new StreamWriter(zip.CreateEntry(PackageManifest.FileName).Open());
            writer.Write(json.Insert(1, "\"module\":{\"entry\":\"guias/movil.json\"},"));
        }
        Make(temp.Path, id: "ajeno", app: "editor-audio");
        CommunityScan scan = catalog.Scan(temp.Path);
        Assert.Equal(4, scan.Problems.Count);
        CommunityPackage alien = Assert.Single(scan.Packages);
        Assert.Equal("ajeno", alien.Manifest.Id);
        Assert.Null(alien.State(service.Installed).Action);
        await Assert.ThrowsAsync<PackageInstallException>(() => service.InstallCommunityAsync(alien));
        Assert.Empty(service.Installed.Packages);
    }

    [Fact]
    public void Query_is_bounded_and_cancelable_and_omits_large_and_damaged_archives()
    {
        using var temp = new TempDirectory();
        var catalog = new CommunityCatalog(Service(temp));
        using (FileStream oversized = File.Create(temp.File("grande.paquete"))) oversized.SetLength(CommunityArchive.MaxBytes + 1);
        File.WriteAllText(temp.File("roto.paquete"), "archivo incompleto");
        Assert.Equal(2, catalog.Scan(temp.Path).Problems.Count);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => catalog.Scan(temp.Path, stop.Token));
        for (int i = 0; i < CommunityCatalog.MaxPackages; i++)
            File.WriteAllBytes(temp.File($"roto-{i}.paquete"), []);
        CommunityScan scan = catalog.Scan(temp.Path);
        Assert.Empty(scan.Packages);
        Assert.Equal(CommunityCatalog.MaxPackages + 1, scan.Problems.Count);
        Assert.Contains("primeros", scan.Problems[^1], StringComparison.Ordinal);
    }
}
