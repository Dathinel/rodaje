using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services;
using Rodaje.App.Services.MotionTemplates;
using Rodaje.App.Views.Inspector;
using Rodaje.App.Views.Player;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Engine.Timeline;
using Rodaje.Packages;
using Rodaje.Packages.Content;
using Rodaje.Playback.Composition;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    private const string SelfTestTemplate = """
        { "format": "rodaje.template", "version": 1, "name": "Rótulo de la autoprueba", "kind": "title",
          "reference": { "width": 1920, "height": 1080 }, "durationSeconds": 4, "minSeconds": 1,
          "body": { "layers": [
            { "id": "nombre", "text": "Nombre Apellido", "x": -360, "y": 300,
              "style": { "format": "rodaje.textstyle", "version": 2, "name": "Nombre", "font": { "family": "Segoe UI", "weight": 700 }, "size": 72,
                "background": { "color": "#E63946", "padding": [28, 12] },
                "in": { "durationSeconds": 0.3, "curves": { "opacity": [ { "t": 0, "value": 0 }, { "t": 0.3, "value": 1 } ] } } } },
            { "id": "cargo", "text": "Cargo", "start": 0.1, "x": -360, "y": 400,
              "style": { "format": "rodaje.textstyle", "version": 2, "name": "Cargo", "font": { "family": "Segoe UI" }, "size": 44 } } ] },
          "parameters": [
            { "id": "nombre", "label": "Nombre", "type": "text", "targets": ["layers/nombre/text"] },
            { "id": "cargo", "label": "Cargo", "type": "text", "targets": ["layers/cargo/text"] },
            { "id": "acento", "label": "Color de acento", "type": "color", "targets": ["layers/nombre/style/background/color"] } ] }
        """;

    /// <summary>
    /// Plantillas de movimiento (D-064): pone un rótulo de dos capas en el cursor, comprueba que el visor lo dibuja, cambia
    /// un valor y lleva al informe el tiempo hasta el cuadro nuevo; lo reproduce y anota los cuadros perdidos; compone su
    /// miniatura animada con el exe de AOT, y lo deshace todo.
    /// </summary>
    private static async Task TemplatesAsync(MainWindow window, PlayerEngine engine, bool measure = false)
    {
        EditorSession session = window.Session;
        if (session.IsSourceActive)
        {
            if (measure) throw new InvalidOperationException("La medición de plantillas necesita la secuencia activa.");
            return;
        }

        int steps = session.History.Count;
        var entry = new MotionTemplateEntry("propios@0.0.0/autoprueba", "Rótulo de la autoprueba", "", "Mío", PackageOrigin.Own,
            ContentReaders.ReadTemplate(SelfTestTemplate), SelfTestTemplate);
        session.Select([]);
        await Task.Delay(200);
        FrameCapture bare = await engine.CaptureFrameAsync().WaitAsync(TimeSpan.FromSeconds(5));
        if (!session.AddTemplate(entry) || session.SelectedTemplate is not { } clip)
        {
            throw new InvalidOperationException("La autoprueba no pudo poner la plantilla en la línea de tiempo.");
        }

        string id = clip.Id;
        window.InspectorPane.Show(InspectorView.Tab.Text);
        // Al arrancar sin caché la compilación inicial puede durar más que el cambio que se mide.
        // Dejar el título en pausa también comprueba la ruta de primer arranque.
        var warmup = Stopwatch.StartNew();
        while (!engine.ImageShaderReady && engine.ShaderFailure is null && warmup.Elapsed < TimeSpan.FromSeconds(90))
        {
            await Task.Delay(100);
        }

        if (!engine.ImageShaderReady)
        {
            throw new InvalidOperationException("El visor no terminó de preparar los shaders. " + (engine.ShaderFailure ?? "Se agotó la espera."));
        }

        Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture, $"autoprueba: plantilla, espera inicial del shader de imagen {warmup.Elapsed.TotalMilliseconds:0} ms"));
        FrameCapture shown = bare;
        int drawn = 0;
        for (int i = 0; i < 40 && drawn < 500; i++)
        {
            if (engine.ShaderFailure is { } failure)
            {
                throw new InvalidOperationException("Los shaders de efectos no compilaron y el visor no dibuja la plantilla: " + failure);
            }

            await Task.Delay(250);
            shown = await engine.CaptureFrameAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (!shown.IsSeekPending && shown.Composition.TitlesPending == 0 && shown.Composition.LayersSkipped == 0
                && engine.TitleBoxes.Count(box => box.ClipId == id && box.Width > 0 && box.Height > 0) == 2
                && shown.Composition.LayersDrawn >= 2)
            {
                drawn = DifferentPixels(bare, shown);
            }
        }

        if (drawn < 500)
        {
            throw new InvalidOperationException($"La plantilla no se ve en el visor. Cambiaron {drawn} píxeles. {shown.Composition}");
        }

        await CaptureAsync(window, "plantilla");
        await SaveFrameAsync(shown, "plantilla-visor");

        var watch = Stopwatch.StartNew();
        if (!session.SetTemplateValue(id, "acento", JsonValue.Create("#2A9D8F")) || !session.SetTemplateValue(id, "nombre", JsonValue.Create("Ana Ruiz")))
        {
            throw new InvalidOperationException("La autoprueba no pudo cambiar los valores de la plantilla.");
        }

        int changed = 0;
        FrameCapture edited = shown;
        double elapsed = 0;
        while (changed < 200 && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            FrameCapture next = await engine.CaptureFrameAsync().WaitAsync(TimeSpan.FromSeconds(5));
            elapsed = watch.Elapsed.TotalMilliseconds;
            // Una capa aún sin textura también cambia miles de píxeles. No cuenta como un cambio visible.
            if (next.Composition.TitlesPending == 0 && next.Composition.LayersSkipped == 0 && !next.IsSeekPending)
            {
                edited = next;
                changed = DifferentPixels(shown, next);
            }
        }

        if (changed < 200)
        {
            throw new InvalidOperationException($"Cambiar un valor de la plantilla no cambió el visor ({changed} píxeles en 10 s).");
        }

        GeneratorTemplate template = session.Sequence.GetClip(id).Clip.Generator!.Template!;
        if (template.Layers[0].Text != "Ana Ruiz" || template.Layers[0].Style.Background?.Color != "#2A9D8F" || session.History.Count != steps + 3)
        {
            throw new InvalidOperationException($"Los valores de la plantilla no quedaron en el clip ({session.History.Count - steps} pasos).");
        }

        // Incluye la captura (bajar el cuadro de la GPU): es una cota superior del tiempo hasta el cuadro nuevo.
        Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture, $"autoprueba: plantilla, dos cambios hasta la captura completa: {elapsed:0.0} ms ({changed} píxeles distintos)"));
        await CaptureAsync(window, "plantilla-valores");
        await SaveFrameAsync(edited, "plantilla-valores-visor");

        if (measure)
        {
            CheckTemplateFile(session, id, template);
            await MeasureTemplateAsync(session, engine, id);
        }

        TimelineStats before = await NextStatsAsync(engine);
        session.Seek(session.Sequence.GetClip(id).Clip.Start);
        session.Play();
        await Task.Delay(2000);
        bool played = engine.Snapshot.IsPlaying;
        session.Pause();
        for (int i = 0; i < 100 && engine.Snapshot.IsPlaying; i++) await Task.Delay(25);
        TimelineStats after = await NextStatsAsync(engine);
        if (!played || engine.Snapshot.IsPlaying)
        {
            throw new InvalidOperationException("La reproducción de la plantilla no completó el ciclo de reproducción y pausa.");
        }

        Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture, $"autoprueba: plantilla, cuadros perdidos reproduciendo 2 s el rótulo de 2 capas: {after.FramesDropped - before.FramesDropped} · mostrados {after.FramesShown - before.FramesShown} · títulos tarde {after.LateTitles - before.LateTitles} · refrescos tarde {after.LateRefreshes - before.LateRefreshes}"));

        watch.Restart();
        TemplateStrip? strip = null;
        await Task.Run(() => TemplateThumbnails.Render([entry], [], (_, s) => strip = s)).WaitAsync(TimeSpan.FromSeconds(90));
        if (strip is not { Frames: TemplateThumbnails.Frames, FrameWidth: TemplateThumbnails.Width, FrameHeight: TemplateThumbnails.Height })
        {
            throw new InvalidOperationException("La miniatura animada de la plantilla no se compuso.");
        }

        Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture, $"autoprueba: plantilla, miniatura de 12 cuadros (con abrir la GPU y los shaders): {watch.Elapsed.TotalMilliseconds:0} ms"));

        await CheckTemplateResetAsync(window, id);
        if (!measure)
        {
            await CheckTemplateFontAsync(window, id);
        }

        while (session.History.Count > steps)
        {
            session.Undo();
        }

        if (session.Sequence.FindClip(id) is not null)
        {
            throw new InvalidOperationException("Deshacer no quitó la plantilla de la autoprueba.");
        }

        SelectFirstClip(window);
        await Task.Delay(250);
    }

    // El archivo editable junto a las capturas permite repetir el cambio sin depender del paquete.
    private static void CheckTemplateFile(EditorSession session, string id, GeneratorTemplate expected)
    {
        if (Environment.GetEnvironmentVariable(CapturesVariable) is not { Length: > 0 } folder)
        {
            return;
        }

        string file = Path.Combine(folder, "Rotulo.rodaje");
        Project copy = ProjectPaths.ForSaving(session.Project, folder);
        copy.Name = "Rótulo de dos capas";
        ProjectSerializer.Save(copy, file);
        Project read = ProjectSerializer.Load(file);
        if (read.GetSequence(session.Sequence.Id).GetClip(id).Clip.Generator?.Template is not { } saved
            || !expected.ContentEquals(saved))
        {
            throw new InvalidOperationException("Guardar y abrir el rótulo cambió sus capas o los valores editables.");
        }
    }

    // Medición de D-064. Se reproduce desde el cuadro ya preparado para aislar el coste sostenido
    // de las capas. La prueba de dos capas conserva el arranque inmediato al saltar al inicio.
    private static async Task FourLayerPlaybackAsync(MainWindow window, PlayerEngine engine)
    {
        EditorSession session = window.Session;
        Sequence sequence = session.Sequence;
        if (session.IsSourceActive || sequence.Width != 1920 || sequence.Height != 1080
            || sequence.FrameRate != Rational.Fps60 || sequence.Duration < Time.FromSeconds(12))
        {
            throw new InvalidOperationException("La prueba de cuatro capas necesita un clip de al menos 12 s a 1920 × 1080 y 60 fps.");
        }

        JsonObject root = JsonNode.Parse(SelfTestTemplate)!.AsObject();
        root["durationSeconds"] = 12;
        JsonArray layers = root["body"]!["layers"]!.AsArray();
        for (int i = 0; i < 2; i++)
        {
            JsonNode layer = layers[i]!.DeepClone();
            layer["id"] = i == 0 ? "lugar" : "fecha";
            layer["text"] = i == 0 ? "Bogotá" : "Viernes";
            layer["x"] = 480;
            layer["y"] = i == 0 ? -400 : -300;
            layers.Add(layer);
        }

        string json = root.ToJsonString();
        var entry = new MotionTemplateEntry("propios@0.0.0/cuatro", "Cuatro capas", "", "Mío", PackageOrigin.Own,
            ContentReaders.ReadTemplate(json), json);
        int steps = session.History.Count;
        if (!session.AddTemplate(entry, at: Time.Zero) || session.SelectedTemplate is not { } clip)
        {
            throw new InvalidOperationException("No se pudo poner el rótulo de cuatro capas.");
        }

        FrameCapture? initial = null;
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            FrameCapture frame = await engine.CaptureFrameAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (!frame.IsSeekPending && frame.Composition.LayersDrawn >= 5 && frame.Composition.LayersSkipped == 0
                && engine.TitleBoxes.Count(b => b.ClipId == clip.Id && b.Width > 0 && b.Height > 0) == 4)
            {
                initial = frame;
                break;
            }
        }

        if (initial is null) throw new InvalidOperationException("No llegaron las cuatro capas de texto y el video al visor.");
        await SaveFrameAsync(initial, "plantilla-cuatro-capas");
        TimelineStats before = await NextStatsAsync(engine);
        long first = engine.Snapshot.Frame;
        session.Play();
        await Task.Delay(TimeSpan.FromSeconds(10));
        session.Pause();
        for (int i = 0; i < 100 && engine.Snapshot.IsPlaying; i++) await Task.Delay(25);
        TimelineStats after = await NextStatsAsync(engine);
        long advanced = engine.Snapshot.Frame - first;
        if (engine.Snapshot.IsPlaying || advanced < 590 || after.FramesShown <= before.FramesShown)
        {
            throw new InvalidOperationException($"El recorrido de diez segundos avanzó solo {advanced} cuadros.");
        }

        Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture, $"autoprueba: plantilla, 4 capas sobre 1080p60 en 10 s, avance {advanced}, mostrados {after.FramesShown - before.FramesShown}, perdidos {after.FramesDropped - before.FramesDropped}, títulos tarde {after.LateTitles - before.LateTitles}, refrescos tarde {after.LateRefreshes - before.LateRefreshes}"));
        if (!session.Undo() || session.History.Count != steps || session.Sequence.FindClip(clip.Id) is not null)
        {
            throw new InvalidOperationException("No se pudo deshacer el rótulo de cuatro capas.");
        }
    }

    private static async Task CheckTemplateFontAsync(MainWindow window, string originalId)
    {
        const string missing = "Rodaje Fuente Ausente 38419";
        string json = SelfTestTemplate.Replace("Segoe UI", missing, StringComparison.Ordinal);
        var entry = new MotionTemplateEntry("propios@0.0.0/fuente-ausente", "Prueba de una fuente ausente", "", "Mío", PackageOrigin.Own,
            ContentReaders.ReadTemplate(json), json);
        EditorSession session = window.Session;
        int steps = session.History.Count;
        if (!session.AddTemplate(entry, at: Time.Zero) || session.SelectedTemplate is not { } clip
            || window.InspectorPane.FindName("TemplatePanel") is not FrameworkElement panel
            || panel.FindName("FontWarning") is not TextBlock warning)
        {
            throw new InvalidOperationException("No se pudo probar el aviso de fuentes en el inspector.");
        }

        for (int i = 0; i < 100 && warning.Visibility != Visibility.Visible; i++) await Task.Delay(50);
        if (!warning.Text.Contains(missing, StringComparison.Ordinal) || warning.Text.Contains(Environment.NewLine, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("El inspector debe mostrar un solo aviso para las dos capas con la misma fuente ausente.");
        }

        await CaptureAsync(window, "plantilla-fuente-ausente");
        // Deshacer acaba de cambiar el TextBox del clip anterior. Aunque su notificación llegue
        // después de cambiar de documento, no debe grabarse ese nombre en la nueva plantilla.
        if (session.History.Count != steps + 1 || session.Sequence.GetClip(clip.Id).Clip.Generator?.Template is not { Values.Count: 0 } clean
            || clean.Layers[0].Text != "Nombre Apellido" || panel.FindName("ResetAll") is not Button { IsEnabled: false })
        {
            throw new InvalidOperationException("La plantilla nueva heredó valores del clip anterior.");
        }

        if (!session.Undo() || session.Sequence.FindClip(clip.Id) is not null)
        {
            throw new InvalidOperationException("Cambiar de plantilla produjo un paso adicional en el historial.");
        }

        session.Select([originalId]);
        if (warning.Visibility != Visibility.Collapsed)
        {
            throw new InvalidOperationException("El aviso de una fuente ausente quedó visible al cambiar de clip.");
        }
    }

    private static async Task CheckTemplateResetAsync(MainWindow window, string id)
    {
        EditorSession session = window.Session;
        GeneratorTemplate Current() => session.Sequence.GetClip(id).Clip.Generator!.Template!;
        string name = Current().Layers[0].Text;
        int steps = session.History.Count;
        if (window.InspectorPane.FindName("TemplatePanel") is not FrameworkElement panel
            || panel.FindName("ResetAll") is not Button { IsEnabled: true, IsLoaded: true } all
            || Find<Button>(panel, "Restablecer Nombre") is not { IsEnabled: true } one
            || Find<TextBox>(panel, "Nombre") is not { } box || box.Text != name)
        {
            throw new InvalidOperationException("El inspector no mostró los controles para restablecer la plantilla.");
        }

        new ButtonAutomationPeer(one).Invoke();
        await CheckAsync(() => !one.IsEnabled && all.IsEnabled && box.Text == "Nombre Apellido"
            && Current().Layers[0].Style.Background?.Color == "#2A9D8F" && session.History.Count == steps + 1);
        await CaptureAsync(window, "plantilla-restablecer-campo");
        session.Undo();
        await CheckAsync(() => one.IsEnabled && box.Text == name && session.History.Count == steps);

        new ButtonAutomationPeer(all).Invoke();
        await CheckAsync(() => !one.IsEnabled && !all.IsEnabled && box.Text == "Nombre Apellido"
            && Current().Values.Count == 0 && session.History.Count == steps + 1);
        session.Undo();
        await CheckAsync(() => all.IsEnabled && one.IsEnabled && box.Text == name
            && Current().Layers[0].Style.Background?.Color == "#2A9D8F" && session.History.Count == steps);
        Program.Metrics.Note("autoprueba: plantilla, restablecer un campo, todos y deshacer desde el inspector, correcto");

        static async Task CheckAsync(Func<bool> ready)
        {
            for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(25);
            if (!ready()) throw new InvalidOperationException("El inspector y el historial no coinciden al restablecer la plantilla.");
        }

        static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
        {
            if (root is T control && AutomationProperties.GetName(control) == name) return control;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                if (Find<T>(VisualTreeHelper.GetChild(root, i), name) is { } found) return found;
            }

            return null;
        }
    }

    // Los contadores publicados se actualizan cada medio segundo. Leer dos instantáneas viejas atribuiría
    // al rótulo los cuadros perdidos en el paso anterior y podría omitir el final de la reproducción.
    private static async Task<TimelineStats> NextStatsAsync(PlayerEngine engine)
    {
        TimelineStats? previous = engine.LatestStats;
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(25);
            if (engine.LatestStats is { } next && !ReferenceEquals(previous, next)) return next;
        }

        throw new TimeoutException("El reproductor no publicó los contadores de la plantilla.");
    }

    private static async Task MeasureTemplateAsync(EditorSession session, PlayerEngine engine, string id)
    {
        // Una edición por muestra. Nombres distintos obligan a rasterizar, incluso con la caché caliente.
        double[] samples = new double[15];
        for (int i = 0; i < samples.Length; i++)
        {
            await Task.Delay(80);
            string name = $"Ana Ruiz {i + 1}";
            JsonValue value = JsonValue.Create(name)!;
            var done = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnFrame(CompositionFrame frame, long presented)
            {
                foreach (LayerFrame layer in frame.Layers)
                {
                    if (layer.ClipId == id && layer.Generated?.Text == name)
                    {
                        done.TrySetResult(presented);
                        return;
                    }
                }
            }

            engine.CompleteFramePresented += OnFrame;
            try
            {
                long start = Stopwatch.GetTimestamp();
                engine.MarkEditStart(start);
                if (!session.SetTemplateValue(id, "nombre", value))
                {
                    throw new InvalidOperationException("No se pudo medir el cambio de nombre del rótulo.");
                }

                long presented = await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
                samples[i] = Stopwatch.GetElapsedTime(start, presented).TotalMilliseconds;
            }
            finally
            {
                engine.CompleteFramePresented -= OnFrame;
            }
        }

        Array.Sort(samples);
        Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture, $"autoprueba: plantilla, 15 cambios individuales hasta presentar sin captura, mediana {samples[7]:0.00} ms, máximo {samples[^1]:0.00} ms, dentro de 33 ms {samples.Count(x => x <= 33)}"));
    }

    private static int DifferentPixels(FrameCapture a, FrameCapture b)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        {
            return int.MaxValue;
        }

        int count = 0;
        for (int i = 0; i < a.Rgba.Length; i += 4)
        {
            count += Math.Abs(a.Rgba[i] - b.Rgba[i]) + Math.Abs(a.Rgba[i + 1] - b.Rgba[i + 1]) + Math.Abs(a.Rgba[i + 2] - b.Rgba[i + 2]) > 48 ? 1 : 0;
        }

        return count;
    }
}
