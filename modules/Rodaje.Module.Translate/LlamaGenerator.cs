using System.Text;
using LLama;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;
using Rodaje.Module.Translate.Translation;
using Rodaje.Modules.Protocol;

namespace Rodaje.Module.Translate;

/// <summary>
/// Qwen3-4B en llama.cpp vía LLamaSharp. La biblioteca nativa se elige una vez por proceso, al cargar el primer modelo:
/// la de Vulkan si el controlador trae <c>vulkan-1.dll</c>, si no la de CPU (AVX512, AVX2, AVX o sin AVX). Con Vulkan
/// se suben a la GPU todas las capas que quepan: si no cabe entero (4 GB de VRAM con el editor abierto) se repite con
/// la mitad y luego en la CPU («descarga parcial»).
/// </summary>
internal sealed class LlamaGenerator : ITextGenerator, IDisposable
{
    /// <summary>Contexto compartido por los lotes que se decodifican juntos.</summary>
    public const int ContextSize = 3072;

    /// <summary>Qwen3-4B tiene 36 capas; con más se suben todas.</summary>
    public const int AllLayers = 99;

    private static readonly object NativeGate = new();
    private static bool _nativeConfigured;

    private readonly LLamaWeights _weights;
    private readonly ModelParams _parameters;

    private LlamaGenerator(LLamaWeights weights, ModelParams parameters, string device)
    {
        _weights = weights;
        _parameters = parameters;
        Device = device;
    }

    public string Device { get; }

    public int GpuLayers { get; private init; }

    // En el editor una parte de las capas suele quedarse en la CPU para dejar espacio al visor.
    public int Parallelism => Device == "cpu" ? 1 : 4;

    /// <summary>El archivo, el dispositivo y los hilos con que se cargó: si una llamada pide lo mismo, se reutiliza.</summary>
    public string Key { get; private init; } = "";

    public static string KeyFor(string model, string device, int threads, int gpuLayers) => $"{model}|{device}|{threads}|{gpuLayers}";

    /// <summary>Carga el modelo; con <paramref name="device"/> <c>auto</c> baja capas a la CPU hasta que quepa.</summary>
    public static async Task<LlamaGenerator> LoadAsync(string model, string device, int threads, int gpuLayers, CancellationToken cancellationToken)
    {
        ConfigureNative();
        int cpuThreads = threads > 0 ? threads : Math.Max(4, Environment.ProcessorCount / 2);
        int first = device == "cpu" ? 0 : gpuLayers >= 0 ? gpuLayers : AllLayers;
        List<int> attempts = device switch
        {
            "cpu" => [0],
            "gpu" => [first],
            _ => first == 0 ? [0] : [first, Math.Min(first, 18), 0],
        };

        Exception? last = null;
        foreach (int layers in attempts.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            ModelParams parameters = new(model)
            {
                ContextSize = ContextSize,
                GpuLayerCount = layers,
                Threads = cpuThreads,
                BatchThreads = cpuThreads,
                BatchSize = 512,
            };
            try
            {
                LLamaWeights weights = await LLamaWeights.LoadFromFileAsync(parameters, cancellationToken).ConfigureAwait(false);
                // Si cargó la biblioteca de CPU (sin Vulkan en el equipo), las capas «en la GPU» se quedan en la CPU.
                bool vulkan = NativeApi.llama_supports_gpu_offload();
                string where = layers == 0 || !vulkan ? "cpu" : layers >= AllLayers ? "vulkan" : "vulkan+cpu";
                return new LlamaGenerator(weights, parameters, where)
                {
                    Key = KeyFor(model, device, threads, gpuLayers),
                    GpuLayers = vulkan ? layers : 0,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException && device == "auto")
            {
                // Sin memoria de video o un controlador que no puede: se intenta con menos capas en la GPU.
                last = ex;
            }
        }

        throw new ModuleCallException(ErrorCodes.OutOfMemory, "No se pudo cargar el modelo del traductor: " + (last?.Message ?? "sin memoria."));
    }

    /// <summary>
    /// Las secuencias comparten los pesos y el prefijo idéntico. Cada una conserva su historial y su presupuesto.
    /// Si el grupo no cabe, se divide sin recortar el texto ni la respuesta.
    /// </summary>
    public async Task<Generation[]> GenerateAsync(GenerationRequest[] prompts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (prompts.Length == 0)
        {
            return [];
        }

        if (prompts.Length == 1)
        {
            return [await SingleAsync(prompts[0].Prompt, prompts[0].MaxTokens, cancellationToken).ConfigureAwait(false)];
        }

        Generation[]? combined = await TryCombineAsync(prompts, cancellationToken).ConfigureAwait(false);
        if (combined is not null)
        {
            return combined;
        }

        int split = prompts.Length / 2;
        Generation[] first = await GenerateAsync(prompts[..split], cancellationToken).ConfigureAwait(false);
        Generation[] second = await GenerateAsync(prompts[split..], cancellationToken).ConfigureAwait(false);
        return [.. first, .. second];
    }

    private async Task<Generation[]?> TryCombineAsync(GenerationRequest[] prompts, CancellationToken ct)
    {
        int answers = prompts.Sum(p => p.MaxTokens);
        if (prompts.Length > Parallelism || answers >= ContextSize)
        {
            return null;
        }

        LLamaToken[][] tokens = [.. prompts.Select(p => _weights.Tokenize(p.Prompt, true, true, _parameters.Encoding))];
        int shared = SharedPrefix(tokens);
        int required = answers + tokens.Sum(t => t.Length - shared) + shared;
        if (shared < 0 || required > ContextSize)
        {
            return null;
        }

        LLamaContext context;
        try
        {
            context = _weights.CreateContext(_parameters with { SeqMax = (uint)prompts.Length, KVUnified = true });
        }
        catch (RuntimeError)
        {
            // llama.cpp no pudo crear el contexto múltiple. La ruta de un solo lote propaga el error si persiste.
            return null;
        }

        using (context)
        {
            try
            {
                return await DecodeTogetherAsync(context, prompts, tokens, shared, ct).ConfigureAwait(false);
            }
            catch (LLamaDecodeError ex) when (ex.ReturnCode is DecodeResult.NoKvSlot or DecodeResult.AllocationFailed)
            {
                // El controlador puede necesitar más espacio de trabajo del previsto.
                return null;
            }
        }
    }

    // Se deja como mínimo un token por secuencia para obtener sus propias probabilidades de continuación.
    internal static int SharedPrefix(LLamaToken[][] tokens)
    {
        int shared = tokens.Min(t => t.Length) - 1;
        for (int n = 1; n < tokens.Length; n++)
        {
            int i = 0;
            while (i < shared && tokens[0][i] == tokens[n][i])
            {
                i++;
            }

            shared = i;
        }

        return shared;
    }

    private async Task<Generation[]> DecodeTogetherAsync(LLamaContext context, GenerationRequest[] prompts, LLamaToken[][] tokens,
        int shared, CancellationToken ct)
    {
        int count = prompts.Length;
        LLamaBatch batch = new();
        LLamaSeqId[] ids = [.. Enumerable.Range(0, count).Select(i => (LLamaSeqId)i)];
        async Task FlushAsync()
        {
            ct.ThrowIfCancellationRequested();
            DecodeResult result = await context.DecodeAsync(batch, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (result != DecodeResult.Ok)
            {
                throw new LLamaDecodeError(result);
            }

            batch.Clear();
        }

        for (int i = 0; i < shared; i++)
        {
            batch.Add(tokens[0][i], i, ids.AsSpan(), false);
            if (batch.TokenCount == context.BatchSize)
            {
                await FlushAsync().ConfigureAwait(false);
            }
        }

        for (int n = 0; n < count; n++)
        {
            for (int i = shared; i < tokens[n].Length - 1; i++)
            {
                batch.Add(tokens[n][i], i, ids[n], false);
                if (batch.TokenCount == context.BatchSize)
                {
                    await FlushAsync().ConfigureAwait(false);
                }
            }
        }

        if (batch.TokenCount + count > context.BatchSize)
        {
            await FlushAsync().ConfigureAwait(false);
        }

        // Un paso del modelo para avanzar un token en todas las respuestas todavía abiertas.
        Response[] responses = [.. tokens.Select((t, i) => new Response(context, ids[i], t, prompts[i].MaxTokens))];
        try
        {
            while (responses.Any(r => !r.Done))
            {
                foreach (Response r in responses)
                {
                    if (!r.Done)
                    {
                        r.Enqueue(batch);
                    }
                }

                await FlushAsync().ConfigureAwait(false);
                foreach (Response r in responses)
                {
                    if (!r.Done)
                    {
                        r.Advance(_weights);
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            return [.. responses.Select(r => r.Result)];
        }
        finally
        {
            foreach (Response response in responses)
            {
                response.Dispose();
            }
        }
    }

    private sealed class Response(LLamaContext context, LLamaSeqId id, LLamaToken[] prompt, int limit) : IDisposable
    {
        private readonly DefaultSamplingPipeline _sampler = new() { Temperature = 0 };
        private readonly StreamingTokenDecoder _decoder = new(context);
        private readonly StringBuilder _text = new();
        private LLamaToken _last = prompt[^1];
        private int _position = prompt.Length - 1;
        private int _row;
        private int _tokens;

        public bool Done { get; private set; }
        public Generation Result { get; private set; }

        public void Enqueue(LLamaBatch batch) => _row = batch.Add(_last, _position++, id, true);

        public void Advance(LLamaWeights weights)
        {
            _last = _sampler.Sample(context.NativeHandle, _row);
            bool end = _last.IsEndOfGeneration(weights.NativeHandle);
            if (!end)
            {
                _decoder.Add(_last);
                string piece = _decoder.Read();
                _text.Append(piece);
                _tokens++;
                end = piece.Contains('>') && _text.ToString().Contains(Prompt.EndOfTurn, StringComparison.Ordinal);
            }

            if (end || _tokens >= limit)
            {
                Result = new Generation(_text.ToString(), !end);
                Done = true;
            }
        }

        public void Dispose() => _sampler.Dispose();
    }

    /// <summary>
    /// Completa <paramref name="prompt"/>. <see cref="StatelessExecutor"/> entrega un trozo por token y para antes de
    /// entregar el fin de generación: si entregó <paramref name="maxTokens"/> trozos sin cerrar el turno, paró por el tope.
    /// </summary>
    private async Task<Generation> SingleAsync(string prompt, int maxTokens, CancellationToken cancellationToken)
    {
        using DefaultSamplingPipeline sampler = new() { Temperature = 0 };
        StatelessExecutor executor = new(_weights, _parameters) { ApplyTemplate = false };
        InferenceParams inference = new()
        {
            MaxTokens = maxTokens,
            AntiPrompts = [Prompt.EndOfTurn],
            // Sin azar: la misma entrada da la misma traducción.
            SamplingPipeline = sampler,
        };
        StringBuilder text = new();
        int pieces = 0;
        await foreach (string piece in executor.InferAsync(prompt, inference, cancellationToken).ConfigureAwait(false))
        {
            text.Append(piece);
            pieces++;
        }

        string result = text.ToString();
        return new Generation(result, pieces >= maxTokens && !result.Contains(Prompt.EndOfTurn, StringComparison.Ordinal));
    }

    public void Dispose() => _weights.Dispose();

    private static void ConfigureNative()
    {
        lock (NativeGate)
        {
            if (_nativeConfigured)
            {
                return;
            }

            // Vulkan si se puede, CPU si no; los avisos de llama.cpp solo si son errores (salen por stderr del módulo).
            NativeLibraryConfig.All
                .WithVulkan(true)
                .WithAutoFallback(true)
                .WithLogCallback((level, message) =>
                {
                    if (level == LLamaLogLevel.Error)
                    {
                        Console.Error.Write(message);
                    }
                });
            _nativeConfigured = true;
        }
    }
}
