using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Rodaje.Analysis.Speech;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Voice;
using Rodaje.App.Shell;
using Rodaje.App.Views.Analysis;
using Rodaje.App.Views.Inspector;
using Rodaje.App.Views.Subtitles;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media;
using Rodaje.Media.Audio;

namespace Rodaje.App.Views.Transcript;

/// <summary>Una misma revisión para una transcripción ya guardada y la propuesta de subtítulos.</summary>
internal static class SpeakerDialog
{
    public static async Task<SpeakerDraft?> ShowAsync(XamlRoot root, MediaRef media, MediaTranscript transcript, string primary)
    {
        if (DialogGate.IsOpen) return null;
        string path = media.Path;
        MediaTranscript original = transcript.Clone();
        var panel = new StackPanel { Spacing = 8, Width = AnalysisUi.PreviewWidth };
        panel.Children.Add(new TextBlock
        {
            Text = $"«{media.Name}» · Todo el medio. El análisis local agrupa voces por su sonido. Revisa los turnos breves o con voces superpuestas.",
            TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var settings = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var count = new ComboBox { Header = "Voces", Width = 158, IsEnabled = false };
        count.Items.Add("Automático");
        for (int i = 1; i <= SpeakerAnalysis.MaxGroups; i++) count.Items.Add(i == 1 ? "1 voz" : $"{i} voces");
        count.SelectedIndex = 0;
        var again = new Button { Content = "Reagrupar", IsEnabled = false, VerticalAlignment = VerticalAlignment.Bottom };
        ToolTipService.SetToolTip(again, "Reinicia esta propuesta con el número de voces elegido. No vuelve a leer el audio.");
        settings.Children.Add(count);
        settings.Children.Add(again);
        panel.Children.Add(settings);
        var keep = new CheckBox { Content = "Conservar las palabras que ya tienen hablante", IsChecked = true, Visibility = Visibility.Collapsed };
        panel.Children.Add(keep);
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Value = 0 };
        var status = new TextBlock { Text = "Analizando el audio…", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(progress, "Análisis de hablantes");
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        panel.Children.Add(progress);
        panel.Children.Add(status);
        var rows = new ObservableCollection<string>();
        var list = new ListView { ItemsSource = rows, Height = 170, SelectionMode = ListViewSelectionMode.Single };
        AutomationProperties.SetName(list, "Tramos del medio por hablante");
        panel.Children.Add(list);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        var choice = new ComboBox { Header = "Hablante del tramo", Width = 176 };
        var applyGroup = new Button { Content = "Toda esta voz", VerticalAlignment = VerticalAlignment.Bottom };
        ToolTipService.SetToolTip(applyGroup, "Aplica esta asignación a todos los tramos detectados como la misma voz.");
        var play = new Button { Content = "Escuchar", VerticalAlignment = VerticalAlignment.Bottom };
        controls.Children.Add(choice);
        controls.Children.Add(applyGroup);
        controls.Children.Add(play);
        panel.Children.Add(controls);
        var name = new TextBox { Header = "Nombre de la voz nueva", MaxLength = 128, Visibility = Visibility.Collapsed };
        panel.Children.Add(name);
        var dialog = AnalysisUi.Dialog(root, "Detectar hablantes", primary, panel);
        using var cancel = new CancellationTokenSource();
        using var player = new VoicePreviewPlayer();
        var analysis = new SpeakerAnalysis(original.Words, ClipAudioSource.SampleRate, ClipAudioSource.Channels);
        SpeakerDraft? draft = null;
        bool changing = false;
        int grouped = -1, preview = 0;

        string Label(int index)
        {
            SpeakerDraft.Turn turn = draft!.Turns[index];
            string speaker = turn.Choice < 0 ? "Sin cambios" : draft.Choices[turn.Choice].Name;
            string flag = turn.NeedsReview ? "Revisar · " : "";
            return $"{AutoSubtitles.Range(draft.Start(index), draft.End(index))}  {flag}{speaker} · {draft.Excerpt(index)}";
        }

        void Summary()
        {
            if (draft is null) return;
            int changed = draft.ChangeCount;
            int review = draft.Turns.Count(t => t.NeedsReview);
            string voices = draft.Groups == 1 ? "1 voz" : $"{draft.Groups} voces";
            status.Text = draft.Groups == 0
                ? "No hay voz clara durante las palabras transcritas. Puedes asignar hablantes a mano."
                : grouped != count.SelectedIndex ? "Pulsa «Reagrupar» para probar otra cantidad. Se reiniciarán las correcciones de esta propuesta."
                : $"{voices} · {changed} palabras por asignar · {review} tramos para revisar.";
            dialog.IsPrimaryButtonEnabled = changed > 0 && grouped == count.SelectedIndex;
        }

        void RefreshChoice()
        {
            if (changing || draft is null || list.SelectedIndex < 0) return;
            changing = true;
            int selected = draft.Turns[list.SelectedIndex].Choice;
            choice.ItemsSource = draft.Choices.Select(s => s.Name).Prepend("Sin cambios").ToList();
            choice.SelectedIndex = selected + 1;
            name.Visibility = draft.IsNew(selected) ? Visibility.Visible : Visibility.Collapsed;
            name.Text = draft.IsNew(selected) ? draft.Choices[selected].Name : "";
            changing = false;
            Summary();
        }

        void RefreshRows()
        {
            if (draft is null) return;
            int index = list.SelectedIndex;
            changing = true;
            for (int i = 0; i < rows.Count; i++)
            {
                string text = Label(i);
                if (rows[i] != text) rows[i] = text;
            }
            list.SelectedIndex = index;
            changing = false;
            RefreshChoice();
        }

        void StopPreview()
        {
            preview++;
            player.Stop();
            play.Content = "Escuchar";
            play.IsEnabled = true;
        }

        async Task ListenAsync()
        {
            if (draft is null || list.SelectedIndex < 0) return;
            if (player.IsPlaying) { StopPreview(); return; }
            int request = ++preview;
            Time start = draft.Start(list.SelectedIndex), end = draft.End(list.SelectedIndex);
            play.IsEnabled = false;
            try
            {
                float[] audio = await Task.Run(() => ReadPreview(path, start, end, cancel.Token), cancel.Token);
                if (request != preview || cancel.IsCancellationRequested) return;
                play.IsEnabled = true;
                if (audio.Length == 0) { status.Text = "No hay audio en este tramo."; return; }
                player.Play(audio, ClipAudioSource.Channels, ClipAudioSource.SampleRate);
                if (player.Problem is { } problem) { status.Text = problem; StopPreview(); return; }
                play.Content = "Detener";
                while (request == preview && player.IsPlaying) await Task.Delay(100, cancel.Token);
                if (request == preview) StopPreview();
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or MediaException or UnauthorizedAccessException or InvalidOperationException)
            {
                if (request == preview) { StopPreview(); status.Text = "No se pudo escuchar el tramo. " + ex.Message; }
            }
        }

        async Task AnalyzeAsync(bool decode)
        {
            StopPreview();
            grouped = count.SelectedIndex;
            count.IsEnabled = again.IsEnabled = dialog.IsPrimaryButtonEnabled = false;
            progress.Visibility = Visibility.Visible;
            progress.IsIndeterminate = !decode;
            changing = true;
            rows.Clear();
            controls.Visibility = name.Visibility = Visibility.Collapsed;
            changing = false;
            try
            {
                var updates = new Progress<double>(v => { if (!cancel.IsCancellationRequested) progress.Value = v; });
                SpeakerDraft result = await Task.Run(() =>
                {
                    if (decode) ClipAudioSource.Decode(path, Time.Zero, original.MediaDuration, analysis, updates, cancel.Token);
                    return new SpeakerDraft(original, analysis.Group(grouped, cancel.Token));
                }, cancel.Token);
                if (cancel.IsCancellationRequested) return;
                draft = result;
                draft.KeepAssigned = keep.IsChecked == true;
                keep.Visibility = draft.HasAssigned ? Visibility.Visible : Visibility.Collapsed;
                count.IsEnabled = true;
                changing = true;
                for (int i = 0; i < draft.Turns.Count; i++) rows.Add(Label(i));
                changing = false;
                if (rows.Count > 0)
                {
                    controls.Visibility = Visibility.Visible;
                    list.SelectedIndex = 0;
                }
                Summary();
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception ex) when (ex is MediaException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                status.Text = "No se pudo analizar el audio. " + ex.Message;
            }
            finally
            {
                progress.Visibility = Visibility.Collapsed;
            }
        }

        list.SelectionChanged += (_, _) => { if (!changing) { StopPreview(); RefreshChoice(); } };
        play.Click += (_, _) => UiTask.Run(ListenAsync());
        keep.Click += (_, _) => { if (draft is not null) { draft.KeepAssigned = keep.IsChecked == true; Summary(); } };
        count.SelectionChanged += (_, _) => { again.IsEnabled = count.SelectedIndex != grouped; Summary(); };
        choice.SelectionChanged += (_, _) =>
        {
            if (changing || draft is null || choice.SelectedIndex < 0 || list.SelectedIndex < 0) return;
            draft.Assign(list.SelectedIndex, choice.SelectedIndex - 1, sameVoice: false);
            // RefreshRows vuelve a llenar este mismo desplegable. Espera a que WinUI termine la selección.
            choice.DispatcherQueue.RunAfterEvent(RefreshRows);
        };
        applyGroup.Click += (_, _) =>
        {
            if (draft is null || list.SelectedIndex < 0) return;
            draft.Assign(list.SelectedIndex, choice.SelectedIndex - 1, sameVoice: true);
            RefreshRows();
        };
        name.TextChanged += (_, _) =>
        {
            if (changing || draft is null || !draft.IsNew(choice.SelectedIndex - 1)) return;
            if (!draft.Rename(choice.SelectedIndex - 1, name.Text))
            {
                status.Text = "Escribe un nombre distinto para esta voz.";
                dialog.IsPrimaryButtonEnabled = false;
                return;
            }

            Summary();
        };
        name.LostFocus += (_, _) => { if (!changing && name.Visibility == Visibility.Visible) RefreshRows(); };

        Task current = AnalyzeAsync(decode: true);
        again.Click += (_, _) => UiTask.Run(current = AnalyzeAsync(decode: false));
        ContentDialogResult? answer = await DialogGate.ShowAsync(dialog);
        StopPreview();
        await cancel.CancelAsync();
        await current;
        return answer == ContentDialogResult.Primary ? draft : null;
    }

    private static float[] ReadPreview(string path, Time start, Time end, CancellationToken token)
    {
        int frames = (int)Math.Clamp((end - start).ToSamples(ClipAudioSource.SampleRate), 0, 6 * ClipAudioSource.SampleRate);
        var buffer = new float[frames * ClipAudioSource.Channels];
        using AudioDecoder decoder = AudioDecoder.Open(path);
        decoder.Seek(start);
        int done = 0;
        while (done < buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int read = decoder.Read(buffer.AsSpan(done));
            if (read == 0) break;
            done += read * ClipAudioSource.Channels;
        }
        return done == buffer.Length ? buffer : buffer[..done];
    }
}
