using Rodaje.App.Services.Collab;

namespace Rodaje.App.Tests.Collab;

/// <summary>«Busca tus archivos»: cancelar la búsqueda no deja ninguna fila en «Buscando…».</summary>
public sealed class MediaSearchTextTests
{
    [Fact]
    public void Tras_cancelar_la_busqueda_ninguna_fila_sigue_buscando()
    {
        Assert.Equal("No está en tu equipo", MediaSearchText.AfterCancel(MediaSearchText.Searching, hasProxy: false));
        Assert.Equal("Copia ligera recibida (el original sigue faltando)", MediaSearchText.AfterCancel(MediaSearchText.Searching, hasProxy: true));
    }

    [Theory]
    [InlineData("Encontrado")]
    [InlineData("Original recibido")]
    [InlineData("No llegó la copia ligera")]
    public void Tras_cancelar_la_busqueda_las_demas_filas_se_quedan_como_estaban(string text)
    {
        Assert.Equal(text, MediaSearchText.AfterCancel(text, hasProxy: false));
        Assert.Equal(text, MediaSearchText.AfterCancel(text, hasProxy: true));
    }
}
