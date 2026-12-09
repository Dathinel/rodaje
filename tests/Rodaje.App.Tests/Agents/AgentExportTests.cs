using System.Text.Json.Nodes;
using Rodaje.App.Services.Agents;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Serialization;
using Rodaje.Media.Export;
using Rodaje.Media.Proxies;
using Rodaje.TestMedia;
using static Rodaje.App.Tests.Agents.AgentCatalogTests;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentExportTests
{
    [FfmpegLibraryFact]
    [Trait("Categoria", "TiempoReal")]
    public void Exportar_EsperaArchivoRealYDevuelveInforme() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Session.History.Execute(Order("titulo.insertar").Build!(h.Edit, Args("""{"texto":"Rodaje","t":0,"duracion":0.4}""")));
        string before = ProjectSerializer.Serialize(h.Session.Project);
        string path = h.Directory.File("salida.mov");
        h.Paths.Resolve = p => p == "alias" ? path : System.IO.Path.GetFullPath(p);
        JsonObject result = await h.Call("exportar", """{"ruta":"alias","codec":"prores","ancho":160,"entrada":0.1,"salida":0.3}""");
        Assert.True(File.Exists(path));
        ExportReport report = ExportVerifier.For(FfmpegExecutable.Locate()).Inspect(path);
        Assert.NotNull(report.Video);
        Assert.Equal("prores", report.Video.Codec);
        Assert.Equal(160, report.Video.Width);
        Assert.Equal(90, report.Video.Height);
        Assert.Equal(6, report.Video.FrameCount);
        Assert.Equal(report.Video.FrameCount, result["cuadros"]!.GetValue<long>());
        Assert.Equal(report.DurationSeconds, result["duracion"]!.GetValue<double>());
        Assert.Equal(path, result["ruta"]!.GetValue<string>());
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Contains("alias", h.Paths.Seen);
    });

    [Fact]
    public void Exportar_SinConfirmarNoSobrescribe() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string path = h.Directory.File("existe.mp4");
        await File.WriteAllTextAsync(path, "original");
        h.Paths.Resolve = _ => path;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Call("exportar", """{"ruta":"alias"}"""));
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, error.Code);
        Assert.Equal("original", await File.ReadAllTextAsync(path));
    });
}
