using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Views.Analysis;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Media.Probe;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    private static async Task MontageAsync(MainWindow window)
    {
        if (Environment.GetEnvironmentVariable("RODAJE_DOS_PLANOS") is not { Length: > 0 } folder) return;
        var services = window.ServicesForSelfTest;
        var session = services.Session;
        string path = Path.Combine(folder, "montaje.mkv");
        var media = new MediaRef { Id = "prueba-montaje", Name = "Recorrido", Path = path };
        (await Task.Run(() => MediaProbe.Probe(path))).ApplyTo(media);
        string original = ProjectSerializer.Serialize(session.Project);
        string id = session.SequenceId;
        string[] selected = [.. session.SelectedClipIds];
        int history = session.History.Count;
        try
        {
            if (!session.Execute(new AddMediaCommand(media))) throw new InvalidOperationException("No se pudo importar el material de prueba.");
            session.Select([]);
            Task showing = services.LongActions.RunAsync(ShellShortcuts.Montage, MontageDialog.Title,
                scope => MontageDialog.ShowAsync(services, scope), canCancel: true);
            ContentDialog dialog = await SpeechPopupAsync(window, showing, MontageDialog.Title);
            try
            {
                var panel = (StackPanel)((ScrollViewer)dialog.Content).Content;
                var settings = (StackPanel)panel.Children[0];
                var choices = settings.Children.OfType<ComboBox>();
                var style = choices.Single(c => AutomationProperties.GetAutomationId(c) == "MontageStyle");
                var material = choices.Single(c => AutomationProperties.GetAutomationId(c) == "MontageMaterial");
                foreach (var preset in MontagePreset.All) style.SelectedItem = preset.Label;
                style.SelectedIndex = 0;
                material.SelectedIndex = material.Items.Count - 1;
                if (style.Items.Count != 8 || !dialog.IsPrimaryButtonEnabled)
                    throw new InvalidOperationException("No se pudieron seleccionar el estilo y la toma.");
                settings.Children.OfType<CheckBox>().Single(c => AutomationProperties.GetAutomationId(c) == "MontageReview").IsChecked = true;
                await Task.Delay(150);
                PressPrimary(dialog);
                await SpeechReadyAsync(() => dialog.SecondaryButtonText == "Cambiar opciones" && dialog.IsSecondaryButtonEnabled,
                    "No se pudo revisar el primer estilo.", 60);
                await Task.Delay(150);
                PressDialogButton(dialog, secondary: true);
                await SpeechReadyAsync(() => settings.Visibility == Visibility.Visible && dialog.PrimaryButtonText == "Montar",
                    "No se pudo volver de los cortes a las opciones.");
                if (material.SelectedIndex != material.Items.Count - 1 || style.SelectedIndex != 0)
                    throw new InvalidOperationException("Se perdieron las opciones al volver a la configuración.");
                string? selectedSource = material.SelectedItem?.ToString();
                style.SelectedIndex = 4;
                if (material.SelectedItem?.ToString() != selectedSource)
                    throw new InvalidOperationException("El cambio de estilo perdió la toma escogida.");
                var raise = settings.Children.OfType<CheckBox>().Single(c => AutomationProperties.GetAutomationId(c) == "MontageRaiseCaptions");
                if (raise.Visibility != Visibility.Visible) throw new InvalidOperationException("Falta la opción de subir subtítulos.");
                raise.IsChecked = true;
                await CaptureElementAsync(dialog, "montaje-automatico");
                PressPrimary(dialog);
                await SpeechReadyAsync(() => dialog.PrimaryButtonText != "Montar" && dialog.IsPrimaryButtonEnabled,
                    "El montaje no llegó a la revisión.", 155);
                if (dialog.PrimaryButtonText != "Crear secuencia") throw new InvalidOperationException(panel.Children.OfType<TextBlock>().Single().Text);
                var list = panel.Children.OfType<ListView>().Single();
                await CaptureElementAsync(dialog, "montaje-cortes");
                if (list.Items.Count < 2 || list.SelectedItems.Count != list.Items.Count)
                    throw new InvalidOperationException($"El montaje presentó {list.Items.Count} cortes y marcó {list.SelectedItems.Count}.");
                list.SelectedItems.Clear();
                if (dialog.IsPrimaryButtonEnabled) throw new InvalidOperationException("Se permitió un montaje vacío.");
                list.SelectAll();
                PressPrimary(dialog);
                await showing.WaitAsync(TimeSpan.FromSeconds(45));
            }
            finally
            {
                if (!showing.IsCompleted) dialog.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(45));
            }

            var sequence = session.Sequence;
            if (sequence.Id == id || sequence.Width != 1080 || sequence.Height != 1920 || sequence.AudioTracks[0].Clips.Count < 2
                || !sequence.VideoTracks.Exists(t => t.Role == TrackRoles.Subtitles))
                throw new InvalidOperationException("El montaje vertical no abrió la nueva secuencia con voz y subtítulos.");
            // El destino ya puede tener tamaño vertical mientras el decodificador sigue preparando su primera imagen.
            var first = await CaptureSettledAsync(services.Player, f => f.Composition.LayersDrawn > 0 && MeanLuma(f, 0, 1) > 20);
            if (first.Width * 16 != first.Height * 9 || MeanLuma(first, 0, 1) <= 20)
                throw new InvalidOperationException($"El visor del montaje no presentó la primera imagen vertical ({first.Width} × {first.Height}).");
            var cue = sequence.VideoTracks.First(t => t.Role == TrackRoles.Subtitles).Clips.MaxBy(c => c.End - c.Start)!;
            session.Seek(cue.Start + Time.FromTicks((cue.End - cue.Start).Ticks / 2));
            var frame = await CaptureSettledAsync(services.Player, f => f.TimelineTime >= cue.Start && f.TimelineTime < cue.End
                && f.Composition.LayersDrawn >= 2 && MeanLuma(f, 0, 1) > 20);
            if (frame.Width * 16 != frame.Height * 9 || frame.Composition.LayersDrawn < 2 || MeanLuma(frame, 0, 1) <= 20
                || frame.TimelineTime < cue.Start || frame.TimelineTime >= cue.End)
                throw new InvalidOperationException($"El visor no compuso la imagen y el texto del montaje en {frame.TimelineTime} ({frame.Composition.LayersDrawn} capas).");
            await SaveFrameAsync(frame, "montaje-visor");
            await CaptureAsync(window, "montaje-vertical");
            if (!session.OpenMontage(id) || !session.OpenMontage(sequence.Id) || !session.Undo() || session.SequenceId != id
                || !session.Undo() || ProjectSerializer.Serialize(session.Project) != original)
                throw new InvalidOperationException("No se recuperó el montaje original.");
        }
        finally
        {
            while (session.History.Count > history && session.Undo()) { }
            session.Select(selected);
        }
    }
}
