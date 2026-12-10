using System.Text.Json.Nodes;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentBackgroundTests
{
    [Theory]
    [InlineData("--carpeta", ".", "--instancia", "123", "estado")]
    [InlineData("--carpeta", ".", "--instancias")]
    [InlineData("--proyecto", "p.rodaje", "--instancia", "123", "estado")]
    [InlineData("--proyecto", "p.rodaje", "--instancias")]
    [InlineData("--carpeta", "no-existe-5e5c54", "estado")]
    [InlineData("--carpeta")]
    [InlineData("--proyecto")]
    [InlineData("--proyecto", "", "estado")]
    [InlineData("--proyecto", "a", "--proyecto", "b", "estado")]
    [InlineData("--carpeta", ".", "--lote", "estado")]
    [InlineData("--carpeta", ".", "--visible", "estado")]
    public async Task Argumentos_invalidos_no_arrancan_la_app(params string[] args)
    {
        using var output = new StringWriter();
        bool started = false;
        int code = await AgentCli.RunAsync(["--cli", .. args], TextReader.Null, output, TextWriter.Null,
            background: _ => started = true);
        Assert.Equal(2, code);
        Assert.False(started);
        Assert.Equal("uso", (string?)JsonNode.Parse(output.ToString())!["error"]!["codigo"]);
    }

    [Fact]
    public async Task Normaliza_rutas_y_devuelve_control_sin_buscar_puertas()
    {
        using var output = new StringWriter();
        AgentCli.Options? request = null;
        int code = await AgentCli.RunAsync(["--cli", "--proyecto", "p.rodaje", "--carpeta", ".", "--CARPETA", "..", "estado"],
            TextReader.Null, output, TextWriter.Null, dataRoot: "\0", background: o => request = o);
        Assert.Equal(0, code);
        Assert.NotNull(request);
        Assert.Equal(Path.GetFullPath("p.rodaje"), request.Project);
        Assert.Equal(new[] { Path.GetFullPath("."), Path.GetFullPath("..") }, request.Folders);
        Assert.Empty(output.ToString());
        AppOptions options = AppOptions.Parse([]) with { CliRun = new(request, TextReader.Null, output, TextWriter.Null), Visible = true };
        Assert.True(options.IsAutomated);
        Assert.True(options.RunsInBackground);
        Assert.Empty(options.Files);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public void Lote_local_comparte_validacion_y_seguir(bool keepGoing, int lines) => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        using var input = new StringReader("\n{\"orden\":\"estado\"}\n{\"orden\":\"estado\",\"como\":\"x\"}\n{\"orden\":\"secuencia\"}");
        using var output = new StringWriter();
        AgentDispatcher dispatcher = h.Dispatcher();
        var options = new AgentCli.Options(true, false, keepGoing, null, null, null, [h.Directory.Path]);
        int code = await AgentCli.RunOrdersAsync(options, input,
            o => AgentCli.ExecuteLocalAsync(dispatcher, o, output, TextWriter.Null),
            (c, n, m) => AgentCli.Failure(output, TextWriter.Null, c, n, m));
        Assert.Equal(2, code);
        string[] responses = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(lines, responses.Length);
        Assert.Equal("uso", (string?)JsonNode.Parse(responses[1])!["error"]!["codigo"]);
    });

    [Fact]
    public void Lote_local_limita_un_mib_y_continua() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        using var output = new StringWriter();
        using var input = new StringReader(new JsonObject { ["orden"] = new string('x', 1048576) }.ToJsonString() + "\n{\"orden\":\"estado\"}");
        AgentDispatcher dispatcher = h.Dispatcher();
        var options = new AgentCli.Options(true, false, true, null, null, null, [h.Directory.Path]);
        int code = await AgentCli.RunOrdersAsync(options, input,
            o => AgentCli.ExecuteLocalAsync(dispatcher, o, output, TextWriter.Null),
            (c, n, m) => AgentCli.Failure(output, TextWriter.Null, c, n, m));
        Assert.Equal(2, code);
        Assert.Equal(2, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Guardar_detecta_el_cambio_en_disco_y_confirmar_guarda_encima(bool throughAgent) => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        string path = h.Directory.File("p.rodaje");
        Assert.True(await h.Session.SaveAsAsync(path));
        if (throughAgent)
            await h.Execute("proyecto.abrir", new JsonObject { ["ruta"] = path }.ToJsonString());
        else
            Assert.True(await h.Session.OpenProjectAsync(path));
        // La hora de escritura conocida se lee de fondo al abrir: se espera a ella antes de tocar el archivo.
        Assert.False(await h.Session.ChangedOnDiskAsync());
        DateTime modified = File.GetLastWriteTimeUtc(path);
        File.SetLastWriteTimeUtc(path, modified.AddSeconds(5));
        string external = File.ReadAllText(path);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("proyecto.guardar"));
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, error.Code);
        Assert.Equal(external, File.ReadAllText(path));
        await h.Execute("proyecto.guardar", confirmed: true);
        await h.Execute("proyecto.guardar");
        // Guardar desde la interfaz también renueva la huella.
        Assert.True(await h.Session.SaveAsAsync(path));
        await h.Execute("proyecto.guardar");
    });

    [Theory]
    [InlineData("{}")]
    [InlineData("dañado")]
    public void Ajustes_y_atajos_solo_lectura_no_escriben_ni_apartan(string text)
    {
        using TempDirectory folder = new();
        string settingsPath = folder.File("ajustes.json"), shortcutsPath = folder.File("atajos.json");
        File.WriteAllText(settingsPath, text);
        File.WriteAllText(shortcutsPath, text);
        var settings = new SettingsStore(settingsPath) { ReadOnly = true };
        settings.Load();
        settings.Current.AddRecentProject(folder.File("p.rodaje"));
        settings.Save();
        Assert.False(settings.SaveIfChanged());
        var shortcuts = new ShortcutStore(shortcutsPath) { ReadOnly = true };
        var registry = new ShortcutRegistry();
        shortcuts.Load(registry);
        shortcuts.Save(registry);
        Assert.Equal(text, File.ReadAllText(settingsPath));
        Assert.Equal(text, File.ReadAllText(shortcutsPath));
        Assert.Equal(2, Directory.GetFiles(folder.Path).Length);
    }

    [Fact]
    public void Ventana_no_crea_puerta_en_modo_automatizado()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "src", "Rodaje.App", "Shell", "MainWindow.Windows.cs"))) root = root.Parent;
        Assert.NotNull(root);
        string source = File.ReadAllText(Path.Combine(root.FullName, "src", "Rodaje.App", "Shell", "MainWindow.Windows.cs"));
        Assert.Contains("!closing && !_options.IsAutomated && settings.AgentGate", source, StringComparison.Ordinal);
    }
}
