using Rodaje.Analysis.Speech;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Analysis.Tests;

public sealed class SpeakerAnalysisTests
{
    private static SpokenWord[] Words(int count) => [.. Enumerable.Range(0, count).Select(i => new SpokenWord
    {
        Text = "turno", Start = Time.FromSeconds(i * 1.5), End = Time.FromSeconds(i * 1.5 + 1), ParagraphStart = true,
    })];

    private static float[] Signal(int rate, int channels, params int[] notes)
    {
        int stride = rate * 3 / 2;
        var audio = new float[stride * channels * notes.Length];
        for (int i = 0; i < notes.Length; i++)
        {
            for (int j = 0; j < rate; j++)
            {
                double phase = 2 * Math.PI * notes[i] * j / rate;
                float sample = (float)((0.2 + i * 0.03) * (Math.Sin(phase) + 0.25 * Math.Sin(3 * phase)));
                audio.AsSpan((i * stride + j) * channels, channels).Fill(sample);
            }
        }

        return audio;
    }

    [Theory]
    [InlineData(16_000, 1)]
    [InlineData(48_000, 2)]
    public void Uneven_blocks_retain_recurring_voices_and_ignore_silence(int rate, int channels)
    {
        float[] audio = Signal(rate, channels, 111, 252, 0, 114, 248, 250, 110);
        var analysis = new SpeakerAnalysis(Words(7), rate, channels);
        for (int i = 0; i < audio.Length; i += 397 * channels)
        {
            analysis.Push(audio.AsSpan(i, Math.Min(audio.Length - i, 397 * channels)));
        }

        var turns = analysis.Group();
        Assert.Equal([0, 1, 3, 4, 5, 6], turns.Select(s => s.FirstWord));
        Assert.Equal([1, 2, 1, 2, 2, 1], turns.Select(s => s.Group));
        Assert.All(analysis.Group(1), s => Assert.Equal(1, s.Group));
        Assert.Equal(turns, analysis.Group(2));
        Assert.Throws<InvalidOperationException>(() => analysis.Push(audio));
    }

    [Fact]
    public void Silence_or_non_finite_samples_never_invent_a_speaker()
    {
        var analysis = new SpeakerAnalysis(Words(2), 16_000, 1);
        analysis.Push(new float[16_000]);
        analysis.Push(Enumerable.Repeat(float.NaN, 24_000).ToArray());
        Assert.Empty(analysis.Group());
        Assert.Empty(analysis.Group(2));
    }

    [Fact]
    public void Only_one_distinct_voice_does_not_get_split_to_reach_a_quota()
    {
        var analysis = new SpeakerAnalysis(Words(1), 16_000, 1);
        analysis.Push(Signal(16_000, 1, 150));
        Assert.Equal(1, Assert.Single(analysis.Group(6)).Group);
        Assert.Throws<OperationCanceledException>(() => analysis.Group(2, new CancellationToken(canceled: true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => analysis.Group(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeakerAnalysis(Words(1), 44_100, 1));
    }
}
