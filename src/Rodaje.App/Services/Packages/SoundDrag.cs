using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Packages;
using Rodaje.Packages.Content;

namespace Rodaje.App.Services.Packages;

/// <summary>Un sonido de un paquete instalado: su WAV, lo que dice su cabecera y con qué nombre se copia al proyecto.</summary>
/// <param name="CopyName">Nombre del archivo copiado: <c>&lt;paquete&gt;-&lt;elemento&gt;.wav</c>, igual entre versiones del paquete.</param>
public sealed record PackageSound(string Name, string FilePath, SoundInfo Info, string CopyName)
{
    public Time Duration => Time.FromSamples(Info.Frames, Info.SampleRate);
}

/// <summary>
/// Arrastrar un sonido (<c>sound</c>) de la biblioteca a la línea de tiempo: el WAV se copia a la carpeta de medios del
/// proyecto (así el proyecto no depende del paquete instalado) y entra como clip de audio donde cae.
/// </summary>
public static class SoundDrag
{
    /// <summary>Formato del arrastre; el texto es la referencia <c>paquete@versión/elemento</c>.</summary>
    public const string DragFormat = "rodaje/sonido";

    /// <summary>Subcarpeta de la carpeta de medios generados donde van las copias.</summary>
    public const string Folder = "sonidos";

    /// <summary>El sonido de esa referencia en lo instalado, con su cabecera ya leída; <c>null</c> si falta o no es un WAV válido.</summary>
    public static PackageSound? Resolve(PackageScan installed, string reference, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(installed);
        problem = null;
        if (!PackageReference.TryParse(reference, out PackageReference? parsed) || parsed is null)
        {
            problem = "La referencia del sonido no es válida.";
            return null;
        }

        PackageItemEntry? entry = installed.Find(parsed.PackageId) is { Manifest.Kind: PackageKind.Content } package
            && package.Manifest.FindItem(parsed.ItemId, ItemKind.Sound) is { } item
            ? new PackageItemEntry(package, item)
            : null;
        if (entry?.FilePath is not { } path)
        {
            problem = $"Falta el paquete {parsed.PackageId}.";
            return null;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            SoundInfo info = ContentReaders.ReadSoundInfo(stream);
            return new PackageSound(entry.Item.Name, path, info, $"{entry.Package.Id}-{entry.Item.Id}.wav");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PackageContentException)
        {
            problem = $"{entry.Item.Name}: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// La pista bajo el puntero si es de audio, sin bloquear y libre en <c>[at, at + duración)</c>; si no, <c>null</c>: el
    /// sonido va a la primera pista de audio libre o a una nueva.
    /// </summary>
    public static Track? TargetTrack(Sequence sequence, Track? row, Time at, Time duration)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        Time end = at + duration;
        bool Free(Track t) => t is { Kind: TrackKind.Audio, Locked: false } && !t.Clips.Exists(c => c.Start < end && c.End > at);
        return row is not null && Free(row) ? row : sequence.AudioTracks.FirstOrDefault(Free);
    }

    /// <summary>
    /// Copia el WAV a <paramref name="folder"/>\<see cref="Folder"/>. Si cambia el sonido de un paquete,
    /// mantiene el que ya usan otros clips y busca un nombre libre.
    /// </summary>
    public static string CopyInto(PackageSound sound, string folder)
    {
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (Path.GetFileName(sound.CopyName) != sound.CopyName || !sound.CopyName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("El nombre de la copia del sonido no es válido.");
        }

        string directory = Directory.CreateDirectory(Path.Combine(folder, Folder)).FullName;
        string stem = Path.GetFileNameWithoutExtension(sound.CopyName);
        using FileStream input = File.OpenRead(sound.FilePath);
        string? pending = null;
        try
        {
            for (int n = 1; n <= 1000; n++)
            {
                string name = n == 1 ? sound.CopyName : FormattableString.Invariant($"{stem} ({n}).wav");
                string target = Path.Combine(directory, name);
                if (!Path.Exists(target))
                {
                    if (pending is null)
                    {
                        string temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.parcial");
                        using FileStream output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write);
                        pending = temporary;
                        input.Position = 0;
                        input.CopyTo(output);
                    }

                    try
                    {
                        File.Move(pending, target, overwrite: false);
                        pending = null;
                        return target;
                    }
                    catch (IOException) when (Path.Exists(target))
                    {
                        // Otra importación publicó su copia mientras escribíamos. También se compara.
                    }
                }

                if (SameContent(input, target))
                {
                    return target;
                }
            }

            throw new IOException("No se encontró un nombre libre para el sonido.");
        }
        finally
        {
            if (pending is not null)
            {
                File.Delete(pending);
            }
        }
    }

    private static bool SameContent(FileStream input, string target)
    {
        try
        {
            if ((File.GetAttributes(target) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                return false;
            }

            // En Windows el destino de File.Move ya se ve mientras el renombrado aún conserva un
            // identificador con permiso DELETE. Compartirlo permite comparar la copia recién publicada
            // desde otra instancia sin admitir escritores ni confundir esa ventana con otro sonido.
            using FileStream previous = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (previous.Length != input.Length)
            {
                return false;
            }

            Span<byte> source = stackalloc byte[4096];
            Span<byte> copy = stackalloc byte[4096];
            input.Position = 0;
            int count;
            while ((count = input.Read(source)) > 0)
            {
                previous.ReadExactly(copy[..count]);
                if (!source[..count].SequenceEqual(copy[..count]))
                {
                    return false;
                }
            }

            return previous.Position == previous.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Un archivo en uso o que no se puede comprobar se conserva intacto.
            return false;
        }
    }
}
