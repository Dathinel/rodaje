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
}
