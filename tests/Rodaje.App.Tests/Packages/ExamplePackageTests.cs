using System.IO.Compression;
using System.Runtime.CompilerServices;
using Rodaje.App.Services.Effects;
using Rodaje.App.Services.Packages;
using Rodaje.App.Services.SafeZones;
using Rodaje.App.Services.Titles;
using Rodaje.App.Services.Voice;
using Rodaje.App.Tests.Support;
using Rodaje.Export;
using Rodaje.Media.Export;
using Rodaje.Packages;
using Rodaje.Packages.Content;

namespace Rodaje.App.Tests.Packages;

/// <summary>Recorre el instalador y los mismos lectores que usan la biblioteca, el visor y el diálogo de exportar.</summary>
public sealed class ExamplePackageTests
{
    [Fact]
    public void LosSeisSonidosSeResuelvenYPreparanParaPreescuchaConFundidosYMargenDeNivel()
    {
        using var temp = new TempDirectory();
        PackageScan scan = Install(temp, "plano-sonidos", ItemKind.Sound, 6);
        Dictionary<string, (int Milliseconds, int Channels, double Peak)> expected = new()
        {
            ["paso-madera"] = (580, 1, -10), ["hoja-papel"] = (740, 1, -12),
            ["aire-ascenso"] = (850, 2, -11), ["aire-descenso"] = (760, 2, -11),
            ["aviso-claro"] = (800, 1, -15), ["lluvia-leve"] = (4200, 2, -18),
        };
        foreach (PackageItemEntry entry in scan.Items(ItemKind.Sound))
        {
            (int milliseconds, int channels, double peak) = expected[entry.Item.Id];
            var sound = SoundDrag.Resolve(scan, entry.Reference.ToString(), out string? problem);
            Assert.Null(problem);
            Assert.NotNull(sound);
            Assert.Equal(new SoundInfo(48_000, channels, 16, false, milliseconds * 48L), sound.Info);
            using FileStream stream = File.OpenRead(sound.FilePath);
            (SoundInfo info, float[] samples) = ContentReaders.ReadSound(stream);
            Assert.Equal(sound.Info, info);
            var stereo = VoicePreviewPlayer.ToStereo48k(samples, info.Channels, info.SampleRate);
            Assert.Equal(info.Frames * 2, stereo.Length);
            Assert.InRange(20 * Math.Log10(samples.Max(s => Math.Abs(s))), peak - 0.02, peak + 0.02);
            Assert.InRange(10 * Math.Log10(samples.Average(s => (double)s * s)), -34, -24);
            bool different = false;
            for (int channel = 0; channel < 2; channel++)
            {
                Assert.Equal(0, stereo[channel]);
                Assert.Equal(0, stereo[stereo.Length - 2 + channel]);
                double sum = 0;
                for (int i = channel; i < stereo.Length; i += 2)
                {
                    sum += stereo[i];
                    different |= stereo[i] != stereo[i ^ 1];
                    if (i < 96 || i >= stereo.Length - 96)
                    {
                        Assert.InRange(Math.Abs(stereo[i]), 0, .005f);
                    }
                }

                Assert.InRange(Math.Abs(sum / info.Frames), 0, .00001);
            }

            Assert.Equal(channels == 2, different);
            string copy = SoundDrag.CopyInto(sound, temp.File("Prueba.medios"));
            Assert.Equal(File.ReadAllBytes(sound.FilePath), File.ReadAllBytes(copy));
        }
    }

    [Fact]
    public void LosSeisEstilosConservanLegibilidadAlAplicarseAlClipEnTresEncuadres()
    {
        using var temp = new TempDirectory();
        PackageScan scan = Install(temp, "plano-lectura", ItemKind.TextStyle, 6);
        var loader = new InstalledContentLoader(() => scan);
        int voices = 0;
        foreach (PackageItemEntry entry in scan.Items(ItemKind.TextStyle))
        {
            string reference = entry.Reference.ToString();
            TextStylePreset? preset = loader.LoadTextStyle(reference);
            Assert.NotNull(preset);
            Assert.Equal(entry.Item.Id, preset.Id);
            var title = TitleStyles.NewTitle(TitleStyles.FromPreset(preset, reference), "Se acerca la tormenta");
            var style = title.Style!;
            Assert.Equal(reference, style.Source);
            Assert.Equal(entry.Item.Name, style.Name);
            Assert.Null(style.In);
            Assert.Null(style.Out);
            Assert.Null(style.Font.Source);
            Assert.Null(SubtitleStyles.Legibility(style, 1080, 1920));
            Assert.Null(SubtitleStyles.Legibility(style, 1920, 1080));
            Assert.Null(SubtitleStyles.Legibility(style, 1080, 1080));
            Assert.True(StyleColors.TryParse(style.Background!.Color, out var background));
            Assert.Equal(255, background.A);
            Assert.True(StyleColors.TryParse(style.Fill.Color, out var foreground));
            Assert.True(SubtitleStyles.Contrast(foreground, background) >= 7);
            if (style.Highlight is { } highlight)
            {
                voices++;
                Assert.True(StyleColors.TryParse(highlight.Color, out var word));
                Assert.True(SubtitleStyles.Contrast(word, background) >= 7);
            }
        }

        Assert.Equal(2, voices);
    }

    [Fact]
    public void ElVisorRecibeLasCuatroGuiasConRecortesPrecisosYRotulosDentroDelCuadro()
    {
        using var temp = new TempDirectory();
        PackageScan scan = Install(temp, "plano-encuadres", ItemKind.SafeZones, 4);
        var problems = new List<string>();
        var sets = SafeZoneCatalog.All(scan, problems).Where(s => s.Origin == SafeZoneOrigin.Package)
            .ToDictionary(s => s.Preset.Id, s => s.Preset);
        Assert.Empty(problems);
        Assert.Equal(4, sets.Count);
        var mobile = sets["corte-movil"];
        Assert.True(mobile.Fits(1920, 1080));
        Assert.False(mobile.Fits(1080, 1920));
        var crop = mobile.Zones.First(z => z.Kind == SafeZoneKind.Safe);
        Assert.Equal(9.0 / 16, 1920 * crop.Width / (1080 * crop.Height), 8);
        Assert.Equal(0.5, crop.Left + (crop.Width / 2), 8);
        Assert.All(mobile.Zones.Where(z => z.Kind == SafeZoneKind.Safe), z =>
        {
            Assert.True(z.Left >= crop.Left);
            Assert.True(z.Left + z.Width <= crop.Left + crop.Width);
        });
        var covers = sets["portada-doble"];
        Assert.True(covers.Fits(1080, 1920));
        Assert.Equal(1350, 1920 * covers.Zones[0].Height, 8);
        Assert.Equal(1080, 1920 * covers.Zones[1].Height, 8);
        var tutorial = sets["tutorial-vertical"];
        Assert.True(tutorial.Fits(1080, 1920));
        var screen = tutorial.Zones[0];
        Assert.Equal(16.0 / 9, 1080 * screen.Width / (1920 * screen.Height), 8);
        var interview = sets["entrevista-dual"];
        Assert.True(interview.Fits(1920, 1080));
        foreach (SafeZonePreset preset in new[] { tutorial, interview })
        {
            foreach (SafeZone a in preset.Zones)
            {
                Assert.DoesNotContain(preset.Zones, b => !ReferenceEquals(a, b)
                    && a.Left < b.Left + b.Width && b.Left < a.Left + a.Width
                    && a.Top < b.Top + b.Height && b.Top < a.Top + a.Height);
            }
        }
    }

    [Fact]
    public void LosCuatroPreajustesDeRevisionPasanElValidadorDeExportacion()
    {
        using var temp = new TempDirectory();
        PackageScan scan = Install(temp, "plano-revision", ItemKind.ExportPreset, 4);
        var problems = new List<string>();
        var settings = PackageExportPresets.Load(scan, problems).ToDictionary(p => p.Id, p => p.Settings);
        Assert.Empty(problems);
        Assert.Equal(4, settings.Count);
        const string Prefix = "plano-revision@1.0.0/";
        foreach ((string id, int width, int height, int kbps) in new[]
        {
            ("revision-apaisada", 960, 540, 1500), ("revision-vertical", 540, 960, 1500), ("entrega-cuatro-cinco", 1080, 1350, 8000),
        })
        {
            var preset = settings[Prefix + id];
            Assert.Equal(ExportContainer.Mp4, preset.Container);
            Assert.True(preset.FastStart);
            var video = preset.Video!;
            Assert.Equal(width, video.Width);
            Assert.Equal(height, video.Height);
            Assert.Null(video.FrameRate);
            Assert.Equal(kbps, video.RateControl.BitrateKbps);
            Assert.Equal(ExportFit.Bars, video.Fit);
            Assert.Equal(2, preset.Audio!.Channels);
            foreach (string encoder in new[] { "h264_mf", "h264_nvenc", "h264_qsv", "h264_amf" })
            {
                Assert.Empty(ExportSettingsValidator.Validate(preset, ExportEncoderCatalog.Find(encoder), ExportEncoderCatalog.Find("aac")));
            }
        }

        var listen = settings[Prefix + "escucha-mono"];
        Assert.Null(listen.Video);
        Assert.Equal(ExportContainer.M4a, listen.Container);
        Assert.Equal(1, listen.Audio!.Channels);
        Assert.Equal(new LoudnessTarget(-16, -1.5), listen.Audio.Loudness);
        Assert.Empty(ExportSettingsValidator.Validate(listen, null, ExportEncoderCatalog.Find("aac")));
    }

    // En CI basta el árbol de fuentes. Para validar exactamente los archivos de distribución se puede pasar
    // la carpeta generada por empaquetar.py. En ambos casos se instala solo en el directorio temporal de la prueba.
    private static PackageScan Install(TempDirectory temp, string id, ItemKind kind, int count, [CallerFilePath] string here = "")
    {
        string filename = id + "-1.0.0.paquete";
        string archive, hash;
        if (Environment.GetEnvironmentVariable("RODAJE_PAQUETES_PLANO") is { Length: > 0 } folder)
        {
            archive = Path.Combine(folder, filename);
            hash = File.ReadLines(Path.Combine(folder, "SHA256SUMS.txt"))
                .Single(line => line.EndsWith("  " + filename, StringComparison.Ordinal))[..64];
        }
        else
        {
            archive = temp.File(filename);
            string source = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "ejemplos", "complementos", id);
            ZipFile.CreateFromDirectory(source, archive);
            hash = PackageInstaller.ComputeSha256(archive);
        }

        var locations = PackageLocations.Under(temp.File("complementos"));
        var installer = new PackageInstaller(locations, "rodaje");
        InstallResult result = installer.Install(archive, hash);
        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        Assert.Empty(result.Warnings);
        var scan = PackageLibrary.Scan(locations, "rodaje");
        Assert.Empty(scan.Problems);
        PackageManifest manifest = Assert.Single(scan.Packages).Manifest;
        Assert.Equal(PackageKind.Content, manifest.Kind);
        Assert.Equal(id, manifest.Id);
        Assert.Equal("1.0.0", manifest.Version.ToString());
        Assert.Equal("CC0-1.0", manifest.License);
        Assert.Equal(count, manifest.Items.Count);
        Assert.All(manifest.Items, item => Assert.Equal(kind, item.Kind));
        return scan;
    }
}
