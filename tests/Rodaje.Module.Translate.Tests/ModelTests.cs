using System.Diagnostics;
using System.Text.Json;
using Rodaje.Module.Translate.Translation;
using Xunit.Abstractions;

namespace Rodaje.Module.Translate.Tests;

/// <summary>Comparte los pesos entre las pruebas de esta clase y los libera antes de iniciar otro proceso con Qwen.</summary>
public sealed class QwenFixture : IDisposable
{
    private LlamaGenerator? _model;

    internal async Task<LlamaGenerator> LoadAsync() =>
        _model ??= await LlamaGenerator.LoadAsync(ModelFactAttribute.ModelPath!, "auto", 0, -1, CancellationToken.None);

    public void Dispose() => _model?.Dispose();
}

/// <summary>Qwen3-4B de verdad, en el proceso de la prueba: frases conocidas y la velocidad de la fase 7.</summary>
[Collection("Qwen")]
public sealed class ModelTests(ITestOutputHelper output, QwenFixture fixture) : IClassFixture<QwenFixture>
{
    private static TranslationRequest Request(IEnumerable<string> texts, string source, string target) =>
        TranslationRequest.Parse(RequestTests.Json(JsonSerializer.Serialize(new
        {
            source,
            target,
            segments = texts.Select((t, i) => new { id = $"clip-{i}", text = t }),
        })));

    [ModelFact]
    public async Task Known_spanish_phrases_come_out_in_english_with_their_key_words()
    {
        LlamaGenerator model = await fixture.LoadAsync();
        TranslationResult r = await new SubtitleTranslator(model)
            .TranslateAsync(Request(Corpus.KnownPhrases.Select(p => p.Spanish), "es", "en"), null, CancellationToken.None);
        List<string> misses = [];
        for (int i = 0; i < Corpus.KnownPhrases.Count; i++)
        {
            string english = r.Segments[i].Text.Replace('\n', ' ').ToLowerInvariant();
            output.WriteLine($"{Corpus.KnownPhrases[i].Spanish} → {english}");
            foreach (string[] group in Corpus.KnownPhrases[i].English)
            {
                if (!group.Any(w => english.Contains(w, StringComparison.Ordinal)))
                {
                    misses.Add($"«{english}» sin {string.Join('/', group)}");
                }
            }
        }

        output.WriteLine($"Dispositivo: {r.Device}");
        Assert.Empty(r.Untranslated);
        Assert.True(misses.Count <= 1, string.Join("; ", misses));
    }

    [ModelFact]
    public async Task Independent_prompts_keep_their_language_and_token_limit()
    {
        LlamaGenerator model = await fixture.LoadAsync();
        TranslationLanguage es = Languages.Find("es")!;
        TranslationLanguage en = Languages.Find("en")!;
        GenerationRequest[] prompts =
        [
            new(Prompt.Single("Gracias por ver este video.", es, en), 1),
            new(Prompt.Single("Gracias por ver este video.", es, en), 64),
            new(Prompt.Single("See you tomorrow.", en, es), 64),
            new(Prompt.Single("El gato está durmiendo.", es, en), 64),
        ];
        Generation[] result = await model.GenerateAsync(prompts, CancellationToken.None);
        Assert.True(result[0].HitLimit);
        Assert.All(result[1..], answer => Assert.False(answer.HitLimit));
        Assert.Contains("video", result[1].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("mañana", result[2].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cat", result[3].Text, StringComparison.OrdinalIgnoreCase);
    }

    [ModelFact]
    public async Task Combined_token_limits_over_context_size_are_split_without_cutting()
    {
        LlamaGenerator model = await fixture.LoadAsync();
        TranslationLanguage es = Languages.Find("es")!;
        TranslationLanguage en = Languages.Find("en")!;
        GenerationRequest[] prompts =
        [
            new(Prompt.Single("Muchas gracias.", es, en), SubtitleTranslator.MaxRetryTokens),
            new(Prompt.Single("See you tomorrow.", en, es), SubtitleTranslator.MaxRetryTokens),
        ];
        Assert.True(prompts.Sum(p => p.MaxTokens) > LlamaGenerator.ContextSize);
        Generation[] result = await model.GenerateAsync(prompts, CancellationToken.None);
        Assert.All(result, answer => Assert.False(answer.HitLimit));
        Assert.Contains("thank", result[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("mañana", result[1].Text, StringComparison.OrdinalIgnoreCase);
    }

    [ModelFact]
    public async Task Other_pairs_work_too()
    {
        LlamaGenerator model = await fixture.LoadAsync();
        TranslationResult pt = await new SubtitleTranslator(model).TranslateAsync(Request(["Buenos días.", "Muchas gracias."], "es", "pt-BR"), null, CancellationToken.None);
        TranslationResult es = await new SubtitleTranslator(model).TranslateAsync(Request(["Thank you very much.", "See you tomorrow."], "auto", "es"), null, CancellationToken.None);
        output.WriteLine(string.Join(" | ", pt.Segments.Select(s => s.Text)) + " || " + string.Join(" | ", es.Segments.Select(s => s.Text)));
        Assert.Contains("bom dia", pt.Segments[0].Text.ToLowerInvariant(), StringComparison.Ordinal);
        Assert.Contains("obrigad", pt.Segments[1].Text.ToLowerInvariant(), StringComparison.Ordinal);
        Assert.Contains("gracias", es.Segments[0].Text.ToLowerInvariant(), StringComparison.Ordinal);
        Assert.Contains("mañana", es.Segments[1].Text.ToLowerInvariant(), StringComparison.Ordinal);
    }

    /// <summary>Criterio de la fase 7: 100 subtítulos es→en en ≤90 s, mismos ids y líneas de ≤42 caracteres.</summary>
    [ModelFact]
    [Trait("Categoria", "Rendimiento")]
    public async Task A_hundred_subtitles_in_at_most_90_seconds_keeping_ids_and_line_length()
    {
        LlamaGenerator model = await fixture.LoadAsync();
        TranslationRequest request = Request(Corpus.TravelVideo, "es", "en");
        Stopwatch watch = Stopwatch.StartNew();
        TranslationResult r = await new SubtitleTranslator(model).TranslateAsync(request, null, CancellationToken.None);
        double seconds = watch.Elapsed.TotalSeconds;
        output.WriteLine($"100 subtítulos en {seconds:F1} s ({model.Device}); sin traducir: {r.Untranslated.Count}.");
        for (int i = 0; i < r.Segments.Count; i++)
        {
            output.WriteLine($"{Corpus.TravelVideo[i]} → {r.Segments[i].Text.Replace("\n", " / ", StringComparison.Ordinal)}");
        }

        Assert.Equal(request.Segments.Select(s => s.Id), r.Segments.Select(s => s.Id));
        Assert.All(r.Segments, s => Assert.All(s.Text.Split('\n'), l => Assert.InRange(l.Length, 1, 42)));
        Assert.True(r.Untranslated.Count <= 2, string.Join(", ", r.Untranslated));
        Assert.True(seconds <= 90, $"tardó {seconds:F1} s");
    }
}
