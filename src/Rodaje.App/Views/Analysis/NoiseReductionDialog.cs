using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Rodaje.App.Services;
using Rodaje.App.Services.Inspector;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Format;
using Rodaje.App.Services.Modules;
using Rodaje.App.Shell;
using Rodaje.App.Views.Shared;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Analysis;

/// <summary>
/// «Reducir ruido»: limpia la voz de cada clip elegido con modulo-audio-ia (DeepFilterNet3), deja comparar el original,
/// el limpio y lo eliminado del primero y, al aplicar, pasa los clips a su audio limpio en un paso del
/// historial. Cancelar o cerrar deja el proyecto como estaba.
/// </summary>
internal static class NoiseReductionDialog
{
    public static async Task ShowAsync(EditorServices services, LongActionScope? scope = null)
    {
        EditorSession session = services.Session;
        const string Title = "Reducir ruido";
        IReadOnlyList<Clip> selected = NoiseReduction.TargetClips(session.Sequence, session.SelectedClipIds, c => ClipAudioSource.HasAudio(session, c));
        if (selected.Count == 0 || services.Shell.XamlRoot is not { } root)
        {
            session.Notify(NotificationSeverity.Informational, Title, "Selecciona un clip con voz que esté en una pista de audio (o un video con su audio enlazado).");
            return;
        }

        if (services.Modules is not { } modules || modules.FindByFunction(NoiseReduction.Function) is not { } module)
        {
            session.Notify(NotificationSeverity.Informational, Title, "Hace falta el módulo «Audio con IA». Instálalo desde Complementos › Módulos de IA.");
            return;
        }

        var works = new List<(Clip Clip, MediaRef Media, (Time Start, Time End) Window)>();
        var skipped = new List<string>();
        foreach (Clip candidate in selected)
        {
            MediaRef? found = session.Project.FindMedia(candidate.MediaId);
            (Time Start, Time End) span = found is null ? default : NoiseReduction.Window(candidate, found.Duration);
            string? why = QuickTools.Locked(session.Sequence, candidate.Id)
                ?? (candidate.Speed is { Freeze: true } || found is null ? "Un fotograma congelado no tiene sonido que limpiar."
                    : span.End - span.Start > NoiseReduction.MaxSpan ? "El clip dura más de una hora: córtalo y limpia cada parte." : null);
            if (why is null)
            {
                works.Add((candidate, found!, span));
            }
            else
            {
                skipped.Add(why);
            }
        }

        if (works.Count == 0)
        {
            session.Notify(NotificationSeverity.Informational, Title, skipped[0]);
            return;
        }

        bool several = selected.Count > 1;

        session.Pause();
        var panel = new StackPanel { Spacing = 4, Width = AnalysisUi.PreviewWidth };
        var status = new TextBlock { Text = "Limpiando la voz…", TextWrapping = TextWrapping.Wrap };
        var progress = new Views.Shared.OperationProgressView { Width = AnalysisUi.PreviewWidth, ShowMessage = false, ShowCancel = false };
        var activity = new ModuleDialogActivity();
        panel.Children.Add(status);
        panel.Children.Add(progress);
        var advice = new Shared.AiAdvicePanel();
        advice.Show(NoiseReduction.Estimate(modules, (Time.Zero, works.Aggregate(Time.Zero, (t, w) => t + (w.Window.End - w.Window.Start)))));
        panel.Children.Add(advice.Panel);

        var listen = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed };
        var play = new Button { Content = "Escuchar" };
        var original = new ToggleButton { Content = "A · Original" };
        var cleaned = new ToggleButton { Content = "B · Limpio", IsChecked = true };
        var removed = new ToggleButton { Content = "C · Eliminado" };
        ToolTipService.SetToolTip(removed, "Escucha solo lo que se quitará. Si oyes partes de la voz, baja la intensidad.");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(removed, "C, escuchar solo lo eliminado");
        listen.Children.Add(play);
        listen.Children.Add(original);
        listen.Children.Add(cleaned);
        listen.Children.Add(removed);
        panel.Children.Add(listen);

        // La preescucha se carga después de limpiar y se suelta si el diálogo ya se cerró.
        var preview = new DialogOwned<NoisePreview>();
        Slider? intensity = null;
        double reduction = NoiseReduction.MaxReductionDb;
        intensity = AnalysisUi.Slider(panel, "Cuánto ruido se quita", 6, NoiseReduction.MaxReductionDb, reduction, 1,
            v => v >= NoiseReduction.MaxReductionDb ? "todo" : string.Create(SpanishNumbers.Format, $"hasta {v:0} dB"), () =>
            {
                reduction = intensity!.Value;
                preview.Value?.ReductionDb = reduction;
            });
        intensity.IsEnabled = false;
        const string normalHint = "Con menos intensidad queda algo del ambiente y la voz suena más natural.";
        var hint = new TextBlock
        {
            Text = normalHint,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
        };
        panel.Children.Add(hint);
        var saveIn = new GeneratedFolderRow(services);
        panel.Children.Add(saveIn.Element);

        void Choose(NoiseMonitor mode)
        {
            original.IsChecked = mode == NoiseMonitor.Original;
            cleaned.IsChecked = mode == NoiseMonitor.Clean;
            removed.IsChecked = mode == NoiseMonitor.Removed;
            hint.Text = mode == NoiseMonitor.Removed
                ? "Si oyes partes de la voz, baja la intensidad. Aplicar guarda el audio limpio (B)."
                : normalHint;
            preview.Value?.Mode = mode;
        }

        original.Click += (_, _) => Choose(NoiseMonitor.Original);
        cleaned.Click += (_, _) => Choose(NoiseMonitor.Clean);
        removed.Click += (_, _) => Choose(NoiseMonitor.Removed);
        play.Click += (_, _) =>
        {
            if (preview.Value is not { } listening)
            {
                return;
            }

            if (listening.IsPlaying)
            {
                listening.Stop();
                play.Content = "Escuchar";
            }
            else if (listening.Play(out string? problem))
            {
                play.Content = "Detener";
            }
            else
            {
                status.Text = "No hay salida de audio: " + problem;
            }
        };

        ContentDialog dialog = AnalysisUi.Dialog(root, Title, "Aplicar", panel, AnalysisApplyPhase.NeedsAnalysis);
        using var cancel = new CancellationTokenSource();
        ModuleJob? job = null;
        int current = 1;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        void ShowActivity()
        {
            string label = works.Count == 1 ? "Limpiando la voz" : $"Limpiando la voz (clip {current} de {works.Count})";
            ModuleActivityView view = ModuleActivity.Describe(job, cancel.IsCancellationRequested, label);
            progress.Operation = activity.Current(job, cancel.IsCancellationRequested);
            scope?.Report(view.IsIndeterminate ? null : (current - 1 + view.Progress) / works.Count, view.IsIndeterminate ? view.Text : label + "…");
            status.Text = view.Text;
        }

        timer.Tick += (_, _) => ShowActivity();
        ShowActivity();
        timer.Start();

        var results = new List<(Clip Clip, MediaRef Media, CleanAudio Clean)>();
        string? failure = null;
        Task work = CleanAll();
        Task ready = Prepare();
        dialog.PrimaryButtonClick += (_, args) => Rodaje.App.Services.Crashes.UiTask.Run(WaitForReady(args));
        async Task WaitForReady(ContentDialogButtonClickEventArgs args)
        {
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            try { await ready; args.Cancel = results.Count == 0; }
            finally { deferral.Complete(); }
        }
        ContentDialogResult? answer = await DialogGate.ShowAsync(dialog);
        timer.Stop();
        preview.Close();
        if (answer != ContentDialogResult.Primary)
        {
            await cancel.CancelAsync();
        }

        try
        {
            await (cancel.IsCancellationRequested ? services.LongActions.ShowCancellingAsync(Title, ready, scope) : ready);
        }
        catch (OperationCanceledException)
        {
        }

        if (answer != ContentDialogResult.Primary || results.Count == 0)
        {
            results.ForEach(c => Delete(c.Clean.Path));
            return;
        }

        var commands = new List<ICommand>();
        var files = new List<string>();
        foreach ((Clip clip, MediaRef media, CleanAudio clean) in results)
        {
            scope?.Report(null, "Guardando el audio limpio…");
            string path;
            try
            {
                path = await Task.Run(() => NoiseReduction.Final(clean, reduction));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                skipped.Add("No se pudo guardar el audio limpio: " + ex.Message);
                Delete(clean.Path);
                continue;
            }

            if (!ReferenceEquals(path, clean.Path))
            {
                Delete(clean.Path);
            }

            try
            {
                path = MoveTo(path, saveIn.Folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                session.Notify(NotificationSeverity.Warning, Title, $"No se pudo mover el audio limpio a la carpeta elegida; queda en {Path.GetDirectoryName(path)}.");
            }

            if (session.Sequence.FindClip(clip.Id) is null)
            {
                Delete(path);
                continue;
            }

            files.Add(path);
            MediaRef cleanMedia = NoiseReduction.Media(Guid.NewGuid().ToString("N"), clean with { Path = path }, media.Name + " (sin ruido)");
            commands.Add(NoiseReduction.Command(session.SequenceId, clip.Id, cleanMedia, clean.Offset));
        }

        if (InspectorTargets.AsOneStep(commands) is not { } step || !session.Execute(step))
        {
            files.ForEach(Delete);
            if (commands.Count == 0 && skipped.Count > 0)
            {
                session.Notify(NotificationSeverity.Error, Title, QuickTools.Summary(0, skipped));
            }
        }
        else if (several)
        {
            session.Notify(NotificationSeverity.Success, Title, QuickTools.Summary(commands.Count, skipped),
                new NotificationAction("Deshacer", () => session.Undo()));
        }

        async Task CleanAll()
        {
            foreach ((Clip clip, MediaRef media, (Time Start, Time End) window) in works)
            {
                job = null;
                activity.Restart();
                try
                {
                    results.Add((clip, media, await NoiseReduction.RunAsync(modules, module, media.Path, window, saveIn.Folder,
                        $"Reducir ruido de «{media.Name}»", cancel.Token, j => job = j)));
                }
                catch (Exception ex) when (ex is ModuleException or IOException or InvalidOperationException)
                {
                    // Un clip que falla no detiene a los demás: se cuenta al final.
                    string why = ex is ModuleException error ? ModuleManager.Friendly(module, error) : "No se pudo limpiar: " + ex.Message;
                    failure ??= why;
                    skipped.Add(why);
                }

                current = Math.Min(current + 1, works.Count);
            }
        }

        async Task Prepare()
        {
            try
            {
                await work;
                if (results.Count == 0)
                {
                    throw new InvalidOperationException(failure);
                }

                (Clip clip, _, CleanAudio clean) = results[0];
                Time at = session.Sequence.FindClip(clip.Id) is { } found && session.Position >= found.Clip.Start && session.Position < found.Clip.End
                    ? found.Clip.ToSourceTime(session.Position)
                    : clip.SourceIn;
                if (preview.IsClosed)
                {
                    return;
                }

                NoisePreview loaded = await Task.Run(() => NoisePreview.Load(clean, at));
                if (!preview.TrySet(loaded))
                {
                    return;
                }

                loaded.ReductionDb = reduction;
                progress.Visibility = Visibility.Collapsed;
                status.Text = results.Count == 1 ? "Compara la voz y escucha qué se elimina antes de aplicar."
                    : $"Compara el primer clip. La intensidad se aplicará a los {results.Count} clips.";
                listen.Visibility = Visibility.Visible;
                intensity.IsEnabled = true;
                dialog.IsPrimaryButtonEnabled = true;
                timer.Stop();
            }
            catch (Exception ex) when (ex is ModuleException or IOException or InvalidOperationException)
            {
                status.Text = results.Count == 0 && failure is not null ? failure : "No se pudo limpiar: " + ex.Message;
                progress.Visibility = Visibility.Collapsed;
                dialog.IsPrimaryButtonEnabled = false;
                timer.Stop();
            }
        }
    }

    /// <summary>Si la persona cambió de carpeta mientras se limpiaba, el WAV se pasa a la nueva.</summary>
    private static string MoveTo(string path, string folder)
    {
        if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        string target = Path.Combine(folder, Path.GetFileName(path));
        File.Move(path, target);
        return target;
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
