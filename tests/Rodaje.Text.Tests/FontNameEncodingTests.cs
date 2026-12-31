using System.Buffers.Binary;
using System.Text;

namespace Rodaje.Text.Tests;

public sealed class FontNameEncodingTests
{
    [Fact]
    public void Un_nombre_Shift_JIS_no_se_interpreta_como_UTF16_antes_del_nombre_Unicode()
    {
        string source = Path.Combine(TitleLayoutCases.RepositoryRoot(), TitleLayoutCases.FontFiles[1]);
        byte[] font = File.ReadAllBytes(source);
        byte[] unicode = Encoding.BigEndianUnicode.GetBytes("テスト明朝");
        byte[] names = new byte[30 + 6 + unicode.Length];
        BinaryPrimitives.WriteUInt16BigEndian(names.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt16BigEndian(names.AsSpan(4), 30);
        for (int r = 0; r < 2; r++)
        {
            Span<byte> record = names.AsSpan(6 + (12 * r), 12);
            BinaryPrimitives.WriteUInt16BigEndian(record, 3);
            BinaryPrimitives.WriteUInt16BigEndian(record[2..], (ushort)(r == 0 ? 2 : 1));
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x0411);
            BinaryPrimitives.WriteUInt16BigEndian(record[6..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(record[8..], (ushort)(r == 0 ? 6 : unicode.Length));
            BinaryPrimitives.WriteUInt16BigEndian(record[10..], (ushort)(r == 0 ? 0 : 6));
        }
        new byte[] { 0x83, 0x65, 0x83, 0x58, 0x83, 0x67 }.CopyTo(names, 30);
        unicode.CopyTo(names, 36);
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        bool replaced = false;
        for (int r = 0; r < count; r++)
        {
            Span<byte> table = font.AsSpan(12 + (16 * r), 16);
            if (!table[..4].SequenceEqual("name"u8)) continue;
            BinaryPrimitives.WriteUInt32BigEndian(table[8..], (uint)font.Length);
            BinaryPrimitives.WriteUInt32BigEndian(table[12..], (uint)names.Length);
            replaced = true;
        }
        Assert.True(replaced);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ttf");
        List<ShapingFont> loaded = [];
        try
        {
            File.WriteAllBytes(path, [.. font, .. names]);
            loaded = ShapingFont.Load(path);
            Assert.Equal("テスト明朝", Assert.Single(loaded).Family);
        }
        finally
        {
            foreach (ShapingFont face in loaded) face.Dispose();
            File.Delete(path);
        }
    }
}
