using Rodaje.App.Services;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Settings;

public sealed class ExplorerLocationTests
{
    [Fact]
    public void SelectsTheFileWithSpacesOrOpensItsFolderIfItWasMoved()
    {
        using var dir = new TempDirectory();
        string path = dir.File("mi proyecto.rodaje");
        File.WriteAllText(path, "prueba");
        var info = ExplorerLocation.StartInfo(path);
        Assert.Equal("explorer.exe", info.FileName);
        Assert.Equal($"/select,\"{path}\"", info.Arguments);
        Assert.False(info.UseShellExecute);
        File.Delete(path);
        Assert.Equal($"\"{dir.Path}\"", ExplorerLocation.StartInfo(path).Arguments);
        Assert.Throws<DirectoryNotFoundException>(() => ExplorerLocation.StartInfo(dir.File(@"ausente\video.mp4")));
    }
}
