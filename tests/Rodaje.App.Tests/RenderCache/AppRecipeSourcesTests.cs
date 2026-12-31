using Rodaje.App.Services.RenderCache;
using Rodaje.Playback.Composition;

namespace Rodaje.App.Tests.RenderCache;

public sealed class AppRecipeSourcesTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(150000)]
    [InlineData(299999)]
    public void Una_LUT_con_otro_contenido_invalida_la_receta_aunque_conserve_tamano_y_fecha(int offset)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".cube");
        try
        {
            byte[] bytes = new byte[300000];
            File.WriteAllBytes(path, bytes);
            DateTime written = File.GetLastWriteTimeUtc(path);
            var sources = new AppRecipeSources(null, _ => false, "prueba");
            var key = new ResourceKey("file:" + path);
            string? before = sources.Resource(key, null);
            Assert.NotNull(before);
            bytes[offset] = 1;
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, written);
            Assert.NotEqual(before, sources.Resource(key, null));
            Assert.Equal(sources.Resource(key, null), sources.Resource(key, null));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
