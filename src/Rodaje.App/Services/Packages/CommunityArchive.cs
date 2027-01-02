using System.IO.Compression;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Rodaje.App.Services.Format;
using Rodaje.Packages;
using Rodaje.Packages.Content;

namespace Rodaje.App.Services.Packages;

/// <summary>Datos de la muestra, sin rutas externas ni código que deba ejecutar el visor.</summary>
internal sealed record CommunitySample(string Title, string Detail, string? Color = null, string? Background = null,
    SafeZonePreset? Zones = null, float[]? Peaks = null);

/// <summary>Lee el archivo por un único descriptor. Consultar una carpeta nunca extrae ni instala sus archivos.</summary>
internal static class CommunityArchive
{
    public const long MaxBytes = 128L << 20;
    public static InstallLimits Limits { get; } = InstallLimits.Default with { MaxEntries = 1024, MaxTotalBytes = 256L << 20 };

    public static FileStream Open(string path)
    {
        if (!Path.GetExtension(path).Equals(PackageManifest.FileExtension, StringComparison.OrdinalIgnoreCase)
            || (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new PackageInstallException("Elige un archivo .paquete normal, sin enlaces.");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= MaxBytes) return stream;
        stream.Dispose();
        throw new PackageInstallException($"El archivo supera {MaxBytes >> 20} MiB.");
    }

    public static string Fingerprint(Stream source, CancellationToken token, Stream? copy = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[64 * 1024];
        long length = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = source.Read(buffer);
            if (read == 0) break;
            length += read;
            if (length > MaxBytes) throw new PackageInstallException("El archivo excede el límite de tamaño.");
            hash.AppendData(buffer, 0, read);
            copy?.Write(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static CommunityPackage Inspect(string path, Action<long>? reserveExpanded,
        IReadOnlyDictionary<string, InstalledPackage>? previews, CancellationToken token)
    {
        using FileStream input = Open(path);
        Span<byte> prefix = stackalloc byte[4];
        if (input.Length < prefix.Length) throw new PackageInstallException("El archivo .paquete está incompleto.");
        input.ReadExactly(prefix);
        if (!prefix.SequenceEqual("PK\u0003\u0004"u8))
            throw new PackageInstallException("Se esperaba un .paquete ZIP sin cabecera de programa.");
        input.Position = 0;
        string hash = Fingerprint(input, token);
        input.Position = 0;
        CheckDirectory(input, token);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        Dictionary<string, ZipArchiveEntry> files = DirectoryOf(zip, input.Length, reserveExpanded, token);
        string json = SafeText.DecodeStrict(ReadBytes(files[PackageManifest.FileName], ManifestReader.MaxManifestBytes));
        ManifestResult result = ManifestReader.Read(json);
        PackageManifest manifest = result.Manifest ?? throw new PackageInstallException(string.Join(" ", result.Errors));
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (manifest.Kind != PackageKind.Content || manifest.DeclaresModuleEntry || document.RootElement.TryGetProperty("module", out _))
            throw new PackageInstallException("La comunidad solo admite contenido, sin módulos.");
        if (manifest.Items.Count is 0 or > 512 || result.Warnings.Count > 0)
            throw new PackageInstallException("Se admiten de 1 a 512 elementos de contenido conocidos. " + string.Join(" ", result.Warnings));

        bool bundled = false;
        if (previews is not null && previews.TryGetValue(manifest.Id, out InstalledPackage? installed))
        {
            if (manifest.Version != installed.Manifest.Version || !SameFiles(files, installed.Directory, token))
                throw new PackageInstallException("El contenido difiere del paquete incluido con Rodaje.");
            bundled = true;
        }

        List<CommunitySample> samples = [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PackageItem item in manifest.Items)
        {
            token.ThrowIfCancellationRequested();
            if (!SafePaths.TryNormalizeRelative(item.File, out string? file) || !files.TryGetValue(file, out ZipArchiveEntry? entry))
                throw new PackageInstallException($"Falta el archivo de «{item.Name}».");
            if (!seen.Add(file))
                throw new PackageInstallException($"Varios elementos usan el mismo archivo «{file}».");
            if (item.Preview is { } preview && (!SafePaths.TryNormalizeRelative(preview, out string? image) || !files.ContainsKey(image)))
                throw new PackageInstallException($"Falta la vista previa de «{item.Name}».");
            samples.Add(ReadSample(item, entry));
        }

        return new CommunityPackage(path, hash, input.Length, manifest, samples) { BundledPreview = bundled };
    }

    // ZipArchive materializa todo el directorio: el límite se comprueba antes, incluso en ZIP64 o con un recuento falseado.
    private static void CheckDirectory(FileStream input, CancellationToken token)
    {
        byte[] tail = new byte[(int)Math.Min(input.Length, 65535 + 22)];
        input.Position = input.Length - tail.Length;
        input.ReadExactly(tail);
        int end = tail.Length - 22;
        // El último cierre, que es el que usará ZipArchive: uno falso dentro del comentario no puede apuntar a otro directorio.
        while (end >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end)) != 0x06054b50) end--;
        if (end < 0 || end + 22 + BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 20)) != tail.Length) throw new PackageInstallException("El directorio ZIP está incompleto.");
        ReadOnlySpan<byte> footer = tail.AsSpan(end);
        if (BinaryPrimitives.ReadUInt32LittleEndian(footer[4..]) != 0)
            throw new PackageInstallException("No se admiten paquetes ZIP repartidos en varios discos.");
        ulong count = BinaryPrimitives.ReadUInt16LittleEndian(footer[10..]);
        ulong size = BinaryPrimitives.ReadUInt32LittleEndian(footer[12..]);
        ulong offset = BinaryPrimitives.ReadUInt32LittleEndian(footer[16..]);
        ulong directoryEnd = (ulong)(input.Length - tail.Length + end);
        if (count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue)
        {
            long position = input.Length - tail.Length + end;
            Span<byte> locator = stackalloc byte[20];
            if (position < locator.Length) throw new PackageInstallException("Falta el directorio ZIP64.");
            input.Position = position - locator.Length;
            input.ReadExactly(locator);
            if (BinaryPrimitives.ReadUInt32LittleEndian(locator) != 0x07064b50
                || BinaryPrimitives.ReadUInt32LittleEndian(locator[4..]) != 0
                || BinaryPrimitives.ReadUInt32LittleEndian(locator[16..]) != 1)
                throw new PackageInstallException("El localizador ZIP64 no es válido.");
            ulong recordAt = BinaryPrimitives.ReadUInt64LittleEndian(locator[8..]);
            if (recordAt > (ulong)Math.Max(0, position - 76)) throw new PackageInstallException("El directorio ZIP64 queda fuera del archivo.");
            input.Position = (long)recordAt;
            Span<byte> record = stackalloc byte[56];
            input.ReadExactly(record);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x06064b50
                || BinaryPrimitives.ReadUInt64LittleEndian(record[16..]) != 0)
                throw new PackageInstallException("El directorio ZIP64 no es válido.");
            count = BinaryPrimitives.ReadUInt64LittleEndian(record[32..]);
            size = BinaryPrimitives.ReadUInt64LittleEndian(record[40..]);
            offset = BinaryPrimitives.ReadUInt64LittleEndian(record[48..]);
            directoryEnd = recordAt;
        }
        if (count > (ulong)Limits.MaxEntries) throw new PackageInstallException("Demasiados archivos en el paquete.");
        if (offset > (ulong)input.Length || size > (ulong)input.Length - offset)
            throw new PackageInstallException("El directorio ZIP queda fuera del archivo.");
        if (offset + size > directoryEnd) throw new PackageInstallException("El tamaño del directorio ZIP no coincide con el archivo.");
        input.Position = (long)offset;
        long limit = (long)(offset + size);
        Span<byte> header = stackalloc byte[46];
        int entries = 0;
        while (input.Position < limit)
        {
            token.ThrowIfCancellationRequested();
            if (++entries > Limits.MaxEntries) throw new PackageInstallException("Demasiados archivos en el paquete.");
            if (limit - input.Position < header.Length) throw new PackageInstallException("El directorio ZIP está incompleto.");
            input.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x02014b50)
                throw new PackageInstallException("El directorio ZIP no es válido.");
            int extra = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            if (extra > limit - input.Position) throw new PackageInstallException("Una entrada ZIP queda fuera del directorio.");
            input.Position += extra;
        }
        if ((ulong)entries != count) throw new PackageInstallException("El recuento de entradas ZIP no coincide con su directorio.");
        // ZipArchive sigue leyendo más allá del tamaño declarado mientras parezcan entradas. Una firma o un registro ZIP64 sí valen.
        input.ReadExactly(header[..4]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) == 0x02014b50)
            throw new PackageInstallException("El tamaño del directorio ZIP no coincide con el archivo.");
        input.Position = 0;
    }

    // Comparar ambos inventarios y todos sus bytes, incluido paquete.json, sin reabrir el ZIP ni seguir enlaces.
    private static bool SameFiles(Dictionary<string, ZipArchiveEntry> files, string root, CancellationToken token)
    {
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return false;
        var missing = new HashSet<string>(files.Keys, StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(root);
        byte[] local = new byte[32 * 1024];
        byte[] packed = new byte[local.Length];
        int count = 0;
        while (pending.TryPop(out string? folder))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(folder))
            {
                token.ThrowIfCancellationRequested();
                if (++count > Limits.MaxEntries || !SafePaths.TryNormalizeRelative(Path.GetRelativePath(root, path), out string? relative)
                    || !SafePaths.IsInside(path, root)) return false;
                if (Directory.Exists(path))
                {
                    pending.Push(path);
                    continue;
                }

                if (!missing.Remove(relative)) return false;
                ZipArchiveEntry entry = files[relative];
                using FileStream original = File.OpenRead(path);
                if (entry.Length != original.Length) return false;
                using Stream candidate = entry.Open();
                for (long remaining = entry.Length; remaining > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    int take = (int)Math.Min(remaining, local.Length);
                    original.ReadExactly(local.AsSpan(0, take));
                    candidate.ReadExactly(packed.AsSpan(0, take));
                    if (!local.AsSpan(0, take).SequenceEqual(packed.AsSpan(0, take))) return false;
                    remaining -= take;
                }

                if (original.ReadByte() != -1 || candidate.ReadByte() != -1) return false;
            }
        }

        return missing.Count == 0;
    }

    private static Dictionary<string, ZipArchiveEntry> DirectoryOf(ZipArchive zip, long size, Action<long>? reserveExpanded, CancellationToken token)
    {
        if (zip.Entries.Count > Limits.MaxEntries) throw new PackageInstallException("Demasiados archivos en el paquete.");
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Length < 0 || entry.Length > Limits.MaxTotalBytes - total ||
                entry.Length > 1 << 20 && entry.Length / Math.Max(1, entry.CompressedLength) > Limits.MaxCompressionRatio)
                throw new PackageInstallException("El archivo descomprimido o la compresión superan los límites.");
            total += entry.Length;
            bool folder = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            string name = folder ? entry.FullName.TrimEnd('/', '\\') : entry.FullName;
            if (!SafePaths.TryNormalizeRelative(name, out string? relative)
                || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 || (entry.ExternalAttributes >> 16 & 0xf000) == 0xa000)
                throw new PackageInstallException("El paquete contiene una ruta no permitida o un enlace.");
            if (folder) continue;
            if (!files.TryAdd(relative, entry)) throw new PackageInstallException($"Archivo repetido «{relative}».");
        }

        if (total > 16L << 20 && total / Math.Max(size, 1) > Limits.MaxCompressionRatio)
            throw new PackageInstallException("El paquete está demasiado comprimido.");
        // Comprobar el conjunto antes de abrir la primera entrada, incluso con muchos archivos pequeños.
        reserveExpanded?.Invoke(total);
        foreach (ZipArchiveEntry entry in files.Values)
        {
            token.ThrowIfCancellationRequested();
            CheckFormat(entry);
        }
        if (files.ContainsKey(PackageManifest.FileName)) return files;
        // También se admite el contenedor de un nivel que reconoce el instalador.
        string? wrapper = files.Keys.FirstOrDefault(k => k.EndsWith("/" + PackageManifest.FileName, StringComparison.OrdinalIgnoreCase));
        if (wrapper is null || wrapper.Count(c => c == '/') != 1)
            throw new PackageInstallException("Falta paquete.json en la raíz del paquete.");
        string prefix = wrapper[..(wrapper.IndexOf('/') + 1)];
        if (files.Keys.Any(k => !k.StartsWith(prefix, StringComparison.Ordinal)))
            throw new PackageInstallException("Hay archivos fuera de la carpeta del manifiesto.");
        return files.ToDictionary(pair => pair.Key[prefix.Length..], pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static void CheckFormat(ZipArchiveEntry entry)
    {
        string extension = Path.GetExtension(entry.FullName).ToLowerInvariant();
        if (extension is ".json" or ".txt" or ".md" or "")
        {
            string name = Path.GetFileName(entry.FullName);
            if (extension == "" && name is not ("LICENSE" or "README" or "COPYING"))
                throw new PackageInstallException("Hay un archivo sin formato de contenido reconocido.");
            string text = SafeText.DecodeStrict(ReadBytes(entry, ManifestReader.MaxManifestBytes));
            if (text.Contains('\0') || text.StartsWith("MZ", StringComparison.Ordinal) || text.StartsWith("#!", StringComparison.Ordinal)
                || text.StartsWith("\u007fELF", StringComparison.Ordinal))
                throw new PackageInstallException("Hay un programa o archivo binario en el paquete.");
            return;
        }

        if (extension is not (".wav" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".cube") || entry.Length < 12)
            throw new PackageInstallException($"No se admite el formato de «{entry.Name}». Solo se acepta contenido.");
        using Stream stream = entry.Open();
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        bool valid = extension switch
        {
            ".wav" => entry.Length <= SoundInfo.MaxFileBytes && header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WAVE"u8),
            ".png" => header[0] == 0x89 && header[1..8].SequenceEqual("PNG\r\n\x1a\n"u8),
            ".jpg" or ".jpeg" => header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff,
            ".webp" => header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8),
            ".cube" => entry.Length <= LutTable.MaxFileBytes && !header.Contains((byte)0)
                && !header.StartsWith("MZ"u8) && !header.StartsWith("#!"u8) && !header[1..].StartsWith("ELF"u8),
            _ => false,
        };
        if (!valid) throw new PackageInstallException($"No se admite el formato de «{entry.Name}». Solo se acepta contenido.");
    }

    private static byte[] ReadBytes(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length > limit) throw new PackageInstallException($"«{entry.Name}» supera el tamaño permitido.");
        using Stream stream = entry.Open();
        byte[] bytes = new byte[entry.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new PackageInstallException("El archivo supera el tamaño declarado.");
        return bytes;
    }

    private static CommunitySample ReadSample(PackageItem item, ZipArchiveEntry entry)
    {
        using Stream stream = entry.Open();
        string title = item.Name;
        switch (item.Kind)
        {
            case ItemKind.TextStyle:
                TextStylePreset style = ContentReaders.ReadTextStyle(stream);
                return new(title, string.Create(SpanishNumbers.Format, $"Estilo · {style.Font.Family} · {style.Size:0.#} px"), style.FillColor, style.Background?.Color);
            case ItemKind.SafeZones:
                SafeZonePreset zones = ContentReaders.ReadSafeZones(stream);
                string aspect = zones.AspectWidth == 0 ? "Cualquier formato" : $"{zones.AspectWidth}:{zones.AspectHeight}";
                return new(title, $"{aspect} · {zones.Zones.Count} zonas", Zones: zones);
            case ItemKind.ExportPreset:
                ExportPresetDefinition preset = ContentReaders.ReadExportPreset(stream);
                string media = preset.Video is { } video ? $"{video.Codec} · {video.BitDepth} bits" : $"Audio · {preset.Audio?.Codec}";
                return new(title, $"{preset.Container} · {media} · {preset.Description}");
            case ItemKind.Sound:
                return Sound(title, entry, stream);
            case ItemKind.Transition:
                return new(title, string.Create(SpanishNumbers.Format, $"Transición · {ContentReaders.ReadTransition(stream).DurationSeconds:0.##} s"));
            case ItemKind.Filter:
                return new(title, $"Filtro · {ContentReaders.ReadFilter(stream).Effects.Count} efectos");
            case ItemKind.Effect:
                return new(title, string.Create(SpanishNumbers.Format, $"Efecto · {ContentReaders.ReadEffect(stream).DurationSeconds:0.##} s"));
            case ItemKind.MotionTemplate:
                _ = ContentReaders.ReadTemplate(stream);
                return new(title, "Plantilla de movimiento");
            case ItemKind.Lut:
                return new(title, $"LUT 3D · {ContentReaders.ReadCube(stream).Size}³");
            default:
                throw new PackageInstallException($"La comunidad aún no admite «{ManifestReader.FormatItemKind(item.Kind)}».");
        }
    }

    private static CommunitySample Sound(string title, ZipArchiveEntry entry, Stream stream)
    {
        float[]? peaks = null;
        SoundInfo info;
        if (entry.Length <= 4 << 20)
        {
            // Un flujo ZIP no permite consultar su longitud. El lector comprueba aquí la cabecera antes de reservar muestras.
            using var bounded = new MemoryStream(ReadBytes(entry, 4 << 20));
            (info, float[] samples) = ContentReaders.ReadSound(bounded);
            peaks = new float[64];
            for (int i = 0; i < samples.Length; i++)
            {
                int at = i * peaks.Length / samples.Length;
                if (float.IsFinite(samples[i])) peaks[at] = Math.Min(1, Math.Max(peaks[at], Math.Abs(samples[i])));
            }
        }
        else
        {
            info = ContentReaders.ReadSoundInfo(stream);
            if (info.Frames * info.Channels * info.BitsPerSample / 8 + 44 > entry.Length)
                throw new PackageInstallException($"El sonido «{title}» está incompleto.");
        }

        return new(title, string.Create(SpanishNumbers.Format, $"{info.DurationSeconds:0.##} s · {info.SampleRate} Hz · {info.BitsPerSample} bits · Canales {info.Channels}"), Peaks: peaks);
    }
}
