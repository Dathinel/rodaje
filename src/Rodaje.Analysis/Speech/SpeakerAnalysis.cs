using Rodaje.Analysis.Dsp;
using Rodaje.Core.Model;

namespace Rodaje.Analysis.Speech;

/// <summary>Tramo en palabras del medio. El número empieza en 1 y solo tiene sentido dentro de este análisis.</summary>
public readonly record struct SpeakerSpan(int FirstWord, int Count, int Group, bool NeedsReview);

/// <summary>
/// Agrupa voces de una transcripción por sus rasgos acústicos. Recibe el origen desde el instante cero, a 16 o
/// 48 kHz. No reconoce identidades ni separa dos voces simultáneas. Conserva estadísticas por tramo, nunca el medio.
/// </summary>
public sealed class SpeakerAnalysis : IAudioAnalyzer
{
    public const int MaxGroups = 6;
    private const int Rate = 16_000;
    private const int Frame = 512;
    private const int Hop = 240;
    private const int Bands = 24;
    private const int Coefficients = 14;
    private const int MaxFramesPerWindow = 256;
    private readonly record struct Window(int FirstWord, int Count, long Start, long End);

    private readonly List<Window> _windows = [];
    private readonly List<VoiceSample> _samples = [];
    private readonly Fft _fft = new(Frame);
    private readonly float[] _input = new float[Frame];
    private readonly float[] _real = new float[Frame];
    private readonly float[] _imaginary = new float[Frame];
    private readonly float[] _hann = new float[Frame];
    private readonly int[] _bins = new int[Bands + 2];
    private readonly float[] _cosines = new float[Bands * Coefficients];
    private readonly float[] _features = new float[Coefficients * MaxFramesPerWindow];
    private readonly double[] _energies = new double[MaxFramesPerWindow];
    private readonly double[] _pitch = new double[MaxFramesPerWindow];
    private readonly int _decimation;
    private long _position;
    private int _at;
    private int _filled;
    private int _frames;
    private int _phase;
    private float _sum;
    private bool _finished;

    public int SampleRate { get; }
    public int Channels { get; }

    public SpeakerAnalysis(IReadOnlyList<SpokenWord> words, int sampleRate, int channels)
    {
        ArgumentNullException.ThrowIfNull(words);
        AnalyzerGuard.Check(sampleRate, channels);
        if (sampleRate is not (Rate or 48_000))
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "Se requiere audio a 16 o 48 kHz.");
        }

        SampleRate = sampleRate;
        Channels = channels;
        _decimation = sampleRate / Rate;
        MakeWindows(words);
        for (int i = 0; i < Frame; i++)
        {
            _hann[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Frame - 1)));
        }

        // Filtros triangulares de 70 a 6900 Hz espaciados en la escala mel.
        for (int i = 0; i < _bins.Length; i++)
        {
            double hz = 770 * Math.Pow(7600.0 / 770, (double)i / (Bands + 1)) - 700;
            _bins[i] = (int)Math.Round(hz * Frame / Rate);
        }

        for (int c = 0; c < Coefficients; c++)
        {
            for (int b = 0; b < Bands; b++)
            {
                _cosines[c * Bands + b] = (float)(Math.Sqrt(2.0 / Bands) * Math.Cos(Math.PI * (c + 1) * (b + 0.5) / Bands));
            }
        }
    }

    private void MakeWindows(IReadOnlyList<SpokenWord> words)
    {
        for (int first = 0; first < words.Count;)
        {
            long start = words[first].Start.ToSamples(Rate);
            long end = words[first].End.ToSamples(Rate);
            int next = first + 1;
            while (next < words.Count)
            {
                long at = words[next].Start.ToSamples(Rate);
                // Evitar juntar dos respuestas separadas por un silencio. Una frase larga aporta varios votos.
                if (words[next].ParagraphStart || at - end >= Rate * 0.36 || at - start >= Rate * 2.5)
                {
                    end = Math.Min(end, at);
                    break;
                }

                end = Math.Max(end, words[next++].End.ToSamples(Rate));
            }

            if (end > start)
            {
                _windows.Add(new Window(first, next - first, start, end));
            }

            first = next;
        }
    }

    public void Push(ReadOnlySpan<float> interleaved)
    {
        if (_finished) throw new InvalidOperationException("El análisis de hablantes ya terminó.");
        AnalyzerGuard.CheckFrames(interleaved, Channels);
        int count = interleaved.Length / Channels;
        for (int i = 0; i < count && _at < _windows.Count; i++)
        {
            float mono = AnalyzerGuard.Mono(interleaved, i, Channels);
            _sum += float.IsFinite(mono) ? Math.Clamp(mono, -1f, 1f) : 0;
            if (++_phase < _decimation) continue;
            float sample = _sum / _decimation;
            _phase = 0;
            _sum = 0;
            long position = _position++;
            Window window = _windows[_at];
            if (position < window.Start) continue;
            if (_frames < MaxFramesPerWindow)
            {
                _input[_filled++] = sample;
                if (_filled == Frame)
                {
                    Measure();
                    _input.AsSpan(Hop).CopyTo(_input);
                    _filled -= Hop;
                }
            }

            if (_position >= window.End)
            {
                CompleteWindow(window);
                _at++;
            }
        }
    }

    /// <summary>Agrupa después de la última entrega. Se puede probar otro número de voces sin decodificar otra vez. Cero lo estima.</summary>
    public IReadOnlyList<SpeakerSpan> Group(int speakers = 0, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(speakers);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speakers, MaxGroups);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_finished && _at < _windows.Count && _windows[_at].End - _position <= Rate / 4)
        {
            CompleteWindow(_windows[_at]);
        }

        _finished = true;
        return SpeakerClusters.Group(_samples, speakers, cancellationToken);
    }

    private void Measure()
    {
        double energy = 0;
        float average = 0;
        foreach (float sample in _input) average += sample;
        average /= Frame;
        for (int i = 0; i < Frame; i++)
        {
            float x = _input[i] - average;
            _real[i] = x;
            energy += x * x;
        }

        if (energy < Frame * 1e-8) return;
        double pitch = Pitch(_real);
        if (pitch == 0) return;
        _pitch[_frames] = pitch;
        _energies[_frames] = energy;

        for (int i = 0; i < Frame; i++) _real[i] *= _hann[i];
        Array.Clear(_imaginary);
        _fft.Forward(_real, _imaginary);
        for (int i = 0; i <= Frame / 2; i++) _real[i] = _real[i] * _real[i] + _imaginary[i] * _imaginary[i];
        Span<float> logPower = stackalloc float[Bands];
        for (int b = 0; b < Bands; b++)
        {
            int left = _bins[b], peak = _bins[b + 1], right = _bins[b + 2];
            float power = 0;
            for (int i = left + 1; i <= peak; i++) power += _real[i] * (i - left) / (peak - left);
            for (int i = peak + 1; i < right; i++) power += _real[i] * (right - i) / (right - peak);
            logPower[b] = (float)Math.Log(power + energy * 1e-5);
        }

        // Coeficientes cepstrales mel sin el primero (energía global): el volumen no identifica una voz.
        for (int c = 0; c < Coefficients; c++)
        {
            float sum = 0;
            for (int b = 0; b < Bands; b++) sum += logPower[b] * _cosines[c * Bands + b];
            _features[_frames * Coefficients + c] = sum;
        }

        _frames++;
    }

    // Primer máximo convincente de autocorrelación normalizada. La zona no periódica no aporta huella vocal.
    private static double Pitch(ReadOnlySpan<float> frame)
    {
        Span<double> x = stackalloc double[Frame / 2];
        Span<double> squares = stackalloc double[Frame / 2 + 1];
        squares[0] = 0;
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = frame[2 * i] + frame[2 * i + 1];
            squares[i + 1] = squares[i] + x[i] * x[i];
        }

        Span<double> scores = stackalloc double[122];
        double best = 0;
        for (int lag = 19; lag < scores.Length; lag++)
        {
            double dot = 0;
            for (int i = lag; i < x.Length; i++) dot += x[i] * x[i - lag];
            scores[lag] = dot / Math.Sqrt(squares[x.Length - lag] * (squares[^1] - squares[lag]) + 1e-20);
            if (lag is > 19 and < 121) best = Math.Max(best, scores[lag]);
        }

        for (int lag = 20; lag <= 120; lag++)
        {
            if (scores[lag] >= Math.Max(0.52, best * 0.9) && scores[lag] >= scores[lag - 1] && scores[lag] > scores[lag + 1])
            {
                return 8000.0 / lag;
            }
        }

        return 0;
    }

    private void CompleteWindow(Window window)
    {
        if (_frames >= 5)
        {
            double peak = 0;
            for (int i = 0; i < _frames; i++) peak = Math.Max(peak, _energies[i]);
            double floor = peak * 0.002;
            var values = new double[Coefficients * 2 + 1];
            int kept = 0;
            for (int i = 0; i < _frames; i++)
            {
                if (_energies[i] < floor) continue;
                _pitch[kept++] = _pitch[i];
                for (int c = 0; c < Coefficients; c++)
                {
                    double x = _features[i * Coefficients + c];
                    values[c] += x;
                    values[Coefficients + c] += x * x;
                }
            }

            if (kept >= 5)
            {
                Array.Sort(_pitch, 0, kept);
                for (int c = 0; c < Coefficients; c++)
                {
                    double mean = values[c] / kept;
                    double variance = values[Coefficients + c] / kept - mean * mean;
                    double weight = c < 3 ? 0.55 : 1;
                    values[c] = mean * weight;
                    values[Coefficients + c] = Math.Sqrt(Math.Max(0, variance)) * 0.6 * weight;
                }

                values[^1] = 10 * Math.Log(_pitch[kept / 2]);
                _samples.Add(new VoiceSample(window.FirstWord, window.Count, values, kept));
            }
        }

        _frames = _filled = 0;
    }
}
