using System.Runtime.ExceptionServices;
using Rodaje.Core.Timing;
using Rodaje.Media;
using Rodaje.Media.Probe;
using Rodaje.Media.Video;

namespace Rodaje.App.Views.Analysis;

/// <summary>Lectura en tramos consecutivos. Solo se guardan 576 bytes de luz por muestra, nunca los fotogramas completos.</summary>
internal static class MontageMotion
{
    // Hasta cuatro segundos entre peticiones ThumbnailDecoder recorre igualmente los cuadros intermedios.
    // En ese caso conviene guardar también las muestras que podría necesitar la segunda pasada (como mucho 4800).
    internal static int Spacing(int stride, double step, bool guide) => !guide && step * stride <= 4 ? 1 : stride;

    internal static byte[]?[] Read(MontageSource source, int count, double step, int spacing, Action<double> report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var samples = new byte[]?[count];
        // Incluir también la última muestra cuando la duración no sea múltiplo del paso.
        int length = 1 + (int)Math.Ceiling((count - 1) / (double)spacing);
        var parts = Partition(source, length, step * spacing, token);
        int completed = 0;
        var gate = new Lock();
        void ReadPart(int part)
        {
            token.ThrowIfCancellationRequested();
            using var decoder = ThumbnailDecoder.Open(source.Media.Path);
            for (int i = parts[part]; i < parts[part + 1]; i++)
            {
                token.ThrowIfCancellationRequested();
                int position = Math.Min(count - 1, i * spacing);
                samples[position] = Sample(decoder, source.In + Time.FromSeconds(position * step), token);
                lock (gate)
                {
                    completed++;
                    if (completed % 8 == 0 || completed == length) report((double)completed / length);
                }
            }
        }

        if (parts.Length == 2)
        {
            ReadPart(0);
        }
        else
        {
            try
            {
                Parallel.For(0, parts.Length - 1, new ParallelOptions { CancellationToken = token }, ReadPart);
            }
            catch (AggregateException ex) when (ex.InnerException is { } error)
            {
                // La vista reconoce los errores concretos del medio y la cancelación.
                token.ThrowIfCancellationRequested();
                ExceptionDispatchInfo.Throw(error);
            }
        }

        token.ThrowIfCancellationRequested();
        return samples;
    }

    private static int[] Partition(MontageSource source, int length, double period, CancellationToken token)
    {
        // Cada lector de miniaturas ya usa hasta cuatro hilos. No multiplicar la memoria del decodificador en UHD.
        var media = source.Media;
        int parts = Math.Min(Math.Clamp(Environment.ProcessorCount / 4, 1, 3), length / 80);
        if (parts < 2 || media.Width <= 0 || media.Height <= 0 || (long)media.Width * media.Height > 1920 * 1080
            || media.Path.StartsWith(@"\\", StringComparison.Ordinal)) return [0, length];

        KeyframeIndex? keys = null;
        // Con muestras separadas el lector ya busca cada una. Para dividir una lectura continua se necesitan
        // los fotogramas clave. Si obtenerlos exige recorrer varios GB o mucho material sin usar, sigue en serie.
        if (period <= 4)
        {
            try
            {
                if (media.Duration.ToSeconds() > source.Seconds * 2 || new FileInfo(media.Path).Length > 1_073_741_824)
                    return [0, length];
                keys = KeyframeIndex.Read(media.Path, cancellationToken: token);
            }
            catch (Exception ex) when (ex is MediaException or IOException or UnauthorizedAccessException or OverflowException)
            {
                token.ThrowIfCancellationRequested();
                return [0, length];
            }
        }

        var boundaries = new List<int> { 0 };
        for (int i = 1; i < parts; i++)
        {
            int first = i * length / parts;
            if (keys is not null)
            {
                // Al empezar justo después de un fotograma clave no se repite su GOP anterior.
                var target = source.In + Time.FromSeconds(first * period);
                if (keys.AtOrBefore(target.ToFrames(keys.FrameRate)) is not { } key) continue;
                double offset = (Time.FromFrames(key, keys.FrameRate) - source.In).ToSeconds();
                first = (int)Math.Ceiling(offset / period);
            }

            if (first - boundaries[^1] >= 40 && first < length) boundaries.Add(first);
        }

        boundaries.Add(length);
        return [.. boundaries];
    }

    internal static byte[]? Sample(ThumbnailDecoder decoder, Time at, CancellationToken token)
    {
        if (decoder.Decode(at, 54, token) is not { } frame) return null;
        byte[] current = new byte[32 * 18];
        for (int i = 0; i < current.Length; i++)
        {
            int pixel = (((i / 32 * frame.Height / 18) * frame.Width) + (i % 32 * frame.Width / 32)) * 4;
            current[i] = (byte)((frame.Pixels[pixel] + (frame.Pixels[pixel + 1] * 2) + frame.Pixels[pixel + 2]) / 4);
        }

        return current;
    }
}
