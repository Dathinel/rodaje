namespace Rodaje.App.Views.Analysis;

internal enum NoiseMonitor { Clean, Original, Removed }

/// <summary>Preescucha estéreo en bucle. El cambio de mezcla conserva la posición y suaviza el salto durante 5 ms.</summary>
internal sealed class NoisePreviewSignal
{
    internal const int FadeFrames = NoiseReduction.SampleRate / 200;
    private readonly float[] _original;
    private readonly float[] _clean;
    private readonly float _gain;
    private int _position;
    private volatile NoiseMonitor _mode;
    private volatile float _limit;
    private bool _started;
    private float _direct;
    private float _processed;
    private float _targetDirect;
    private float _targetProcessed;
    private int _fade;

    public NoisePreviewSignal(float[] original, float[] clean)
    {
        if (original.Length != clean.Length || original.Length % NoiseReduction.Channels != 0)
        {
            throw new ArgumentException("La preescucha requiere dos tramos estéreo de la misma duración.", nameof(clean));
        }

        _original = original;
        _clean = clean;
        // En contrafase el residuo puede llegar al doble del nivel de entrada. Una sola ganancia para las tres
        // escuchas y ambos canales evita saturación, saltos de volumen y amplificar un residuo casi inaudible.
        double peak = 1;
        for (int i = 0; i < original.Length; i++)
        {
            double a = Finite(original[i]);
            double b = Finite(clean[i]);
            peak = Math.Max(peak, Math.Max(Math.Abs(a - b), Math.Max(Math.Abs(a), Math.Abs(b))));
        }

        _gain = (float)(1 / peak);
    }

    public bool IsEmpty => _original.Length == 0;

    public NoiseMonitor Mode { set => _mode = value; }

    public double ReductionDb { set => _limit = NoiseReduction.OriginalLevel(value); }

    private static float Finite(float sample) => float.IsFinite(sample) ? sample : 0;

    public int Read(Span<float> interleaved)
    {
        int frames = interleaved.Length / NoiseReduction.Channels;
        if (IsEmpty || frames == 0)
        {
            interleaved.Clear();
            return 0;
        }

        float limit = _limit;
        // B reproduce la mezcla que se guarda. C es A - B, incluida la intensidad elegida.
        (float direct, float processed) = _mode switch
        {
            NoiseMonitor.Original => (1f, 0f),
            NoiseMonitor.Removed => (1 - limit, limit - 1),
            _ => (limit, 1 - limit),
        };
        if (!_started || direct != _targetDirect || processed != _targetProcessed)
        {
            (_targetDirect, _targetProcessed) = (direct, processed);
            if (!_started)
            {
                (_direct, _processed) = (direct, processed);
                _started = true;
            }
            else
            {
                _fade = FadeFrames;
            }
        }

        int index = 0;
        for (int i = 0; i < frames; i++)
        {
            if (_fade > 0)
            {
                _direct += (_targetDirect - _direct) / _fade;
                _processed += (_targetProcessed - _processed) / _fade;
                _fade--;
            }

            if (_position == _clean.Length) _position = 0;
            for (int c = 0; c < NoiseReduction.Channels; c++, _position++)
            {
                float a = Finite(_original[_position]) * _gain;
                float b = Finite(_clean[_position]) * _gain;
                interleaved[index++] = Math.Clamp((_direct * a) + (_processed * b), -1f, 1f);
            }
        }

        interleaved[index..].Clear();
        return frames;
    }
}
