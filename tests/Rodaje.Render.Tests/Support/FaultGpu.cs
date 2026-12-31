using Rodaje.Render.Gpu;
using Rodaje.Render.Shaders;

namespace Rodaje.Render.Tests.Support;

internal sealed class FaultGpu(IGpu inner) : IGpu
{
    public Action<string>? Before { get; set; }
    public GpuCaps Caps => inner.Caps;
    public bool IsLost => inner.IsLost;
    public void Dispose() { }
    public GpuTexture CreateTexture(in GpuTextureDesc desc) { Before?.Invoke("textura"); return inner.CreateTexture(desc); }
    public GpuTexture CreateTexture(in GpuTextureDesc desc, ReadOnlySpan<byte> initialData) { Before?.Invoke("textura"); return inner.CreateTexture(desc, initialData); }
    public GpuBuffer CreateBuffer(in GpuBufferDesc desc, ReadOnlySpan<byte> initialData = default) => inner.CreateBuffer(desc, initialData);
    public GpuSampler CreateSampler(in GpuSamplerDesc desc) => inner.CreateSampler(desc);
    public GpuShader CreateShader(ShaderVariant variant, ShaderCache? cache = null) { Before?.Invoke("shader"); return inner.CreateShader(variant, cache); }
    public GpuPipeline CreatePipeline(GpuPipelineDesc desc) { Before?.Invoke("pipeline"); return inner.CreatePipeline(desc); }
    public GpuTimerQuery CreateTimer() => inner.CreateTimer();
    public GpuReadback CreateReadback(int width, int height, GpuFormat format) => inner.CreateReadback(width, height, format);
    public GpuReadback CreateReadback(int bytes) => inner.CreateReadback(bytes);
    public GpuSurfaceCache CreateSurfaceCache(TimeProvider? time = null) => inner.CreateSurfaceCache(time);
    public IGpuFrame BeginFrame() => inner.BeginFrame();
}
