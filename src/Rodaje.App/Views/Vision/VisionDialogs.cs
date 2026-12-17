using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Effects;
using Rodaje.App.Services.Format;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Operations;
using Rodaje.App.Services.Versions;
using Rodaje.App.Shell;
using Rodaje.App.Views.Analysis;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media.Proxies;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Vision;

/// <summary>
/// «Quitar fondo» y «Reencuadre automático» (modulo-vision): eligen las opciones, corren el trabajo con avance y cancelar y,
/// al aplicar, dejan la máscara de imagen o los keyframes de la transformación en un solo paso del historial.
/// </summary>
internal static class VisionDialogs
{
    private static int _lastQuality;
    private static int _lastSubject;
    private static double _lastSmoothing = 0.5;

    public const string RemoveBackgroundTitle = "Quitar fondo";
    public const string ReframeTitle = "Reencuadre automático";

    /// <summary>Formas del reencuadre: nombre, ancho y alto.</summary>
    public static IReadOnlyList<(string Label, int Width, int Height)> ReframeAspects { get; } =
        [("9:16 · vertical", 9, 16), ("1:1 · cuadrado", 1, 1), ("4:5 · retrato", 4, 5)];

    public static async Task RemoveBackgroundAsync(EditorServices services, LongActionScope scope)
    {
        EditorSession session = services.Session;
        (IReadOnlyList<Clip> clips, IReadOnlyList<string> unusable) = QuickTools.VideoTargets(session.Project, session.Sequence, session.SelectedClipIds, vision: true);
        if (clips.Count == 0 || services.Shell.XamlRoot is not { } root)
        {
            session.Notify(NotificationSeverity.Informational, RemoveBackgroundTitle, unusable is [var reason, ..] ? reason : "Selecciona un clip de video.");
            return;
        }

        if (services.Modules is not { } modules || modules.FindByFunction(VisionTools.RemoveBackgroundFunction) is not { } module)
        {
            session.Notify(NotificationSeverity.Informational, RemoveBackgroundTitle, "Hace falta el módulo «Visión con IA». Instálalo desde Complementos › Módulos de IA.");
            return;
        }

        (FfmpegExecutable? ffmpeg, string? why) = await Task.Run(() => (FfmpegExecutable.TryLocate(out string? w), w));
        if (ffmpeg is null)
        {
            session.Notify(NotificationSeverity.Error, RemoveBackgroundTitle, why ?? "No se encontró el ffmpeg.exe LGPL.");
            return;
        }

        session.Pause();
        (Clip Clip, MediaRef Media)[] works = [.. clips.Select(c => (c, session.Project.FindMedia(c.MediaId)!))];
        bool single = works.Length + unusable.Count == 1;
        int frames = works.Sum(w => VisionTools.FrameSpan(w.Clip, w.Media.FrameRate!.Value).Count);
        var panel = new StackPanel { Spacing = 8, Width = AnalysisUi.PreviewWidth };
        panel.Children.Add(new TextBlock
        {
            Text = works.Length == 1
                ? string.Create(SpanishNumbers.Format, $"«{works[0].Media.Name}»: {frames} fotogramas. El sujeto queda y el fondo se vuelve transparente; debajo se ve la pista de abajo.")
                : string.Create(SpanishNumbers.Format, $"{works.Length} clips: {frames} fotogramas en total. En cada uno el sujeto queda y el fondo se vuelve transparente; debajo se ve la pista de abajo."),
            TextWrapping = TextWrapping.Wrap,
        });
        var quality = new ComboBox { Header = "Calidad", Width = AnalysisUi.PreviewWidth };
        quality.Items.Add("Normal · personas, rápido (MODNet)");
        quality.Items.Add("Alta · bordes finos y objetos, lento (BiRefNet)");
        quality.SelectedIndex = Math.Clamp(_lastQuality, 0, 1);
        panel.Children.Add(quality);
        var advice = new Shared.AiAdvicePanel();
        panel.Children.Add(advice.Panel);
        void Estimate() => advice.Show(VisionTools.EstimateRemoveBackground(modules, frames, quality.SelectedIndex == 1), () => quality.SelectedIndex = 0);
        Estimate();
        quality.SelectionChanged += (_, _) => Estimate();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        // La barra del diálogo es la de la acción (la de avisos): con varios clips, una mostraba el clip y la otra el total.
        var progress = new Views.Shared.OperationProgressView { Width = AnalysisUi.PreviewWidth, ShowMessage = false, ShowCancel = false, Visibility = Visibility.Collapsed, Operation = scope.Operation };
        panel.Children.Add(progress);
        panel.Children.Add(status);
        ContentDialog dialog = AnalysisUi.Dialog(root, RemoveBackgroundTitle, "Aplicar", panel, AnalysisApplyPhase.NeedsAnalysis);

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(scope.Token);
        ModuleJob? job = null;
        var mattes = new List<(Clip Clip, MatteVideo Matte)>();
        var failed = new List<string>();
        int current = 1;
        Task work = Task.CompletedTask;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        void ShowActivity()
        {
            ModuleActivityView view = ModuleActivity.Describe(job, cancel.IsCancellationRequested,
                works.Length == 1 ? "Recortando el sujeto" : $"Recortando el sujeto (clip {current} de {works.Length})");
            status.Text = view.Text;
            scope.Report(view.IsIndeterminate ? null : OperationProgress.PhaseFraction(current, works.Length, view.Progress), view.Text);
        }

        timer.Tick += (_, _) => ShowActivity();
        dialog.PrimaryButtonClick += (_, args) => Rodaje.App.Services.Crashes.UiTask.Run(AnalyzeBeforeApply(args));
        async Task AnalyzeBeforeApply(ContentDialogButtonClickEventArgs args)
        {
            // Apagado mientras corre el módulo: un segundo clic no lanza otro Run. Si falló, vuelve para reintentar.
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            try { if (mattes.Count == 0) { work = Run(); await work; } args.Cancel = mattes.Count == 0; }
            finally { dialog.IsPrimaryButtonEnabled = true; deferral.Complete(); }
        }
        ContentDialogResult? answer = await DialogGate.ShowAsync(dialog);
        timer.Stop();
        if (answer != ContentDialogResult.Primary)
        {
            await cancel.CancelAsync();
        }

        await (cancel.IsCancellationRequested ? services.LongActions.ShowCancellingAsync(RemoveBackgroundTitle, work, scope) : work);
        if (answer != ContentDialogResult.Primary || mattes.Count == 0)
        {
            mattes.ForEach(m => Delete(m.Matte.Path));
            return;
        }

        _lastQuality = quality.SelectedIndex;
        string sequenceId = session.SequenceId;
        var proposal = new ModuleProposal(RemoveBackgroundTitle, sequenceId,
            [.. mattes.Select(m => new PreviewMark(PreviewMarkKind.Range, m.Clip.Start, m.Clip.End, RemoveBackgroundTitle))],
            _ => [.. mattes.Select(m => (ICommand)Edits.SetImageMask(sequenceId, m.Clip.Id, LutReference.ForFile(m.Matte.Path), m.Matte.Start))]);
        if (Apply(services, proposal))
        {
            mattes.ForEach(m => (services.Content as EffectContent)?.ForgetMatte(m.Matte.Path));
            session.Notify(NotificationSeverity.Success, RemoveBackgroundTitle, single
                ? "Listo: la máscara está en la pestaña Máscaras (invertir, opacidad)."
                : QuickTools.Summary(mattes.Count, [.. unusable, .. failed]) + " Cada máscara está en la pestaña Máscaras de su clip.");
        }
        else
        {
            mattes.ForEach(m => Delete(m.Matte.Path));
        }

        async Task Run()
        {
            quality.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            failed.Clear();
            current = 1;
            timer.Start();
            string? failure = null;
            try
            {
                foreach ((Clip clip, MediaRef media) in works)
                {
                    job = null;
                    ShowActivity();
                    try
                    {
                        mattes.Add((clip, await VisionTools.RemoveBackgroundAsync(modules, module, ffmpeg, media.Path, clip, media.FrameRate!.Value,
                            quality.SelectedIndex == 1, AnalysisFolder(services), $"Quitar fondo de «{media.Name}»", cancel.Token, j => job = j)));
                    }
                    catch (Exception ex) when (ex is ModuleException or IOException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        // Un clip que falla no detiene a los demás: se cuenta al final.
                        string text = ex is ModuleException error ? ModuleManager.Friendly(module, error) : "No se pudo quitar el fondo: " + ex.Message;
                        failure ??= ex is ModuleException ? text : text + " El proyecto no cambió.";
                        failed.Add(text);
                    }

                    current = Math.Min(current + 1, works.Length);
                }

                status.Text = mattes.Count > 0 ? "Listo. Aplica para ver el resultado; un Ctrl+Z lo quita." : failure!;
                dialog.IsPrimaryButtonEnabled = true;
            }
            catch (OperationCanceledException)
            {
                // Cancelar a medias no deja unos clips sí y otros no.
                mattes.ForEach(m => Delete(m.Matte.Path));
                mattes.Clear();
                status.Text = "Cancelado. El proyecto no cambió.";
            }
            finally
            {
                timer.Stop();
                progress.Visibility = Visibility.Collapsed;
                // Lo que queda es revisar y aplicar: la barra de avisos no se queda en el último porcentaje.
                scope.Report(null, "");
                quality.IsEnabled = mattes.Count == 0;
            }
        }
    }

    public static async Task ReframeAsync(EditorServices services, LongActionScope scope)
    {
        EditorSession session = services.Session;
        (var clips, var skipped) = QuickTools.VideoTargets(session.Project, session.Sequence, session.SelectedClipIds, vision: true);
        if (clips.Count == 0 || services.Shell.XamlRoot is not { } root)
        {
            session.Notify(NotificationSeverity.Informational, ReframeTitle, skipped.Count > 0 ? skipped[0] : "Selecciona uno o varios clips de video.");
            return;
        }

        string sequenceId = session.SequenceId;
        (Clip Clip, MediaRef Media)[] targets = [.. clips.OrderBy(c => c.Start).Select(c => (c, session.Project.FindMedia(c.MediaId)!))];
        if (services.Modules is not { } modules || modules.FindByFunction(VisionTools.ReframeFunction) is not { } module)
        {
            session.Notify(NotificationSeverity.Informational, ReframeTitle, "Hace falta el módulo «Visión con IA». Instálalo desde Complementos › Módulos de IA.");
            return;
        }

        session.Pause();
        var panel = new StackPanel { Spacing = 8, Width = AnalysisUi.PreviewWidth };
        panel.Children.Add(new TextBlock
        {
            Text = targets.Length == 1 ? "Sigue al sujeto con un recorte suave. Selecciona varios clips para seguirlo entre planos."
                : $"Se analizarán {targets.Length} planos en orden. El recorte sustituye la posición y la escala de los planos que aceptes.",
            TextWrapping = TextWrapping.Wrap,
        });
        var aspect = new ComboBox { Header = "Formato", Width = AnalysisUi.PreviewWidth };
        foreach ((string label, _, _) in ReframeAspects)
        {
            aspect.Items.Add(label);
        }

        int current = ReframeAspects.ToList().FindIndex(a => a.Width * session.Sequence.Height == a.Height * session.Sequence.Width);
        aspect.SelectedIndex = Math.Max(0, current);
        panel.Children.Add(aspect);
        long editVersion = session.EditVersion;
        string? path = session.FilePath;
        bool local = path is not null && session.CollabHistory is null;
        var separate = new CheckBox
        {
            Content = "Guardar como versión independiente",
            IsEnabled = local,
        };
        var destination = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void ExplainDestination()
        {
            destination.Text = !local ? "Se aplicará aquí. Guarda el proyecto y sal de Sala para crear versiones."
                : separate.IsChecked == true ? "Se guardará en Archivo › Versiones del montaje. El montaje abierto conservará su formato."
                : "El formato se aplica a la secuencia entera. El seguimiento solo afecta a la selección.";
        }
        separate.Checked += (_, _) => ExplainDestination();
        separate.Unchecked += (_, _) => ExplainDestination();
        ExplainDestination();
        panel.Children.Add(separate);
        panel.Children.Add(destination);
        var subject = new ComboBox { Header = "Seguir", Width = AnalysisUi.PreviewWidth };
        subject.Items.Add("Rostros (YuNet)");
        subject.Items.Add("Personas de cuerpo entero (RT-DETRv2)");
        subject.SelectedIndex = Math.Clamp(_lastSubject, 0, 1);
        panel.Children.Add(subject);
        var advice = new Shared.AiAdvicePanel();
        var continuity = new CheckBox { Content = "Seguir al mismo sujeto entre planos", IsChecked = true };
        if (targets.Length > 1)
        {
            panel.Children.Add(continuity);
            panel.Children.Add(new TextBlock
            {
                Text = "Usa el color de la ropa del sujeto principal del primer plano visible. Revisa prendas parecidas. Desmarca para elegir el protagonista de cada plano.",
                TextWrapping = TextWrapping.Wrap,
            });
        }

        advice.Show(VisionTools.EstimateReframe(modules, clips));
        panel.Children.Add(advice.Panel);
        double smoothing = Math.Clamp(_lastSmoothing, 0, 1);
        Slider? smooth = null;
        smooth = AnalysisUi.Slider(panel, "Suavidad", 0, 1, smoothing, 0.05, v => string.Create(SpanishNumbers.Format, $"{v * 100:0} %"),
            () => smoothing = smooth!.Value);
        var progress = new Views.Shared.OperationProgressView { Width = AnalysisUi.PreviewWidth, ShowMessage = false, ShowCancel = false, Visibility = Visibility.Collapsed };
        var activity = new ModuleDialogActivity();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(progress);
        panel.Children.Add(status);
        var review = new StackPanel { Spacing = 2 };
        panel.Children.Add(review);
        ContentDialog dialog = AnalysisUi.Dialog(root, ReframeTitle, "Analizar", new ScrollViewer
        {
            Content = panel, MaxHeight = Math.Max(180, root.Size.Height - 240), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        }, AnalysisApplyPhase.NeedsAnalysis);

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(scope.Token);
        ModuleJob? job = null;
        var accepted = new List<(FramedShot Shot, CheckBox Choice)>();
        bool ready = false;
        int index = 0;
        Task work = Task.CompletedTask;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        void ShowActivity()
        {
            ModuleActivityView view = ModuleActivity.Describe(job, cancel.IsCancellationRequested, "Buscando al sujeto");
            progress.Operation = activity.Current(job, cancel.IsCancellationRequested);
            status.Text = targets.Length == 1 ? view.Text : $"Plano {index + 1} de {targets.Length} · {view.Text}";
            scope.Report(view.IsIndeterminate ? null : (index + view.Progress) / targets.Length, status.Text);
        }

        timer.Tick += (_, _) => ShowActivity();
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!ready)
            {
                args.Cancel = true;
                dialog.IsPrimaryButtonEnabled = false;
                work = Run();
            }
        };
        ContentDialogResult? answer = await DialogGate.ShowAsync(dialog);
        timer.Stop();
        if (answer != ContentDialogResult.Primary)
        {
            await cancel.CancelAsync();
        }

        await (cancel.IsCancellationRequested ? services.LongActions.ShowCancellingAsync(ReframeTitle, work, scope) : work);
        FramedShot[] chosen = [.. accepted.Where(a => a.Choice.IsChecked == true).Select(a => a.Shot)];
        if (answer != ContentDialogResult.Primary || cancel.IsCancellationRequested || chosen.Length == 0)
        {
            return;
        }

        _lastSubject = subject.SelectedIndex;
        _lastSmoothing = smoothing;
        if (session.EditVersion != editVersion || session.SequenceId != sequenceId || session.FilePath != path || session.IsInGesture
            || (separate.IsChecked == true && session.CollabHistory is not null))
        {
            session.Notify(NotificationSeverity.Informational, ReframeTitle, "El montaje cambió durante el análisis. Vuelve a seleccionar el clip.");
            return;
        }
        (_, int w, int h) = ReframeAspects[Math.Max(0, aspect.SelectedIndex)];
        Sequence sequence = session.Sequence;
        bool reshape = w * sequence.Height != h * sequence.Width;
        (int width, int height) = reshape ? ProjectFormats.Reshape(new AspectChoice("", "", w, h), sequence.Width, sequence.Height) : (sequence.Width, sequence.Height);
        ModuleProposal proposal = FramedShot.Proposal(sequence, width, height, chosen);
        if (separate.IsChecked == true && path is not null)
        {
            var snapshot = session.Project.Clone();
            try
            {
                var store = new ProjectVersions(path);
                ProjectVersion saved = await Task.Run(() => ReframeVersion.Save(store, snapshot, proposal, cancel.Token), cancel.Token);
                session.Notify(NotificationSeverity.Success, ReframeTitle, $"«{saved.Name}» está en Archivo › Versiones del montaje. El original sigue abierto.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Rodaje.Core.Serialization.ProjectFormatException)
            {
                session.Notify(NotificationSeverity.Error, ReframeTitle, "No se pudo crear la versión. El original se conserva. " +
                    "Prueba Archivo › Guardar como en una carpeta donde puedas escribir. " + ex.Message);
            }
        }
        else if (Apply(services, proposal))
        {
            session.Notify(NotificationSeverity.Success, ReframeTitle, string.Create(SpanishNumbers.Format,
                $"{chosen.Length} de {targets.Length} planos · {proposal.Preview.Count} keyframes · {ProjectFormats.AspectName(width, height)}. Ctrl+Z deshace el conjunto."));
        }

        async Task Run()
        {
            aspect.IsEnabled = separate.IsEnabled = subject.IsEnabled = smooth.IsEnabled = continuity.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            review.Children.Clear();
            accepted.Clear();
            var omitted = new List<string>(skipped);
            ShotContinuity? reference = targets.Length > 1 && continuity.IsChecked == true ? new ShotContinuity() : null;
            (_, int aw, int ah) = ReframeAspects[Math.Max(0, aspect.SelectedIndex)];
            try
            {
                for (index = 0; index < targets.Length; index++)
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    (Clip clip, MediaRef media) = targets[index];
                    job = null;
                    activity.Restart();
                    ShowActivity();
                    timer.Start();
                    ReframePlan plan = await VisionTools.ReframeAsync(modules, module, media.Path, clip, (double)aw / ah,
                        subject.SelectedIndex == 0, smoothing, $"Reencuadre de «{media.Name}»", cancel.Token, j => job = j, reference);
                    timer.Stop();
                    cancel.Token.ThrowIfCancellationRequested();
                    if (plan.DetectedFrames == 0)
                    {
                        omitted.Add($"Plano {index + 1} · {media.Name} sin coincidencias.");
                        continue;
                    }

                    bool uncertain = reference is not null && plan.DetectedFrames * 4 < plan.Frames;
                    string coverage = string.Create(SpanishNumbers.Format, $"{100.0 * plan.DetectedFrames / plan.Frames:0} % detectado");
                    var choice = new CheckBox
                    {
                        Content = new TextBlock
                        {
                            Text = $"{index + 1} · {media.Name} · {coverage}" + (uncertain ? " · Revisar" : ""),
                            TextWrapping = TextWrapping.Wrap, MaxWidth = AnalysisUi.PreviewWidth - 50,
                        },
                        IsChecked = !uncertain,
                    };
                    accepted.Add((new FramedShot(clip, media, plan), choice));
                    choice.Checked += (_, _) => EnableApply();
                    choice.Unchecked += (_, _) => EnableApply();
                    review.Children.Add(choice);
                }

                ready = accepted.Count > 0;
                status.Text = QuickTools.Summary(accepted.Count, omitted) + (ready ? " Elige qué planos aplicar."
                    : " Prueba otro tipo de sujeto o analiza cada plano por separado.");
                dialog.PrimaryButtonText = ready ? "Aplicar" : "Volver a analizar";
            }
            catch (OperationCanceledException)
            {
                status.Text = "Cancelado. El proyecto no cambió.";
            }
            catch (Exception ex) when (ex is ModuleException or IOException or InvalidOperationException)
            {
                status.Text = ex is ModuleException error ? ModuleManager.Friendly(module, error) : "No se pudo analizar. " + ex.Message + " El proyecto no cambió.";
            }
            finally
            {
                timer.Stop();
                progress.Visibility = Visibility.Collapsed;
                scope.Report(null, "");
                if (!ready)
                {
                    accepted.Clear();
                    review.Children.Clear();
                }

                aspect.IsEnabled = subject.IsEnabled = smooth.IsEnabled = continuity.IsEnabled = !ready;
                separate.IsEnabled = local;
                EnableApply();
            }
        }

        void EnableApply() => dialog.IsPrimaryButtonEnabled = !cancel.IsCancellationRequested
            && (!ready || accepted.Any(a => a.Choice.IsChecked == true));
    }

    /// <summary>Carpeta de los medios que crea Rodaje (la elegida en «Carpeta de medios generados», D-034).</summary>
    private static string AnalysisFolder(EditorServices services) =>
        GeneratedMedia.Ensure(services.Session.FilePath, services.Settings.Current.GeneratedMediaFolder);

    private static bool Apply(EditorServices services, ModuleProposal proposal)
    {
        if (services.Proposals is { } proposals)
        {
            proposals.Show(proposal);
            return proposals.Apply();
        }

        return services.Session.SequenceId == proposal.SequenceId && services.Session.Execute(proposal.CreateCommand(services.Session.Project));
    }

    private static void Delete(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Queda en la carpeta de medios generados; no estorba.
        }
    }
}
