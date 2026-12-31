using Rodaje.Core.Model;
using Rodaje.Media.Video;
using Rodaje.Playback.Composition;
using Rodaje.Render.Effects;
using Rodaje.Render.Gpu;
using Rodaje.Render.Interpolation;
using Rodaje.Render.Shaders;
using Rodaje.Render.Tests.Support;
using Rodaje.Render.Tests.Text;
using Rodaje.Render.Text;
using Rodaje.Text.Tests;
using TitleSample = Rodaje.Render.Tests.Text.TitleImage;

namespace Rodaje.Render.Tests;

public sealed class Pending109RenderTests
{
    [EngineFact]
    public void Flujo_optico_reintenta_despues_de_fallar_la_creacion_del_pipeline()
    {
        using TestGpu gpu = TestGpu.Create();
        using var wrapper = new FaultGpu(gpu.Gpu);
        using var pool = new RenderTargetPool(wrapper, 64L << 20);
        using var flow = new FlowInterpolator(wrapper, pool, ShaderCache.Default);
        using GpuTexture lumaA = wrapper.CreateTexture(new GpuTextureDesc(64, 64, GpuFormat.R8Unorm, GpuTextureUsage.Sampled), new byte[64 * 64]);
        using GpuTexture lumaB = wrapper.CreateTexture(new GpuTextureDesc(64, 64, GpuFormat.R8Unorm, GpuTextureUsage.Sampled), new byte[64 * 64]);
        using GpuTexture chromaA = wrapper.CreateTexture(new GpuTextureDesc(32, 32, GpuFormat.Rg8Unorm, GpuTextureUsage.Sampled), new byte[32 * 32 * 2]);
        using GpuTexture chromaB = wrapper.CreateTexture(new GpuTextureDesc(32, 32, GpuFormat.Rg8Unorm, GpuTextureUsage.Sampled), new byte[32 * 32 * 2]);
        using GpuTexture luma = wrapper.CreateTexture(new GpuTextureDesc(64, 64, GpuFormat.R8Unorm, GpuTextureUsage.Sampled | GpuTextureUsage.Storage));
        using GpuTexture chroma = wrapper.CreateTexture(new GpuTextureDesc(32, 32, GpuFormat.Rg8Unorm, GpuTextureUsage.Sampled | GpuTextureUsage.Storage));
        wrapper.Before = operation => { if (operation == "pipeline") throw new RenderException("Sin memoria de prueba."); };
        Assert.False(flow.TryDispatch(lumaA, chromaA, lumaB, chromaB, luma, chroma, 64, 64, true, 0.5f));
        wrapper.Before = null;
        Assert.True(flow.TryDispatch(lumaA, chromaA, lumaB, chromaB, luma, chroma, 64, 64, true, 0.5f));
    }

    [EngineFact]
    public void Aberracion_y_blur_conservan_el_alfa_premultiplicado()
    {
        using TestGpu gpu = TestGpu.Create();
        using var compositor = gpu.NewCompositor(128, 64);
        compositor.TransparentBackground = true;
        Assert.True(compositor.ShadersReady.Wait(TimeSpan.FromSeconds(60)));
        byte[] rgba = new byte[128 * 64 * 4];
        for (int y = 0; y < 64; y++)
            for (int x = 32; x < 64; x++)
                Array.Fill(rgba, (byte)255, ((y * 128) + x) * 4, 4);
        LayerEffect aberration = Fx.Make(BuiltInEffects.ChromaticAberration, null,
            (BuiltInEffects.ChromaticAberrationParameters.Amount, 8)).Choose(BuiltInEffects.ChromaticAberrationOptions.Mode, "lateral");
        CompositeResult result = compositor.RenderStill(rgba, [aberration, Fx.Blur(2)]);
        Assert.Equal(0, result.EffectsSkipped);
        byte[] pixels = compositor.ReadbackRgba();
        int shiftedRed = ((32 * 128) + 28) * 4;
        Assert.True(pixels[shiftedRed] > 200 && pixels[shiftedRed + 3] > 200);
        for (int i = 0; i < pixels.Length; i += 4)
            Assert.True(Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) <= pixels[i + 3] + 2, $"RGB sin cobertura en el píxel {i / 4}.");
    }

    [EngineFact]
    public void Fallar_una_textura_de_matte_no_deja_la_anterior_liberada_en_cache()
    {
        using TestGpu gpu = TestGpu.Create();
        using var wrapper = new FaultGpu(gpu.Gpu);
        using var masks = new MaskTextures(wrapper);
        var first = new MatteFrame(8, 8, new byte[64], 1);
        GpuTexture texture = masks.UploadMatte(first)!;
        wrapper.Before = operation => { if (operation == "textura") throw new RenderException("Sin memoria de prueba."); };
        Assert.Throws<RenderException>(() => masks.UploadMatte(new MatteFrame(16, 16, new byte[256], 2)));
        wrapper.Before = null;
        GpuTexture recovered = masks.UploadMatte(first)!;
        Assert.False(recovered.IsDisposed);
        Assert.Same(texture, recovered);
    }

    [EngineFact]
    public void Un_reencuadre_sin_intermedio_no_dibuja_el_equirectangular_estirado()
    {
        using TestGpu gpu = TestGpu.Create();
        using var compositor = gpu.NewCompositor(128, 64, poolCapBytes: 1024);
        Assert.True(compositor.ShadersReady.Wait(TimeSpan.FromSeconds(60)));
        LayerFrame layer = Layers.From(gpu, YuvImage.Solid(128, 64, false, new YuvCode(120, 128, 128)), VideoColor.Bt709Limited,
            new LayerLook([Fx.Make(BuiltInEffects.Reframe360)]));
        using CompositionFrame frame = Layers.Frame(128, 64, layer);
        CompositeResult result = compositor.Render(frame);
        Assert.Equal(0, result.LayersDrawn);
        Assert.True(result.EffectsSkipped > 0);
    }

    [EngineFact]
    public void Un_titulo_por_unidades_vacio_no_pide_cinco_mips_para_un_pixel()
    {
        using TestGpu gpu = TestGpu.Create();
        using var titles = gpu.NewTitles(new TitleRasterizerOptions { BackgroundThread = false });
        var style = new TextStyle { Path = new StylePath { Kind = TextPathKind.Arc, Bend = 40 } };
        TitleTexture? texture = titles.Rasterize(TitleSample.Content("", style));
        Assert.True(texture is null || texture.Bytes > 0);
    }

    [EngineFact]
    public void Un_atlas_no_supera_el_presupuesto_aunque_sus_margenes_no_se_reduzcan()
    {
        const long cap = 64 * 1024;
        using TestGpu gpu = TestGpu.Create();
        using var titles = gpu.NewTitles(new TitleRasterizerOptions { BackgroundThread = false, MaxTitleBytes = cap });
        var style = new TextStyle { Path = new StylePath { Kind = TextPathKind.Arc, Bend = 40 } };
        TitleTexture? texture = null;
        Exception? error = Record.Exception(() => texture = titles.Rasterize(TitleSample.Content(new string('A', 200), style)));
        Assert.True(error is null or ArgumentException, error?.ToString());
        if (texture is not null) Assert.InRange(texture.Bytes, 1, cap);
    }

    [EngineFact]
    public void Un_titulo_enorme_en_Skia_se_reduce_con_dimensiones_finitas()
    {
        using TestGpu gpu = TestGpu.Create();
        using var titles = new SkiaTitleRasterizer(gpu.Gpu, new TitleRasterizerOptions { BackgroundThread = false });
        Assert.Empty(titles.RegisterFonts(TitleLayoutCases.FontFiles.Select(f => Path.Combine(TitleLayoutCases.RepositoryRoot(), f))));
        var style = new TextStyle { Size = 700, LineHeight = 10, Reference = new StyleReference { Width = 1, Height = 1 }, Font = new StyleFont { Family = "JetBrains Mono" } };
        TitleTexture texture = titles.Rasterize(TitleSample.Content(new string('M', 3500) + new string('\n', 199), style))!;
        Assert.True(texture.Downscaled);
        Assert.InRange(texture.Width, 1, 16384);
        Assert.InRange(texture.Height, 1, 16384);
        Assert.True(double.IsFinite(texture.LocalWidth) && texture.LocalWidth > 100);
        Assert.True(double.IsFinite(texture.LocalHeight) && texture.LocalHeight > 100);
    }
}
