using Rodaje.App.Services.Autosave;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Autosave;

/// <summary>
/// <see cref="AutosaveService.RecoveredPathNextTo"/>: el destino propuesto para «Recuperar» tiene que poder guardarse,
/// aunque en la carpeta haya una carpeta con ese nombre o el nombre salga del proyecto y no de un archivo.
/// </summary>
public class AutosaveRecoveredPathTests
{
    [Fact]
    public void UnaCarpetaConElNombreDelDestino_SeSaltaComoUnArchivo()
    {
        using var temp = new TempDirectory();
        string original = temp.File("Corto.rodaje");
        Directory.CreateDirectory(temp.File("Corto (recuperado).rodaje"));

        // Antes devolvía la carpeta: el guardado de la recuperación fallaba siempre y la copia se volvía a ofrecer.
        Assert.Equal(temp.File("Corto (recuperado 2).rodaje"), AutosaveService.RecoveredPathNextTo(original, "Corto"));
    }

    [Fact]
    public void SinNombreDeArchivo_ElNombreDelProyectoSeLimpiaYNoSaleDeLaCarpeta()
    {
        using var temp = new TempDirectory();
        string original = temp.File(".rodaje");

        string? target = AutosaveService.RecoveredPathNextTo(original, "Mi/corto: final?. ");

        Assert.Equal(temp.File("Mi_corto_ final_ (recuperado).rodaje"), target);
    }

    [Fact]
    public void SinNombreDeArchivo_UnNombreReservadoDeWindowsNoSeUsaTalCual()
    {
        using var temp = new TempDirectory();
        string original = temp.File(".rodaje");

        Assert.Equal(temp.File("_CON.v2 (recuperado).rodaje"), AutosaveService.RecoveredPathNextTo(original, "CON.v2"));
        Assert.Equal(temp.File("Proyecto (recuperado).rodaje"), AutosaveService.RecoveredPathNextTo(original, " .. "));
    }

    [Fact]
    public void DosRecuperacionesALaVez_NoReservanElMismoNombre()
    {
        using var temp = new TempDirectory();
        string original = temp.File("Corto.rodaje");

        string? first = AutosaveService.ReserveRecoveredPathNextTo(original, "Corto", out IDisposable? one);
        string? second = AutosaveService.ReserveRecoveredPathNextTo(original, "Corto", out IDisposable? two);
        one?.Dispose();
        two?.Dispose();

        Assert.Equal(temp.File("Corto (recuperado).rodaje"), first);
        Assert.Equal(temp.File("Corto (recuperado 2).rodaje"), second);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Theory]
    [InlineData(231, true)]
    [InlineData(232, false)]
    public void LaReservaRespetaElMismoLimiteDeNombre(int length, bool fits)
    {
        using var temp = new TempDirectory();
        string name = new('a', length);

        string? target = AutosaveService.ReserveRecoveredPathNextTo(temp.File(name + ".rodaje"), name, out IDisposable? held);
        using (held)
        {
            Assert.Equal(fits, held is not null);
            Assert.Equal(fits ? temp.File(name + " (recuperado).rodaje") : null, target);
        }
    }

    [Theory]
    [InlineData(231, true)]
    [InlineData(232, false)]
    public void UnNombreCuyoTemporalNoCabe_PideOtroDestino(int length, bool fits)
    {
        using var temp = new TempDirectory();
        string name = new('a', length); // + « (recuperado)» + «.rodaje» + «.tmp»: 255 es el tope.

        string? target = AutosaveService.RecoveredPathNextTo(temp.File(name + ".rodaje"), name);

        Assert.Equal(fits ? temp.File(name + " (recuperado).rodaje") : null, target);
    }
}
