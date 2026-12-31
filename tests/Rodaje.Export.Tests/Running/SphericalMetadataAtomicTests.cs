using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Rodaje.Export.Running;
using Rodaje.Export.Tests.Cpu;

namespace Rodaje.Export.Tests.Running;

/// <summary>
/// Con el moov al final, Inject debe reemplazar el archivo (temporal + renombrado), no truncar y reescribir el original
/// en su sitio: si falla o se mata el proceso a mitad, el original debe seguir intacto.
/// </summary>
public sealed class SphericalMetadataAtomicTests
{
    [Fact]
    public void Meter_el_moov_al_final_reemplaza_el_archivo_en_vez_de_truncarlo_en_su_sitio()
    {
        using var scratch = new ExportScratch();
        string path = scratch.Combine("final.mp4");
        byte[] original = MinimalMp4WithMoovAtEnd();
        File.WriteAllBytes(path, original);
        string copiaEnlazada = scratch.Combine("original.mp4");
        CreateHardLink(copiaEnlazada, path); // comparte inodo con path hasta que se reemplace atómicamente

        SphericalMetadata.Inject(path);

        Assert.True(SphericalMetadata.IsEquirectangular(path));
        byte[] old = File.ReadAllBytes(copiaEnlazada);
        Assert.True(original.AsSpan().SequenceEqual(old),
            "Inject truncó y reescribió el archivo original en su sitio en vez de reemplazarlo atómicamente.");
    }

    // ftyp + mdat + moov al final: 16 + 16 + 166 = 198 bytes; moov contiene video (hdlr «vide», stsd con una entrada avc1 de 86 bytes).
    private static byte[] MinimalMp4WithMoovAtEnd()
    {
        byte[] hdlr = Box("hdlr", 24);
        "vide"u8.CopyTo(hdlr.AsSpan(16, 4));
        byte[] stsdHeader = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(stsdHeader.AsSpan(4), 1);
        byte[] stsd = Box("stsd", stsdHeader, Box("avc1", 86));
        byte[] stbl = Box("stbl", stsd);
        byte[] minf = Box("minf", stbl);
        byte[] mdia = Box("mdia", hdlr, minf);
        byte[] trak = Box("trak", mdia);
        byte[] moov = Box("moov", trak);
        return [.. Box("ftyp", new byte[8]), .. Box("mdat", new byte[8]), .. moov];
    }

    private static byte[] Box(string type, int size)
    {
        byte[] box = new byte[size];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)size);
        Encoding.ASCII.GetBytes(type, box.AsSpan(4, 4));
        return box;
    }

    private static byte[] Box(string type, params byte[][] payload)
    {
        int length = 8 + payload.Sum(p => p.Length);
        byte[] box = Box(type, length);
        int at = 8;
        foreach (byte[] part in payload)
        {
            part.CopyTo(box, at);
            at += part.Length;
        }

        return box;
    }

    private static void CreateHardLink(string link, string existing)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!CreateHardLinkW(link, existing, IntPtr.Zero))
            {
                throw new IOException($"CreateHardLinkW falló ({Marshal.GetLastPInvokeError()}).");
            }
        }
        else if (Link(Encoding.UTF8.GetBytes(existing + "\0"), Encoding.UTF8.GetBytes(link + "\0")) != 0)
        {
            throw new IOException($"link falló ({Marshal.GetLastPInvokeError()}).");
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int Link(byte[] existingpath, byte[] newpath);
}
