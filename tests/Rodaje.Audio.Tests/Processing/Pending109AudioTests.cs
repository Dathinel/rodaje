using Rodaje.Audio.Processing;

namespace Rodaje.Audio.Tests.Processing;

public sealed class Pending109AudioTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Restaurar_el_compresor_restaura_tambien_la_escucha_retrasada(bool sidechain)
    {
        var stage = new EqualizerCompressorStage(null, new CompressorSettings(-20, 4, 10, 100, 0, 0) { LookaheadMs = 5 })
        { Bypass = !sidechain, ListenSidechain = sidechain };
        float[] a = [.. Enumerable.Range(0, 2000).Select(i => (float)(i * 0.0001))];
        stage.Process(a, a);
        double[] state = new double[stage.StateLength];
        stage.SaveState(state);
        float[] input = Enumerable.Repeat(0.7f, 2000).ToArray();
        float[] expected = (float[])input.Clone();
        stage.Process(expected, input);
        stage.LoadState(state);
        stage.Process(input, Enumerable.Repeat(0.7f, 2000).ToArray());
        Assert.Equal(expected, input);
    }

    [Fact]
    public void La_reverb_conserva_la_potencia_del_ruido_blanco_segun_su_normalizacion()
    {
        var stage = new ReverbStage(new ReverbSettings(0, 0.5, 1.6, 20000, 1, 0, 1), 48000);
        var random = new Random(109);
        float[] samples = new float[48000 * 8 * 2];
        double inputPower = 0;
        for (int i = 0; i < samples.Length; i += 2)
        {
            samples[i] = samples[i + 1] = (float)((random.NextDouble() - 0.5) * 0.2);
            if (i >= 48000 * 2 * 2) inputPower += samples[i] * samples[i];
        }
        stage.Process(samples, default);
        double outputPower = 0;
        for (int i = 48000 * 2 * 2; i < samples.Length; i += 2) outputPower += samples[i] * samples[i];
        Assert.InRange(Math.Sqrt(outputPower / inputPower), 0.85, 1.15);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bajar_drive_no_reutiliza_historia_saturada_con_la_escala_anterior(bool restore)
    {
        var settings = new SaturationSettings(36, 0, 20000, 0, 1);
        var stage = new SaturationStage(settings, 48000);
        stage.Process(Enumerable.Repeat(0.1f, 4000).ToArray(), default);
        double[] state = new double[stage.StateLength];
        stage.SaveState(state);
        stage.Configure(settings with { DriveDb = 0 });
        if (restore) stage.LoadState(state);
        float[] next = [0.1f, 0.1f, 0.1f, 0.1f];
        stage.Process(next, default);
        Assert.All(next, value => Assert.InRange(Math.Abs(value - 0.1), 0, 0.01));
    }

    [Theory]
    [InlineData(1, 1, 20000, 0.03)]
    [InlineData(1, 1, 2000, 0.03)]
    [InlineData(0, 0, 2000, 0.03)]
    [InlineData(0, 1, 20000, 0.15)] // Otra curva da otro nivel en la cresta; lo que no puede es caer a cero (0,38).
    public void Cambiar_drive_o_caracter_a_mitad_de_onda_no_da_un_chasquido(double before, double after, double toneHz, double limit)
    {
        var settings = new SaturationSettings(6, before, toneHz, 0, 1);
        var stage = new SaturationStage(settings, 48000);
        // 100 Hz: 480 muestras por ciclo; se corta en la cresta, donde un salto a cero se oye más.
        float[] wave = [.. Enumerable.Range(0, 4800 + 120 + 8).SelectMany(i => Enumerable.Repeat((float)(0.5 * Math.Sin(2 * Math.PI * i / 480)), 2))];
        Span<float> first = wave.AsSpan(0, (4800 + 120) * 2), next = wave.AsSpan(first.Length);
        stage.Process(first, default);
        float last = first[^2];
        Assert.True(Math.Abs(last) > 0.2);

        stage.Configure(settings with { DriveDb = 6.5, Character = after });
        stage.Process(next, default);

        Assert.InRange(Math.Abs(next[0] - last), 0, limit);
    }
}
