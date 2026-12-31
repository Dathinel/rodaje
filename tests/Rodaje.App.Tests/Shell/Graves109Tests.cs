using Rodaje.App.Services;
using Rodaje.App.Views.Vision;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Shell;

public sealed class Graves109Tests
{
    [Theory]
    [InlineData("-2")]
    [InlineData("5000000")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void Measurement_rejects_durations_that_cannot_finish(string seconds) =>
        Assert.Throws<ArgumentException>(() => AppOptions.Parse(["--medir", seconds]));

    [Theory]
    [InlineData("0", 0)]
    [InlineData("10.5", 10.5)]
    public void Measurement_accepts_finite_nonnegative_durations(string text, double seconds) =>
        Assert.Equal(seconds, AppOptions.Parse(["--medir", text]).MeasureSeconds);

    [Fact]
    public void Background_removal_rejects_a_frame_count_that_would_wrap()
    {
        var clip = new Clip { SourceOut = Time.FromFrames((1L << 32) + 30, Rational.Fps30) };
        Assert.Throws<OverflowException>(() => VisionTools.FrameSpan(clip, Rational.Fps30));
    }

    [Fact]
    public void Shortcut_sheet_uses_the_atomic_writer()
    {
        string source = Source("MainWindow.ShortcutSheet.cs");
        Assert.Contains("AppDataPaths.WriteAllTextAtomic(path, html)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("File.WriteAllTextAsync(path", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Atomic_text_failure_keeps_the_existing_html()
    {
        string folder = Directory.CreateTempSubdirectory("rodaje-sheet-").FullName;
        try
        {
            string path = Path.Combine(folder, "atajos.html");
            File.WriteAllText(path, "anterior");
            Directory.CreateDirectory(path + ".tmp");
            Assert.Throws<UnauthorizedAccessException>(() => AppDataPaths.WriteAllTextAtomic(path, "nuevo"));
            Assert.Equal("anterior", File.ReadAllText(path));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData("SelfTestRun.Reviews.cs", "adding")]
    [InlineData("SelfTestRun.cs", "details")]
    public void Self_test_dialog_cleanup_has_a_timeout(string file, string task)
    {
        string source = Source(file);
        Assert.DoesNotContain($"await {task};", source, StringComparison.Ordinal);
        Assert.Contains($"await {task}.WaitAsync(", source, StringComparison.Ordinal);
    }

    private static string Source(string name)
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Rodaje.slnx"))) folder = folder.Parent;
        return File.ReadAllText(Path.Combine(folder!.FullName, "src", "Rodaje.App", "Shell", name));
    }

    [Fact]
    public void Chaos_cleans_up_even_when_the_catalog_fails()
    {
        string source = Source("ChaosRun.Windows.cs");
        int catalog = source.IndexOf("await WalkCatalogAsync", StringComparison.Ordinal);
        int guarded = source.IndexOf("try", StringComparison.Ordinal);
        Assert.True(guarded < catalog, "El catálogo debe quedar dentro del try de la corrida.");
        int cleanup = source.IndexOf("finally", catalog, StringComparison.Ordinal);
        Assert.True(cleanup > catalog, "El cierre debe correr aunque falle el catálogo.");
        string final = source[cleanup..];
        Assert.Contains("FileDialogs.FakeOpen = null", final, StringComparison.Ordinal);
        Assert.Contains("FileDialogs.FakeSave = null", final, StringComparison.Ordinal);
        Assert.Contains("FolderDialog.FakePick = null", final, StringComparison.Ordinal);
        Assert.Contains("window.Close()", final, StringComparison.Ordinal);
    }
}
