using Rodaje.App.Views.Export;

namespace Rodaje.App.Tests.Export;

public sealed class ExportDiskSpaceTests
{
    [Fact]
    public async Task ReadsOncePerRootAndOnlyWarnsWhenTheEstimateExceedsFreeSpace()
    {
        int reads = 0;
        var space = new ExportDiskSpace(_ => { reads++; return 100; });
        Assert.True(await space.UpdateAsync(@"C:\entregas\uno.mp4"));
        Assert.False(await space.UpdateAsync(@"c:\otra\dos.mp4"));
        Assert.Equal(1, reads);
        Assert.Null(space.Warning(@"C:\otro.mp4", 100));
        Assert.Contains("puede no caber", space.Warning(@"C:\otro.mp4", 101), StringComparison.Ordinal);
        Assert.Null(space.Warning(@"D:\otro.mp4", 101));
        Assert.True(await space.UpdateAsync(@"D:\otro.mp4"));
        Assert.Equal(2, reads);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relativo.mp4")]
    [InlineData(@"\\servidor\carpeta\video.mp4")]
    public async Task EmptyRelativeAndNetworkPathsAreNotProbed(string path)
    {
        var space = new ExportDiskSpace(_ => throw new InvalidOperationException("No debe leer"));
        Assert.False(await space.UpdateAsync(path));
        Assert.Null(space.Warning(path, long.MaxValue));
    }

    [Fact]
    public async Task AnUnavailableDriveDoesNotBlockExportOrRetryOnEveryRefresh()
    {
        int reads = 0;
        var space = new ExportDiskSpace(_ => { reads++; throw new IOException("Desconectada"); });
        Assert.True(await space.UpdateAsync(@"D:\video.mp4"));
        Assert.False(await space.UpdateAsync(@"D:\video2.mp4"));
        Assert.Equal(1, reads);
        Assert.Null(space.Warning(@"D:\video.mp4", long.MaxValue));
    }
}
