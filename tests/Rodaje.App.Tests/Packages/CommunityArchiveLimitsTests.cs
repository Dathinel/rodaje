using System.Buffers.Binary;
using System.IO.Compression;
using Rodaje.App.Services.Packages;
using Rodaje.App.Tests.Support;
using Rodaje.Packages;

namespace Rodaje.App.Tests.Packages;

public sealed class CommunityArchiveLimitsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rechaza_el_recuento_del_directorio_antes_de_materializar_entradas(bool zip64)
    {
        using var folder = new TempDirectory();
        string path = folder.File("enorme.paquete");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("paquete.json");
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.Length - 22;
        byte[] footer = bytes[end..];
        using (var output = File.Create(path))
        {
            output.Write(bytes.AsSpan(0, end));
            if (zip64)
            {
                byte[] record = new byte[76];
                BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064b50);
                BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(4), 44);
                BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(24), 2048);
                BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), 2048);
                BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(40), BinaryPrimitives.ReadUInt32LittleEndian(footer.AsSpan(12)));
                BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(48), BinaryPrimitives.ReadUInt32LittleEndian(footer.AsSpan(16)));
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(56), 0x07064b50);
                BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(64), (ulong)end);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 1);
                output.Write(record);
            }
            BinaryPrimitives.WriteUInt16LittleEndian(footer.AsSpan(8), zip64 ? ushort.MaxValue : (ushort)2048);
            BinaryPrimitives.WriteUInt16LittleEndian(footer.AsSpan(10), zip64 ? ushort.MaxValue : (ushort)2048);
            output.Write(footer);
        }
        PackageInstallException error = Assert.Throws<PackageInstallException>(() => CommunityArchive.Inspect(path, null, null, default));
        Assert.Contains("Demasiados archivos", error.Message, StringComparison.Ordinal);
    }

    // ZipArchive lee entradas hasta que dejan de parecerlo, sin mirar el tamaño declarado: con el directorio «corto», el
    // límite contaba una y se materializaban todas.
    [Fact]
    public void Rechaza_entradas_detras_del_directorio_declarado()
    {
        using var folder = new TempDirectory();
        string path = folder.File("corto.paquete");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("paquete.json");
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.Length - 22;
        int directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16));
        File.WriteAllBytes(path, [.. bytes[..end], .. bytes[directory..end], .. bytes[end..]]);

        PackageInstallException error = Assert.Throws<PackageInstallException>(() => CommunityArchive.Inspect(path, null, null, default));
        Assert.Contains("no coincide", error.Message, StringComparison.Ordinal);
    }

    // Hay programas que escriben el registro ZIP64 aunque no haga falta: entre el directorio y el cierre quedan 76 bytes.
    [Fact]
    public void Acepta_un_registro_ZIP64_que_el_cierre_no_necesita()
    {
        using var folder = new TempDirectory();
        string path = folder.File("zip64.paquete");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("otro.txt");
        byte[] bytes = File.ReadAllBytes(path);
        byte[] record = new byte[76];
        BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064b50);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(56), 0x07064b50);
        File.WriteAllBytes(path, [.. bytes[..^22], .. record, .. bytes[^22..]]);

        PackageInstallException error = Assert.Throws<PackageInstallException>(() => CommunityArchive.Inspect(path, null, null, default));
        Assert.Contains("paquete.json", error.Message, StringComparison.Ordinal); // Pasa el directorio y falla después.
    }

    [Fact]
    public void Rechaza_un_segundo_cierre_escondido_en_el_comentario()
    {
        using var folder = new TempDirectory();
        string path = folder.File("doble.paquete");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("paquete.json");
        byte[] bytes = File.ReadAllBytes(path);
        byte[] hidden = bytes[^22..];
        BinaryPrimitives.WriteUInt16LittleEndian(hidden.AsSpan(20), 99); // No llega al final: antes se saltaba.
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(bytes.Length - 2), 22);
        File.WriteAllBytes(path, [.. bytes, .. hidden]);

        PackageInstallException error = Assert.Throws<PackageInstallException>(() => CommunityArchive.Inspect(path, null, null, default));
        Assert.Contains("directorio ZIP", error.Message, StringComparison.Ordinal);
    }
}
