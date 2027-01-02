using Rodaje.Render.Effects;
using Rodaje.Render.Shaders;
using Rodaje.Render.Tests.Support;

namespace Rodaje.Render.Tests;

public sealed class EffectPipelineCloseTests
{
    [EngineFact]
    public async Task Cerrar_el_pipeline_espera_la_creacion_nativa_en_curso()
    {
        using TestGpu gpu = TestGpu.Create();
        using var wrapper = new FaultGpu(gpu.Gpu);
        using var quad = new QuadPipeline(wrapper);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var closing = new ManualResetEventSlim();
        wrapper.Before = operation =>
        {
            if (operation != "shader") return;
            entered.Set();
            release.Wait();
        };
        using var pipeline = new EffectPipeline(quad, ShaderCache.Default);
        // Los shaders se crean en el grupo de hilos, que puede tardar en dar uno con otras pruebas a la vez.
        Assert.True(entered.Wait(TimeSpan.FromSeconds(60)));
        Task dispose = Task.Factory.StartNew(() => { closing.Set(); pipeline.Dispose(); }, default, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.True(closing.Wait(TimeSpan.FromSeconds(10)));
            Assert.False(dispose.Wait(TimeSpan.FromMilliseconds(100)), "El dueño ya podría liberar la GPU mientras CreateShader sigue dentro de ella.");
        }
        finally
        {
            release.Set();
            await dispose;
            await pipeline.Ready;
        }
    }
}
