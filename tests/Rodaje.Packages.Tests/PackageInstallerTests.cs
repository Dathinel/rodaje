using System.IO.Compression;

namespace Rodaje.Packages.Tests;

public sealed class PackageInstallerTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly PackageLocations _locations;
    private readonly PackageInstaller _installer;

    public PackageInstallerTests()
    {
        _locations = PackageLocations.Under(_folder.Combine("complementos"));
        _installer = new PackageInstaller(_locations, "rodaje");
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Installs_a_package_into_its_own_folder()
    {
        string archive = Samples.ValidPackage(_folder.Combine("t.paquete"));

        InstallResult result = _installer.Install(archive);

        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        string target = Path.Combine(_locations.Packages, "rodaje-transiciones");
        Assert.Equal(target, result.Package.Directory);
        Assert.True(File.Exists(Path.Combine(target, "paquete.json")));
        Assert.True(File.Exists(Path.Combine(target, "transiciones", "deslizar.json")));
        Assert.Equal(["rodaje-transiciones"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
    }

    [Fact]
    public void Installing_fonts_warns_how_much_they_take()
    {
        string items = """[{ "id": "inter", "kind": "font", "name": "Inter", "license": "OFL-1.1", "files": ["fuentes/a.ttf", "fuentes/b.ttf"] }]""";
        string archive = Samples.Zip(_folder.Combine("f.paquete"),
            ("paquete.json", Samples.Manifest(id: "rodaje-fuentes", items: items)),
            ("fuentes/a.ttf", new string('a', 3000)),
            ("fuentes/b.ttf", new string('b', 2000)));

        InstallResult result = _installer.Install(archive);

        string warning = Assert.Single(result.Warnings);
        Assert.StartsWith("Trae una fuente que ocupa 4", warning, StringComparison.Ordinal);
        Assert.EndsWith("9 KB.", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrapping_folder_like_github_release_zips_is_removed()
    {
        string archive = Samples.Zip(_folder.Combine("t.paquete"),
            ("rodaje-transiciones-1.0.0/paquete.json", Samples.Manifest()),
            ("rodaje-transiciones-1.0.0/transiciones/deslizar.json", "{}"));

        InstallResult result = _installer.Install(archive);

        Assert.True(File.Exists(Path.Combine(result.Package.Directory, "transiciones", "deslizar.json")));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("transiciones/../../evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("evil.txt:flujo")]
    [InlineData("con.txt")]
    public void Path_traversal_entries_abort_and_write_nothing_outside(string entry)
    {
        string archive = Samples.Zip(_folder.Combine("malo.paquete"),
            ("paquete.json", Samples.Manifest()), ("transiciones/deslizar.json", "{}"), (entry, "pwned"));

        var ex = Assert.Throws<PackageInstallException>(() => _installer.Install(archive));

        Assert.Contains("ruta no permitida", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(_folder.Combine("evil.txt")));
        Assert.False(File.Exists(_folder.Combine("complementos", "evil.txt")));
        Assert.False(File.Exists(Path.Combine(_locations.Packages, "evil.txt")));
        Assert.Empty(Directory.GetDirectories(_locations.Packages));
    }

    [Fact]
    public void Repeated_entries_that_differ_only_in_case_are_refused()
    {
        string archive = Samples.Zip(_folder.Combine("dup.paquete"),
            ("paquete.json", Samples.Manifest()), ("transiciones/deslizar.json", "{}"), ("Transiciones/Deslizar.json", "{\"otro\":1}"));

        var ex = Assert.Throws<PackageInstallException>(() => _installer.Install(archive));
        Assert.Contains("repite", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Suspicious_compression_ratios_are_refused()
    {
        string path = _folder.Combine("bomba.paquete");
        using (var stream = new FileStream(path, FileMode.Create))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("paquete.json").Open()))
            {
                writer.Write(Samples.Manifest());
            }

            using Stream big = zip.CreateEntry("transiciones/deslizar.json", CompressionLevel.SmallestSize).Open();
            big.Write(new byte[16 << 20]);
        }

        var ex = Assert.Throws<PackageInstallException>(() => new PackageInstaller(_locations, "rodaje", new InstallLimits { MaxCompressionRatio = 100 }).Install(path));
        Assert.Contains("sospechosa", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Too_many_entries_or_too_many_bytes_are_refused()
    {
        string archive = Samples.ValidPackage(_folder.Combine("t.paquete"));

        Assert.Throws<PackageInstallException>(() => new PackageInstaller(_locations, "rodaje", new InstallLimits { MaxEntries = 1 }).Install(archive));
        Assert.Throws<PackageInstallException>(() => new PackageInstaller(_locations, "rodaje", new InstallLimits { MaxTotalBytes = 10 }).Install(archive));
    }

    [Fact]
    public void Many_small_entries_that_add_up_to_a_bomb_are_refused_before_writing()
    {
        string path = _folder.Combine("bomba-agregada.paquete");
        using (var stream = new FileStream(path, FileMode.Create))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("paquete.json").Open()))
            {
                writer.Write(Samples.Manifest());
            }

            byte[] zeros = new byte[(1 << 20) - 1];
            for (int i = 0; i < 20; i++)
            {
                using Stream entry = zip.CreateEntry($"relleno/{i}.bin", CompressionLevel.SmallestSize).Open();
                entry.Write(zeros);
            }
        }

        var ex = Assert.Throws<PackageInstallException>(() => _installer.Install(path));

        Assert.Contains("sospechosa", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_locations.Packages));
    }

    [Fact]
    public void Installing_needs_room_on_the_disk()
    {
        string archive = Samples.ValidPackage(_folder.Combine("p.paquete"));
        var installer = new PackageInstaller(_locations, "rodaje", new InstallLimits { FreeSpaceReserve = long.MaxValue / 2 });

        var ex = Assert.Throws<PackageInstallException>(() => installer.Install(archive));

        Assert.Contains("espacio", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_locations.Packages));
    }

    [Fact]
    public void An_invalid_manifest_leaves_nothing_behind()
    {
        string archive = Samples.Zip(_folder.Combine("roto.paquete"), ("paquete.json", "{ \"formatVersion\": 1 }"));

        var ex = Assert.Throws<PackageInstallException>(() => _installer.Install(archive));

        Assert.Contains("no es válido", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_locations.Packages));
    }

    [Fact]
    public void A_package_for_another_program_is_refused()
    {
        string archive = Samples.ValidPackage(_folder.Combine("otro.paquete"), apps: "[\"editor-audio\"]");

        var ex = Assert.Throws<PackageInstallException>(() => _installer.Install(archive));
        Assert.Contains("editor-audio", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Updates_reinstalls_and_refuses_downgrades_unless_asked()
    {
        InstallResult first = _installer.Install(Samples.ValidPackage(_folder.Combine("v1.paquete"), version: "1.0.0"));
        InstallResult update = _installer.Install(Samples.ValidPackage(_folder.Combine("v2.paquete"), version: "1.1.0"));
        InstallResult same = _installer.Install(Samples.ValidPackage(_folder.Combine("v2b.paquete"), version: "1.1.0"));
        string older = Samples.ValidPackage(_folder.Combine("v0.paquete"), version: "0.9.0");
        var refused = Assert.Throws<PackageInstallException>(() => _installer.Install(older));
        InstallResult downgraded = _installer.Install(older, allowDowngrade: true);

        Assert.Equal(InstallOutcome.Installed, first.Outcome);
        Assert.Equal(InstallOutcome.Updated, update.Outcome);
        Assert.Equal(PackageVersion.Parse("1.0.0"), update.PreviousVersion);
        Assert.Equal(InstallOutcome.Reinstalled, same.Outcome);
        Assert.Contains("más nueva", refused.Message, StringComparison.Ordinal);
        Assert.Equal(InstallOutcome.Downgraded, downgraded.Outcome);
        Assert.Equal(["rodaje-transiciones"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
        Assert.Equal("0.9.0", PackageLibrary.Scan(_locations, "rodaje").Find("rodaje-transiciones")!.Manifest.Version.ToString());
    }

    [Fact]
    public void Hash_is_checked_when_given()
    {
        string archive = Samples.ValidPackage(_folder.Combine("t.paquete"));
        string hash = PackageInstaller.ComputeSha256(archive);

        var ex = Assert.Throws<PackageInstallException>(() => _installer.Install(archive, expectedSha256: new string('0', 64)));
        Assert.Contains(hash, ex.Message, StringComparison.Ordinal);
        Assert.Equal(InstallOutcome.Installed, _installer.Install(archive, expectedSha256: hash.ToUpperInvariant()).Outcome);
    }

    [Fact]
    public void Modules_go_to_the_modules_folder()
    {
        string manifest = Samples.Manifest(id: "modulo-silencios", kind: "module", items: "[]",
            extra: ",\n\"module\": { \"entry\": \"bin/silencios.exe\", \"protocol\": 1, \"functions\": [\"silencios\"] }");
        string archive = Samples.Zip(_folder.Combine("m.paquete"), ("paquete.json", manifest), ("bin/silencios.exe", "MZ"));

        InstallResult result = _installer.Install(archive);

        Assert.Equal(Path.Combine(_locations.Modules, "modulo-silencios"), result.Package.Directory);
        Assert.Empty(Directory.GetDirectories(_locations.Packages));
    }

    [Fact]
    public void Uninstall_removes_the_folder_and_refuses_unknown_or_own()
    {
        _installer.Install(Samples.ValidPackage(_folder.Combine("t.paquete")));

        _installer.Uninstall("rodaje-transiciones");

        Assert.Empty(Directory.GetDirectories(_locations.Packages));
        Assert.Throws<PackageInstallException>(() => _installer.Uninstall("rodaje-transiciones"));
        Assert.Throws<PackageInstallException>(() => _installer.Uninstall(PackageLibrary.OwnPackageId));
        Assert.Throws<PackageInstallException>(() => _installer.Uninstall("../complementos"));
    }

    [Fact]
    public void Leftovers_of_an_interrupted_install_are_cleaned()
    {
        Directory.CreateDirectory(Path.Combine(_locations.Packages, ".instalando-abc", "x"));
        Directory.CreateDirectory(Path.Combine(_locations.Modules, ".desinstalando-def"));
        Directory.CreateDirectory(Path.Combine(_locations.Packages, "rodaje-titulos"));

        Assert.Equal(2, _installer.CleanUpLeftovers());
        Assert.Equal(["rodaje-titulos"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
    }

    [Fact]
    public void Without_allow_replace_an_installed_package_is_left_alone()
    {
        string archive = Samples.ValidPackage(_folder.Combine("t.paquete"));
        _installer.Install(archive);

        var ex = Assert.Throws<PackageReplaceBlockedException>(() => _installer.Install(archive, allowReplace: false));

        Assert.Equal("rodaje-transiciones", ex.PackageId);
        Assert.Equal(["rodaje-transiciones"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_install_does_not_close_the_running_module(bool downgrade)
    {
        _installer.Install(Samples.ValidPackage(_folder.Combine("actual.paquete"), version: "2.0.0"));
        string archive = Samples.ValidPackage(_folder.Combine("rechazado.paquete"), version: downgrade ? "1.0.0" : "2.0.0");
        bool closed = false;

        Assert.ThrowsAny<PackageInstallException>(() => _installer.Install(archive, allowReplace: downgrade,
            beforeCommit: _ => closed = true));

        Assert.False(closed);
        Assert.Equal("2.0.0", InstalledVersion());
    }

    [Fact]
    public void Another_process_holding_the_operation_lock_makes_every_change_wait()
    {
        var installer = new PackageInstaller(_locations, "rodaje") { BusyTimeout = TimeSpan.FromMilliseconds(200) };
        string archive = Samples.ValidPackage(_folder.Combine("t.paquete"));
        Directory.CreateDirectory(_locations.Packages);
        string extracting = Path.Combine(_locations.Packages, ".instalando-abc");
        Directory.CreateDirectory(extracting);

        using (new FileStream(installer.OperationLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<PackageInstallException>(() => installer.CleanUpLeftovers());
            Assert.Throws<PackageInstallException>(() => installer.Install(archive));
            Assert.Throws<PackageInstallException>(() => installer.Uninstall("rodaje-transiciones"));
            Assert.True(Directory.Exists(extracting));
        }

        Assert.Equal(1, installer.CleanUpLeftovers());
        Assert.Equal(InstallOutcome.Installed, installer.Install(archive).Outcome);
    }

    [Fact]
    public void A_blackout_between_the_two_renames_of_an_update_restores_the_previous_version()
    {
        string target = InstallVersion("1.0.0");
        Directory.Move(target, Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones"));

        Assert.Equal(1, _installer.CleanUpLeftovers());

        Assert.Equal("1.0.0", InstalledVersion());
        Assert.Equal(["rodaje-transiciones"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
    }

    [Fact]
    public void A_blackout_that_leaves_the_new_version_incomplete_restores_the_previous_one()
    {
        string target = InstallVersion("1.0.0");
        Directory.Move(target, Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones"));
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "paquete.json"), Samples.Manifest(version: "2.0.0"));

        _installer.CleanUpLeftovers();

        Assert.Equal("1.0.0", InstalledVersion());
        Assert.True(File.Exists(Path.Combine(target, "transiciones", "deslizar.json")));
        Assert.Equal(["rodaje-transiciones"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
    }

    [Fact]
    public void A_blackout_while_deleting_the_previous_version_keeps_the_new_one()
    {
        InstallVersion("1.0.0");
        string aside = Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones");
        Directory.CreateDirectory(Path.Combine(aside, "transiciones"));
        File.WriteAllText(Path.Combine(aside, "transiciones", "deslizar.json"), "{}");
        InstallVersion("2.0.0");

        _installer.CleanUpLeftovers();

        Assert.Equal("2.0.0", InstalledVersion());
        Assert.False(Directory.Exists(aside));
    }

    [Fact]
    public void A_blackout_during_an_uninstall_does_not_bring_the_package_back()
    {
        string target = InstallVersion("1.0.0");
        Directory.Move(target, Path.Combine(_locations.Packages, ".desinstalando-0123456789ab"));

        _installer.CleanUpLeftovers();

        Assert.Empty(Directory.GetDirectories(_locations.Packages));
    }

    [Fact]
    public void An_update_leaves_no_previous_version_behind()
    {
        InstallVersion("1.0.0");
        InstallVersion("1.1.0");

        Assert.Equal(["rodaje-transiciones"], Directory.GetDirectories(_locations.Packages).Select(Path.GetFileName));
        Assert.Equal(0, _installer.CleanUpLeftovers());
    }

    private string InstallVersion(string version)
    {
        string archive = Samples.ValidPackage(_folder.Combine($"v{version}.paquete"), version: version);
        return _installer.Install(archive).Package.Directory;
    }

    [Fact]
    public void Desinstalar_elimina_los_respaldos_que_podrian_resucitar_el_paquete()
    {
        string target = InstallVersion("1.0.0");
        string aside = Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones");
        Directory.Move(target, aside);
        InstallVersion("2.0.0");
        _installer.Uninstall("rodaje-transiciones");
        _installer.CleanUpLeftovers();
        Assert.Null(InstalledVersion());
        Assert.False(Directory.Exists(aside));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void La_recuperacion_conserva_ambas_copias_si_el_destino_no_se_puede_leer(bool denied)
    {
        string target = InstallVersion("1.0.0");
        string aside = Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones");
        Directory.Move(target, aside);
        InstallVersion("2.0.0");
        var installer = new PackageInstaller(_locations, "rodaje")
        {
            ValidateContent = package =>
            {
                if (package.Directory == target)
                {
                    if (denied) throw new UnauthorizedAccessException("Permiso de prueba.");
                    throw new IOException("Lectura de prueba.");
                }
            },
        };
        var warnings = new List<string>();
        Assert.Equal(0, installer.CleanUpLeftovers(warnings.Add));
        Assert.Equal("2.0.0", InstalledVersion());
        Assert.True(Directory.Exists(aside));
        Assert.Contains(denied ? "Permiso de prueba" : "Lectura de prueba", Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void Recovery_applies_the_same_entry_limit_as_installation_and_warns()
    {
        string archive = Samples.ValidPackage(_folder.Combine("limite.paquete"));
        var installer = new PackageInstaller(_locations, "rodaje", new InstallLimits { MaxEntries = 1 });
        Assert.Throws<PackageInstallException>(() => installer.Install(archive));
        string aside = Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones");
        ZipFile.ExtractToDirectory(archive, aside);
        var warnings = new List<string>();

        Assert.Equal(1, installer.CleanUpLeftovers(warnings.Add));

        Assert.Contains("más de 1 archivos", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.False(Directory.Exists(aside));
        Assert.Null(InstalledVersion());
    }

    [Fact]
    public void Recovery_invokes_the_installation_content_validator()
    {
        string archive = Samples.ValidPackage(_folder.Combine("contenido.paquete"));
        int validations = 0;
        var installer = new PackageInstaller(_locations, "rodaje")
        {
            ValidateContent = package =>
            {
                validations++;
                if (File.ReadAllText(Path.Combine(package.Directory, "transiciones", "deslizar.json")) == "rechazado")
                    throw new InvalidDataException("Contenido rechazado por la aplicación");
            },
        };
        string target = installer.Install(archive).Package.Directory;
        string aside = Path.Combine(_locations.Packages, ".anterior-0123456789ab-rodaje-transiciones");
        Directory.Move(target, aside);
        var warnings = new List<string>();
        Assert.Equal(1, installer.CleanUpLeftovers(warnings.Add));
        Assert.Equal(2, validations);
        Assert.Empty(warnings);
        Directory.Move(target, aside);
        File.WriteAllText(Path.Combine(aside, "transiciones", "deslizar.json"), "rechazado");

        Assert.Equal(1, installer.CleanUpLeftovers(warnings.Add));

        Assert.Equal(3, validations);
        Assert.Contains("Contenido rechazado", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.False(Directory.Exists(aside));
        Assert.False(Directory.Exists(target));
    }

    private string? InstalledVersion() =>
        ManifestReader.ReadFile(Path.Combine(_locations.Packages, "rodaje-transiciones", "paquete.json")).Manifest?.Version.ToString();

    [Fact]
    public void Disk_errors_become_install_errors_and_leave_nothing_behind()
    {
        string archive = Samples.ValidPackage(_folder.Combine("bloqueado.paquete"));
        string notZip = _folder.Combine("texto.paquete");
        File.WriteAllText(notZip, "no es un zip");

        using (new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<PackageInstallException>(() => _installer.Install(archive));
            Assert.Throws<PackageInstallException>(() => _installer.Install(archive, expectedSha256: new string('0', 64)));
        }

        Assert.Throws<PackageInstallException>(() => _installer.Install(notZip));
        Assert.Throws<PackageInstallException>(() => _installer.Install(_folder.Combine("no-existe.paquete")));
        Assert.Empty(Directory.GetDirectories(_locations.Packages));

        Directory.Delete(_locations.Packages);
        File.WriteAllText(_locations.Packages, "un archivo donde va la carpeta");
        Assert.Throws<PackageInstallException>(() => _installer.Install(archive));
    }

    [Fact]
    public void The_own_id_is_reserved()
    {
        string archive = Samples.ValidPackage(_folder.Combine("p.paquete"), id: PackageLibrary.OwnPackageId);

        Assert.Throws<PackageInstallException>(() => _installer.Install(archive));
    }
}
