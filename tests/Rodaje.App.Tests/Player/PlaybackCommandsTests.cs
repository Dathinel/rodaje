using Rodaje.App.Views.Player;

namespace Rodaje.App.Tests.Player;

public sealed class PlaybackCommandsTests
{
    [Fact]
    public void VolverAlProgramaEntreCargaYTransporte_EsperaSinAdelantarLaReproduccion()
    {
        var commands = new PlaybackCommands<int>();
        commands.RequestLoad();
        commands.AcceptLoad();
        commands.RequestLoad();
        commands.Enqueue(4);
        commands.Enqueue(5);

        Assert.False(commands.TryDequeue(out _));
        Assert.False(commands.TryDequeue(out _));
        commands.AcceptLoad();
        Assert.True(commands.TryDequeue(out int seek));
        Assert.Equal(4, seek);
        Assert.True(commands.TryDequeue(out int play));
        Assert.Equal(5, play);
        Assert.False(commands.TryDequeue(out _));
    }

    [Fact]
    public void VariasCargas_DescartanElTransporteAnteriorYRespetanLosAjustes()
    {
        var commands = new PlaybackCommands<int>();
        commands.RequestLoad();
        commands.Enqueue(1);
        Assert.False(commands.TryDequeue(out _));
        commands.Enqueue(2, global: true);
        commands.RequestLoad();
        commands.Enqueue(3);
        commands.RequestLoad();
        commands.Enqueue(4);
        commands.AcceptLoad();

        Assert.True(commands.TryDequeue(out int settings));
        Assert.Equal(2, settings);
        Assert.True(commands.TryDequeue(out int seek));
        Assert.Equal(4, seek);
        Assert.False(commands.TryDequeue(out _));
    }
}
