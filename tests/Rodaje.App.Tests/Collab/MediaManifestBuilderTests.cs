using Rodaje.App.Services.Collab;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Collab;

/// <summary>El manifiesto de medios que el anfitrión manda con la copia inicial (revisión, hallazgo 8).</summary>
public sealed class MediaManifestBuilderTests
{
    private static string Hash { get; } = new string('b', 64);

    [Fact]
    public async Task Un_medio_sin_ruta_o_sin_archivo_no_impide_armar_el_manifiesto()
    {
        // Un medio remoto llega sin ruta en este equipo: antes, «new FileInfo(\"\")» lanzaba y abortaba toda la copia.
        string folder = CollabHarness.TempFolder();
        string ok = Path.Combine(folder, "bueno.bin");
        string broken = Path.Combine(folder, "roto.bin");
        await File.WriteAllBytesAsync(ok, new byte[8]);
        await File.WriteAllBytesAsync(broken, new byte[4]);

        MediaRef[] media =
        [
            new() { Id = "m-sin-ruta", Path = "", Name = "aun-no-esta.mp4" },
            new() { Id = "m-roto", Path = broken, Name = "roto.bin" },
            new() { Id = "m-bueno", Path = ok, Name = "bueno.bin" },
        ];

        var builder = new MediaManifestBuilder((path, ct) =>
            path.EndsWith("roto.bin", StringComparison.Ordinal)
                ? Task.FromException<string?>(new IOException("sin acceso"))
                : Task.FromResult<string?>(Hash));

        IReadOnlyList<MediaManifestEntry> manifest = await builder.BuildAsync(media, m => m.Path);

        Assert.Single(manifest);
        Assert.Equal("m-bueno", manifest[0].MediaId);
        Assert.Equal("bueno.bin", manifest[0].Name);
    }
    [Fact]
    public async Task Lo_calculado_para_el_manifiesto_sirve_para_buscar_por_huella_sin_leer_otra_vez()
    {
        // Con un solo MediaManifestBuilder (el que CollabHost reparte), un pedido de original o de copia ligera no relee los medios.
        string folder = CollabHarness.TempFolder();
        MediaRef[] media = [.. Enumerable.Range(0, 5).Select(i =>
        {
            string path = Path.Combine(folder, $"m{i}.bin");
            File.WriteAllBytes(path, new byte[i + 1]);
            return new MediaRef { Id = "m" + i, Path = path, Name = $"m{i}.bin" };
        })];
        int reads = 0;
        var builder = new MediaManifestBuilder((path, _) =>
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult<string?>(new string((char)('a' + new FileInfo(path).Length), 64));
        });

        IReadOnlyList<MediaManifestEntry> manifest = await builder.BuildAsync(media, m => m.Path);
        string? found = await builder.FindByHashAsync(media, m => m.Path, manifest[4].Hash);

        Assert.Equal(media[4].Path, found);
        Assert.Equal(5, reads);
    }
}
