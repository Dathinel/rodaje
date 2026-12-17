using Rodaje.Audio;
using Rodaje.Core.Timing;
using Rodaje.Media.Audio;

namespace Rodaje.App.Views.Analysis;

/// <summary>
/// Preescucha del original, el audio limpio o solo lo eliminado, en bucle y con salida independiente.
/// </summary>
internal sealed partial class NoisePreview : IAudioSampleSource, IDisposable
{
    public static readonly Time Length = Time.FromSeconds(15);

    private readonly NoisePreviewSignal _signal;
    private IAudioOutput? _output;

    private NoisePreview(float[] original, float[] clean)
    {
        _signal = new NoisePreviewSignal(original, clean);
    }

    /// <summary>Lee <see cref="Length"/> desde <paramref name="sourceTime"/> (tiempo del medio) del original y del limpio.</summary>
    public static NoisePreview Load(CleanAudio clean, Time sourceTime)
    {
        ArgumentNullException.ThrowIfNull(clean);
        Time from = Time.Min(Time.Max(clean.Offset, sourceTime), clean.Offset + clean.Duration - Time.FromSeconds(1));
        from = Time.Max(clean.Offset, from);
        long firstFrame = (from - clean.Offset).ToSamples(NoiseReduction.SampleRate);
        int frames = (int)Math.Min(Length.ToSamples(NoiseReduction.SampleRate), clean.Frames - firstFrame);
        float[] processed = NoiseReduction.Wav.Read(clean.Path, NoiseReduction.Channels, firstFrame, Math.Max(0, frames));
        var original = new float[processed.Length];
        using (AudioDecoder decoder = AudioDecoder.Open(clean.SourcePath))
        {
            decoder.Seek(from);
            int done = 0;
            while (done < original.Length)
            {
                int got = decoder.Read(original.AsSpan(done));
                if (got == 0)
                {
                    break;
                }

                done += got * NoiseReduction.Channels;
            }
        }

        return new NoisePreview(original, processed);
    }

    public bool IsPlaying => _output is not null;

    public NoiseMonitor Mode { set => _signal.Mode = value; }

    /// <summary>Reducción en dB (≥ <see cref="NoiseReduction.MaxReductionDb"/>: sin límite).</summary>
    public double ReductionDb
    {
        set => _signal.ReductionDb = value;
    }

    /// <summary>Empieza a sonar; <c>false</c> (con el motivo) si no hay salida de audio.</summary>
    public bool Play(out string? problem)
    {
        problem = null;
        if (_output is not null || _signal.IsEmpty)
        {
            return _output is not null;
        }

        IAudioOutput output = AudioOutput.Open(this);
        if (!output.HasDevice)
        {
            problem = output.FallbackReason;
            output.Dispose();
            return false;
        }

        _output = output;
        output.Clock.Start();
        return true;
    }

    public void Stop()
    {
        IAudioOutput? output = Interlocked.Exchange(ref _output, null);
        if (output is not null)
        {
            output.Clock.Pause();
            output.Dispose();
        }
    }

    public int Read(Span<float> interleaved) => _signal.Read(interleaved);

    public void Dispose() => Stop();
}
