using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.Analysis.Video;
using Rodaje.App.Services;
using Rodaje.App.Services.Inspector;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Format;
using Rodaje.App.Shell;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;

namespace Rodaje.App.Views.Analysis;

/// <summary>
/// «Estabilizar»: analiza el movimiento de cada clip elegido (o lo toma de la caché), muestra cuánto temblor queda y cuánto
/// se acerca la imagen con cada ajuste (las cifras, del primero) y, al aceptar, pone el efecto en todos en un paso del historial.
/// </summary>
internal static class StabilizeDialog
{
    public static async Task ShowAsync(EditorServices services, LongActionScope? scope = null)
    {
        EditorSession session = services.Session;
        (IReadOnlyList<Clip> clips, IReadOnlyList<string> locked) = QuickTools.VideoTargets(session.Project, session.Sequence, session.SelectedClipIds);
        if (clips.Count == 0 || services.Shell.XamlRoot is not { } root)
        {
            session.Notify(NotificationSeverity.Informational, "Estabilizar", locked is [var why, ..] ? why : "Selecciona un clip de video.");
            return;
        }

        Clip clip = clips[0];
        var skipped = new List<string>(locked);
        EffectInstance? existing = clip.Effects.Find(e => e.Type == BuiltInEffects.Stabilize);
        double intensityValue = existing?.Parameters.GetValueOrDefault(BuiltInEffects.StabilizeParameters.Intensity)?.Value ?? 0.5;
        bool cropValue = existing?.Options.GetValueOrDefault(BuiltInEffects.StabilizeOptions.Crop) != "off";

        var panel = new StackPanel { Spacing = 2, Width = AnalysisUi.PreviewWidth };
        var status = new TextBlock { Text = "Analizando el movimiento…", TextWrapping = TextWrapping.Wrap };
        var progress = new ProgressBar { Maximum = 1, Width = AnalysisUi.PreviewWidth };
        panel.Children.Add(status);
        panel.Children.Add(progress);

        StabilizationStore store = StabilizationStore.Default;
        var analyses = new List<(string ClipId, string Key, MotionTrack Track)>();
        Slider? intensity = null;
        CheckBox? crop = null;
        void Refresh()
        {
            if (analyses.Count == 0 || intensity is null || crop is null)
            {
                return;
            }

            var a = analyses[0];

            StabilizationResult result = a.Track.Stabilize(new StabilizeOptions(intensity.Value, crop.IsChecked == true));
            double pixels = a.Track.Height;
            double reliable = a.Track.Motions.Count(m => m.Inliers > 0) / (double)Math.Max(1, a.Track.Motions.Count - 1);
            status.Text = string.Create(SpanishNumbers.Format,
                $"Temblor: {result.ShakeBefore * pixels:0.0} → {result.ShakeAfter * pixels:0.00} px por fotograma² " +
                $"({(result.ShakeBefore > 0 ? 1 - (result.ShakeAfter / result.ShakeBefore) : 0):P0} menos). " +
                $"Acercamiento: {result.Zoom - 1:P0}. Fotogramas con movimiento medido: {Math.Min(1, reliable):P0}.")
                + (analyses.Count > 1 ? $" Son las cifras del primer clip; el ajuste vale para los {analyses.Count}." : "");
        }

        intensity = AnalysisUi.Slider(panel, "Intensidad", 0, 1, intensityValue, 0.05,
            v => string.Create(SpanishNumbers.Format, $"{v * 100:0} %"), Refresh);
        crop = new CheckBox { Content = "Recortar el borde automáticamente", IsChecked = cropValue };
        crop.Checked += (_, _) => Refresh();
        crop.Unchecked += (_, _) => Refresh();
        panel.Children.Add(crop);

        ContentDialog dialog = AnalysisUi.Dialog(root, "Estabilizar", "Aplicar", panel, AnalysisApplyPhase.NeedsAnalysis);
        using var cancel = new CancellationTokenSource();
        Task work = Analyze();
        dialog.PrimaryButtonClick += (_, args) => Rodaje.App.Services.Crashes.UiTask.Run(WaitForAnalysis(args));
        async Task WaitForAnalysis(ContentDialogButtonClickEventArgs args)
        {
            // Apagado mientras se espera: un segundo clic no cuenta. Analyze lo vuelve a encender si terminó bien.
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            try { await work; args.Cancel = analyses.Count == 0; }
            finally { deferral.Complete(); }
        }
        ContentDialogResult? answer = await DialogGate.ShowAsync(dialog);
        await cancel.CancelAsync();
        try
        {
            await work;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (answer != ContentDialogResult.Primary)
        {
            return;
        }

        List<ICommand> commands = [.. analyses.Where(a => session.Sequence.FindClip(a.ClipId) is not null)
            .Select(a => (ICommand)VideoAnalysisEdits.Stabilize(session.SequenceId, a.ClipId, a.Key, intensity.Value, crop.IsChecked == true))];
        if (InspectorTargets.AsOneStep(commands) is { } step && session.Execute(step) && clips.Count + locked.Count > 1)
        {
            session.Notify(NotificationSeverity.Success, "Estabilizar", QuickTools.Summary(commands.Count, skipped),
                new NotificationAction("Deshacer", () => session.Undo()));
        }

        async Task Analyze()
        {
            string? failure = null;
            for (int i = 0; i < clips.Count; i++)
            {
                int index = i;
                string message = clips.Count == 1 ? "Analizando el movimiento…" : $"Analizando el movimiento: clip {i + 1} de {clips.Count}…";
                status.Text = message;
                try
                {
                    (string key, MotionTrack track) = await ClipVideoSource.AnalyzeMotionAsync(session, clips[i], store,
                        new Progress<double>(p => scope?.Report(progress.Value = (index + p) / clips.Count, message)), cancel.Token);
                    analyses.Add((clips[i].Id, key, track));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Un clip que no se puede analizar no detiene a los demás: se cuenta al final.
                    failure ??= ex.Message;
                    skipped.Add(ex.Message);
                }
            }

            progress.Visibility = Visibility.Collapsed;
            if (analyses.Count == 0)
            {
                status.Text = $"No se pudo analizar el video: {failure}";
                return;
            }

            scope?.Report(1, "Análisis listo");
            Refresh();
            dialog.IsPrimaryButtonEnabled = true;
        }
    }
}
