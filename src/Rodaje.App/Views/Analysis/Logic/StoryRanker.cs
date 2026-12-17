using System.Text.Json;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Translate;
using Rodaje.Media.Ai;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Analysis;

/// <summary>Clasificación semántica opcional. Solo el orden validado vuelve al montaje, nunca texto generado.</summary>
internal static class StoryRanker
{
    internal const string Function = "ordenar-fragmentos";
    private const int MaxExcerpts = 16;
    private const int MaxLength = 160;

    public static bool Available(ModuleManager modules) =>
        modules.Find(SubtitleTrackTranslation.ModuleId) is { } module && module.Offers(Function) && !TranslatorModel.IsMissing(module);

    public static async Task<IReadOnlyList<int>> RankAsync(ModuleManager modules, string style, IReadOnlyList<string> excerpts,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!Accepted(style, excerpts) || !Available(modules)) return [];
            if (excerpts.Count == 1) return [0];
            AiPlan plan = RankingPlan(modules.Ai?.Plan());
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(RankingTimeout(plan, excerpts));
            JsonElement request = Request(style, excerpts, plan);
            ModuleDemand demand = AiParameters.TranslateDemand(plan.Translate);
            ModuleResult result = await modules.RunAsync(SubtitleTrackTranslation.ModuleId, "Ordenar fragmentos por interés", demand,
                call => call.InvokeAsync(Function, request), budget.Token).ConfigureAwait(false);
            budget.Token.ThrowIfCancellationRequested();
            return Parse(result.Value, excerpts.Count);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return [];
        }
        catch (Exception ex) when (ex is ModuleException or IOException or UnauthorizedAccessException
            or InvalidOperationException or JsonException or ArgumentException or TimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }
    }

    // Sin perfil no se conoce la VRAM. Evita que «auto» pruebe a cargar Qwen entero en Vulkan
    // o desplace otros modelos para una sola petición. De la CPU solo necesitamos el número de hilos.
    internal static AiPlan RankingPlan(AiPlan? plan)
    {
        if (plan is null) return AiHardwarePlan.For(AiMachine.CpuOnly(0, 0, Environment.ProcessorCount));
        return plan.Machine.RamFreeMb >= 4096 && (plan.Translate.GpuLayers is > 0 and < AiHardwarePlan.AllLayers
            || plan.Machine.DedicatedVramMb is > 0 and <= 4096)
            ? plan.OnCpu() : plan;
    }

    // En CPU procesar el texto de entrada puede superar los 30 s aun con una respuesta de seis índices.
    // Da margen según la longitud y los hilos, siempre con un límite para volver al análisis audiovisual.
    internal static TimeSpan RankingTimeout(AiPlan plan, IReadOnlyList<string> excerpts)
    {
        if (plan.Translate.GpuLayers >= AiHardwarePlan.AllLayers) return TimeSpan.FromSeconds(30);
        int charactersPerSecond = 6 * Math.Clamp(plan.Translate.Threads, 1, 4);
        int seconds = 30 + (excerpts.Sum(t => t.Length) / charactersPerSecond);
        return TimeSpan.FromSeconds(Math.Min(seconds, 90));
    }

    internal static bool Accepted(string style, IReadOnlyList<string> excerpts) =>
        style is "Humor" or "TikTok" or "Mejores momentos" or "Gameplay"
        && excerpts.Count is > 0 and <= MaxExcerpts
        && excerpts.All(t => t is { Length: <= MaxLength }) && excerpts.Any(t => !string.IsNullOrWhiteSpace(t));

    internal static JsonElement Request(string style, IReadOnlyList<string> excerpts, AiPlan plan)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("style", style);
            writer.WriteStartArray("excerpts");
            foreach (string excerpt in excerpts) writer.WriteStringValue(excerpt);
            writer.WriteEndArray();
            // ordenar-fragmentos admite como máximo 64 hilos, también en estaciones de más de 128 núcleos lógicos.
            AiParameters.WriteTranslate(writer, plan.Translate with { Threads = Math.Clamp(plan.Translate.Threads, 1, 64) });
            writer.WriteEndObject();
        }

        using JsonDocument input = JsonDocument.Parse(stream.ToArray());
        return input.RootElement.Clone();
    }

    internal static int[] Parse(JsonElement? result, int count)
    {
        if (count is <= 0 or > MaxExcerpts || result is not { ValueKind: JsonValueKind.Object } root
            || root.EnumerateObject().Count() != 1 || !root.TryGetProperty("indices", out JsonElement ids)
            || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() != count) return [];

        int[] ranking = new int[count];
        int seen = 0, at = 0;
        foreach (JsonElement id in ids.EnumerateArray())
        {
            if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out int index)
                || (uint)index >= (uint)count || (seen & (1 << index)) != 0) return [];
            seen |= 1 << index;
            ranking[at++] = index;
        }

        return ranking;
    }
}
