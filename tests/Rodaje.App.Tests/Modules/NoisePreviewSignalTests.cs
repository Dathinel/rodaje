using Rodaje.App.Views.Analysis;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Modules;

public sealed class NoisePreviewSignalTests
{
    [FfmpegFact]
    public void La_escucha_limpia_es_la_mezcla_del_WAV_final_y_c_solo_oye_la_diferencia()
    {
        using var folder = new TempDirectory();
        const int frames = 48_000;
        string source = Path.Combine(folder.Path, "origen.wav");
        string clean = Path.Combine(folder.Path, "limpio.wav");
        float[] a = [.. Enumerable.Range(0, frames * 2).Select(i => 0.4f * MathF.Sin(i * 0.01f))];
        float[] b = [.. Enumerable.Range(0, frames * 2).Select(i => 0.3f * MathF.Cos(i * 0.02f))];
        NoiseReduction.Wav.Write(source, 2, 48_000, frames, (at, count) => a.AsSpan((int)at, count));
        NoiseReduction.Wav.Write(clean, 2, 48_000, frames, (at, count) => b.AsSpan((int)at, count));
        var clip = new CleanAudio(clean, source, Time.Zero, Time.FromSeconds(1), frames);
        float[] saved = NoiseReduction.Wav.Read(NoiseReduction.Final(clip, 12), 2, 0, frames);
        var listen = new float[a.Length];
        var removed = new float[a.Length];
        new NoisePreviewSignal(a, b) { ReductionDb = 12 }.Read(listen);
        new NoisePreviewSignal(a, b) { ReductionDb = 12, Mode = NoiseMonitor.Removed }.Read(removed);
        Assert.True(Enumerable.Range(0, a.Length).Max(i => Math.Abs(saved[i] - listen[i])) < 1e-4);
        Assert.True(Enumerable.Range(0, a.Length).Max(i => Math.Abs(a[i] - saved[i] - removed[i])) < 1e-4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(19)]
    [InlineData(47)]
    [InlineData(48)]
    public void Limpio_mas_eliminado_reconstruye_ambos_canales(double reduction)
    {
        float[] original = [0.45f, -0.3f, 0.1f, 0.02f];
        float[] clean = [0.25f, -0.2f, 0.1f, -0.05f];
        float[] Play(NoiseMonitor mode)
        {
            var signal = new NoisePreviewSignal(original, clean) { Mode = mode, ReductionDb = reduction };
            var result = new float[12];
            Assert.Equal(6, signal.Read(result));
            return result;
        }

        float[] a = Play(NoiseMonitor.Original);
        float[] b = Play(NoiseMonitor.Clean);
        float[] c = Play(NoiseMonitor.Removed);
        double limit = reduction >= 48 ? 0 : Math.Pow(10, -reduction / 20);
        for (int i = 0; i < a.Length; i++)
        {
            int source = i % original.Length;
            Assert.Equal(original[source], a[i]);
            Assert.Equal((limit * original[source]) + ((1 - limit) * clean[source]), b[i], 6);
            Assert.Equal(a[i], b[i] + c[i], 6);
            if (original[source] == clean[source]) Assert.Equal(0, c[i]);
        }
    }

    [Fact]
    public void Picos_en_contrafase_usan_la_misma_atenuacion_sin_saturar_ni_cambiar_el_balance()
    {
        float[] original = [1, 0.5f, -1, -0.5f];
        float[] clean = [-1, 0.5f, 1, -0.5f];
        float[] samples = new float[4];
        var removed = new NoisePreviewSignal(original, clean) { Mode = NoiseMonitor.Removed };
        removed.Read(samples);
        Assert.Equal([1f, 0f, -1f, 0f], samples);
        new NoisePreviewSignal(original, clean) { Mode = NoiseMonitor.Original }.Read(samples);
        Assert.Equal([0.5f, 0.25f, -0.5f, -0.25f], samples);
        new NoisePreviewSignal(original, clean).Read(samples);
        Assert.Equal([-0.5f, 0.25f, 0.5f, -0.25f], samples);
        Assert.Equal([1f, 0.5f, -1f, -0.5f], original);
        Assert.Equal([-1f, 0.5f, 1f, -0.5f], clean);
    }

    [Fact]
    public void Cambiar_de_modo_durante_la_escucha_no_reinicia_el_bucle_y_suaviza_el_salto()
    {
        var signal = new NoisePreviewSignal([1, -1, 0.7f, -0.7f], [0, 0, 0, 0]);
        var first = new float[2];
        signal.Read(first);
        Assert.Equal([0f, 0f], first);
        signal.Mode = NoiseMonitor.Removed;
        signal.Read(first);
        Assert.InRange(first[0], 0.0001f, 0.01f);
        Assert.Equal(-first[0], first[1]);
        var rest = new float[(NoisePreviewSignal.FadeFrames - 1) * 2];
        signal.Read(rest);
        Assert.Equal(1f, rest[^2], 6);
        signal.Read(first);
        Assert.Equal(0.7f, first[0], 6);
        signal.ReductionDb = 0;
        signal.Read(new float[NoisePreviewSignal.FadeFrames * 2]);
        signal.Read(first);
        Assert.Equal([0f, 0f], first);
    }

    [Fact]
    public void Un_tramo_vacio_o_no_finito_nunca_manda_basura_al_dispositivo()
    {
        float[] result = [1, 2, 3];
        Assert.Equal(0, new NoisePreviewSignal([], []).Read(result));
        Assert.Equal([0f, 0f, 0f], result);
        var signal = new NoisePreviewSignal([float.NaN, float.PositiveInfinity], [float.NegativeInfinity, 0.25f]) { Mode = NoiseMonitor.Removed };
        Assert.Equal(1, signal.Read(result));
        Assert.Equal([0f, -0.25f, 0f], result);
        Assert.Throws<ArgumentException>(() => new NoisePreviewSignal([1, 1], []));
        Assert.Throws<ArgumentException>(() => new NoisePreviewSignal([1], [1]));
    }
}
