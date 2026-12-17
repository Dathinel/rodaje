using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Format;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Voice;
using Rodaje.App.Shell;
using Rodaje.App.Views.Analysis;
using Rodaje.App.Views.Shared;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Presentation;

namespace Rodaje.App.Views.Voice;

internal static class DubbingDialog
{
    private const string Title = "Doblar pista de subtítulos";
    private const double Width = 440;

    public static async Task ShowAsync(EditorServices services, LongActionScope? scope, VoiceCatalog? known = null, VoiceSettings? initial = null)
    {
        EditorSession session = services.Session;
        if (services.Shell.XamlRoot is not { } root) return;
        if (services.Modules is not { } modules || modules.Find(VoiceSynthesis.ModuleId) is null)
        {
            session.Notify(NotificationSeverity.Informational, Title, ModuleVoiceSynthesizer.NotInstalled);
            return;
        }

        Project project = session.Project;
        Sequence sequence = session.Sequence;
        Track[] tracks = [.. sequence.VideoTracks.Where(DubbingSource.IsSource).Reverse()];
        if (tracks.Length == 0)
        {
            session.Notify(NotificationSeverity.Informational, Title, "Crea o importa una pista de subtítulos con texto activado para doblarla.");
            return;
        }

        var synth = new ModuleVoiceSynthesizer(modules);
        VoiceSettings defaults = (initial ?? services.Settings.Current.Voice.ToSettings("")).Clamped();
        int preferred = Array.FindIndex(tracks, t => t.Clips.Exists(c => session.SelectedClipIds.Contains(c.Id)));
        var track = new ComboBox
        {
            Header = "Pista de subtítulos", Width = Width, ItemsSource = tracks.Select(t => t.Name).ToArray(),
            SelectedIndex = Math.Max(0, preferred),
        };
        var language = new ComboBox { Header = "Idioma del texto", Width = 214 };
        var mainVoice = new ComboBox { Header = "Voz general", Width = 214 };
        var speed = new NumberBox
        {
            Header = "Velocidad (×)", Minimum = VoiceSettings.MinSpeed, Maximum = VoiceSettings.MaxSpeed,
            SmallChange = 0.05, LargeChange = 0.25, Value = defaults.Speed, Width = 154,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
        };
        var fit = new CheckBox { Content = "Ajustar frases largas (hasta +35 %)", IsChecked = true, VerticalAlignment = VerticalAlignment.Bottom };
        ToolTipService.SetToolTip(fit, "Si la frase se pasa de tiempo, se prueba una lectura más rápida sin superar 2×.");
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
        var phrase = new ComboBox { Header = "Frase", Width = Width };
        var speakerVoice = new ComboBox { Width = 214 };
        var lineVoice = new ComboBox { Header = "Solo esta frase", Width = 214 };
        var script = new TextBox { Header = "Texto del doblaje", TextWrapping = TextWrapping.Wrap, MaxHeight = 90 };
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var next = new HyperlinkButton { Content = "Siguiente exceso", Padding = new Thickness(0), Visibility = Visibility.Collapsed };
        var accept = new CheckBox { Content = "Conservar las frases completas aunque se pasen de tiempo", Visibility = Visibility.Collapsed };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var progress = new OperationProgressView { Width = Width };
        var save = new GeneratedFolderRow(services);
        var destination = new Expander { Header = "Carpeta de medios generados", Width = Width, Content = save.Element };
        var panel = new StackPanel
        {
            Spacing = 6,
            Width = Width,
            Children =
            {
                track, Row(language, mainVoice), Row(speed, fit), summary, phrase, Row(speakerVoice, lineVoice), script,
                detail, next, accept, destination, progress, status,
            },
        };
        var scroll = new ScrollViewer
        {
            Content = panel, MaxHeight = Math.Clamp(root.Size.Height - 220, 220, 610), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        ContentDialog dialog = AnalysisUi.Dialog(root, Title, "Generar pista", scroll);
        dialog.SecondaryButtonText = "Escuchar";
        dialog.DefaultButton = ContentDialogButton.None;
        var cast = new DubbingCast();
        DubbingSource source = DubbingSource.Capture(project, sequence, tracks[track.SelectedIndex]);
        VoiceCatalog catalog = known ?? VoiceCatalog.Empty;
        VoiceLanguage[] languages = [];
        VoiceInfo[] voices = [];
        DubbingWorkspace? workspace = null;
        DubbingReview? review = null;
        bool busy = false, updating = false, closed = false;
        using var player = new VoicePreviewPlayer();
        using var work = new DialogWork();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(work.Token, scope?.Token ?? CancellationToken.None);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) => { if (!player.IsPlaying) Stop(); };

        DubbingCue Current() => source.Cues[phrase.SelectedIndex];

        VoiceSettings Settings() => defaults with
        {
            Language = languages[language.SelectedIndex].Id, Voice = voices[mainVoice.SelectedIndex].Id, Speed = speed.Value,
        };

        void Stop()
        {
            timer.Stop();
            player.Stop();
            dialog.SecondaryButtonText = "Escuchar";
        }

        void Refresh()
        {
            bool ready = !busy && language.SelectedIndex >= 0 && mainVoice.SelectedIndex >= 0 && phrase.SelectedIndex >= 0;
            track.IsEnabled = language.IsEnabled = mainVoice.IsEnabled = phrase.IsEnabled = ready;
            speed.IsEnabled = fit.IsEnabled = speakerVoice.IsEnabled = lineVoice.IsEnabled = script.IsEnabled = ready;
            destination.IsEnabled = !busy;
            destination.Visibility = review is null ? Visibility.Visible : Visibility.Collapsed;
            next.IsEnabled = accept.IsEnabled = !busy;
            bool over = review is { Overruns: > 0 };
            accept.Visibility = next.Visibility = over ? Visibility.Visible : Visibility.Collapsed;
            dialog.PrimaryButtonText = review is null ? "Generar pista" : "Insertar doblaje";
            dialog.IsPrimaryButtonEnabled = ready && !string.IsNullOrWhiteSpace(script.Text) && (!over || accept.IsChecked == true);
            dialog.IsSecondaryButtonEnabled = ready && !string.IsNullOrWhiteSpace(script.Text);
            if (!ready) return;

            DubbingCue cue = Current();
            summary.Text = source.Cues.Count == 1 ? "1 frase" : $"{source.Cues.Count} frases";
            if (source.Skipped > 0)
                summary.Text += source.Skipped == 1 ? " · 1 omitida por estar vacía o desactivada"
                    : $" · {source.Skipped} omitidas por estar vacías o desactivadas";
            detail.Text = $"Tiempo disponible · {AnalysisUi.Sec(cue.Duration.ToSeconds())}";
            if (review is { } checkedAudio)
            {
                DubbedLine line = checkedAudio.Lines[phrase.SelectedIndex];
                summary.Text += checkedAudio.Adjusted == 1 ? " · 1 ajustada" : $" · {checkedAudio.Adjusted} ajustadas";
                summary.Text += $" · {checkedAudio.Overruns} con exceso";
                detail.Text += $" · Voz {AnalysisUi.Sec(line.Audio.Duration.ToSeconds())}";
                if (line.Adjusted) detail.Text += string.Create(SpanishNumbers.Format, $" a {line.Audio.Settings.Speed:0.00}×");
                if (line.Overrun > Time.Zero) detail.Text += $" · Exceso +{AnalysisUi.Sec(line.Overrun.ToSeconds())}";
            }
        }

        void SelectPhrase()
        {
            if (phrase.SelectedIndex < 0) return;
            Stop();
            updating = true;
            DubbingCue cue = Current();
            speakerVoice.Visibility = cue.Speaker is null ? Visibility.Collapsed : Visibility.Visible;
            lineVoice.Width = cue.Speaker is null ? Width : 214;
            speakerVoice.Header = $"Voz de {cue.Speaker}";
            speakerVoice.SelectedIndex = Override(cue.Speaker is null ? null : cast.Speakers.GetValueOrDefault(cue.Speaker));
            lineVoice.SelectedIndex = Override(cast.Voices.GetValueOrDefault(cue.ClipId));
            script.Text = cast.Texts.GetValueOrDefault(cue.ClipId, cue.Text);
            updating = false;
            Refresh();

            int Override(string? id) => Array.FindIndex(voices, v => v.Id == id) + 1;
        }

        void ListPhrases(int selected)
        {
            updating = true;
            phrase.ItemsSource = source.Cues.Select((cue, i) =>
            {
                string who = cue.Speaker is null ? "" : $"{cue.Speaker} · ";
                string excess = review is { } r && r.Lines[i].Overrun > Time.Zero ? "+" + AnalysisUi.Sec(r.Lines[i].Overrun.ToSeconds()) + " · " : "";
                return $"{i + 1} · {Timecode.Format(cue.Start)} · {excess}{who}{cue.Text}";
            }).ToArray();
            phrase.SelectedIndex = selected;
            updating = false;
            SelectPhrase();
        }

        void Changed()
        {
            if (updating) return;
            Stop();
            status.Text = "Los cambios de texto y voz solo afectan al doblaje.";
            if (review is not null)
            {
                review = null;
                accept.IsChecked = false;
                ListPhrases(phrase.SelectedIndex);
            }

            Refresh();
        }

        void FillVoices()
        {
            updating = true;
            voices = [.. catalog.VoicesFor(languages[language.SelectedIndex].Id)];
            string[] labels = voices.Select(v => v.Name + (v.Gender switch { "f" => " (mujer)", "m" => " (hombre)", _ => "" })).ToArray();
            mainVoice.ItemsSource = labels;
            mainVoice.SelectedIndex = Math.Max(0, Array.FindIndex(voices, v => v.Id == defaults.Voice));
            speakerVoice.ItemsSource = labels.Prepend("Usar voz general").ToArray();
            lineVoice.ItemsSource = labels.Prepend("Usar voz asignada").ToArray();
            cast.Speakers.Clear();
            cast.Voices.Clear();
            updating = false;
            SelectPhrase();
        }

        void Assign(ComboBox box, Dictionary<string, string> assignments, string? key)
        {
            if (updating || key is null || box.SelectedIndex < 0) return;
            if (box.SelectedIndex == 0) assignments.Remove(key);
            else assignments[key] = voices[box.SelectedIndex - 1].Id;
            Changed();
        }

        track.SelectionChanged += (_, _) =>
        {
            if (updating || track.SelectedIndex < 0) return;
            source = DubbingSource.Capture(project, sequence, tracks[track.SelectedIndex]);
            review = null;
            accept.IsChecked = false;
            ListPhrases(0);
            Changed();
        };
        language.SelectionChanged += (_, _) => { if (!updating && language.SelectedIndex >= 0) { FillVoices(); Changed(); } };
        mainVoice.SelectionChanged += (_, _) => Changed();
        speed.ValueChanged += (_, _) => Changed();
        fit.Click += (_, _) => Changed();
        phrase.SelectionChanged += (_, _) => { if (!updating) SelectPhrase(); };
        speakerVoice.SelectionChanged += (_, _) => { if (!updating) Assign(speakerVoice, cast.Speakers, Current().Speaker); };
        lineVoice.SelectionChanged += (_, _) => { if (!updating) Assign(lineVoice, cast.Voices, Current().ClipId); };
        script.TextChanged += (_, _) =>
        {
            if (updating || phrase.SelectedIndex < 0) return;
            DubbingCue cue = Current();
            if (script.Text == cast.Texts.GetValueOrDefault(cue.ClipId, cue.Text)) return;
            cast.Texts[cue.ClipId] = script.Text;
            Changed();
        };
        accept.Checked += (_, _) => Refresh();
        accept.Unchecked += (_, _) => Refresh();
        next.Click += (_, _) =>
        {
            if (review is null) return;
            phrase.SelectedIndex = NextOverrun(review, phrase.SelectedIndex);
        };

        void Adopt(ModuleJob job)
        {
            progress.Operation = job.Operation;
            progress.OnCancel = job.Cancel;
            scope?.Follow(job.Operation);
        }

        async Task RunAsync(Func<Task> action)
        {
            if (busy || closed) return;
            busy = true;
            Refresh();
            try
            {
                Task operation;
                using (ModuleJobList.CaptureNext(Adopt)) operation = action();
                await operation;
            }
            catch (OperationCanceledException)
            {
                status.Text = "Cancelado. El proyecto sigue igual.";
            }
#pragma warning disable CA1031 // Una avería del módulo o del disco no debe cerrar el editor.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                status.Text = ex is VoiceException or IOException or UnauthorizedAccessException
                    ? ex.Message : "No se pudo generar el audio. Comprueba el módulo de voz y sus modelos.";
                if (ex is not VoiceException) UiTask.Report(ex, notify: false);
            }
            finally
            {
                busy = false;
                progress.Operation = null;
                progress.OnCancel = null;
                if (!closed) Refresh();
            }
        }

        async Task LoadAsync()
        {
            status.Text = "Cargando las voces…";
            catalog = known ?? await synth.GetVoicesAsync(cancel.Token);
            if (closed) return;
            languages = [.. catalog.Languages.Where(l => catalog.VoicesFor(l.Id).Count > 0)];
            if (languages.Length == 0) throw new VoiceException("El módulo no tiene voces instaladas.");
            updating = true;
            language.ItemsSource = languages.Select(l => l.Name).ToArray();
            language.SelectedIndex = Math.Max(0, Array.FindIndex(languages, l => l.Id == defaults.Language));
            updating = false;
            FillVoices();
            ListPhrases(0);
            status.Text = "Cada frase empezará con su subtítulo. El audio original se conserva.";
        }

        async Task GenerateAsync()
        {
            Stop();
            DubbingRequest request = cast.Prepare(source, Settings(), fit.IsChecked == true);
            string folder = save.Folder;
            if (workspace is null || !StringComparer.OrdinalIgnoreCase.Equals(workspace.Root, folder))
            {
                workspace?.Dispose();
                workspace = new DubbingWorkspace(folder);
            }

            status.Text = "Preparando la pista de doblaje…";
            review = await synth.DubAsync(workspace, request, cancel.Token);
            if (closed) return;
            ListPhrases(review.Overruns == 0 ? phrase.SelectedIndex : NextOverrun(review, -1));
            status.Text = review.Tracks > 1
                ? $"Las voces se solapan. Se usarán {review.Tracks} pistas para conservarlas completas."
                : "Se añadirá una pista nueva. El audio original seguirá sonando hasta que lo silencies.";
        }

        async Task ListenAsync()
        {
            services.Player.Pause();
            SynthesizedVoice sample = review is { } ready
                ? await Task.Run(ready.Lines[phrase.SelectedIndex].Audio.Load, cancel.Token)
                : await synth.SynthesizeAsync(cast.Resolve(Current(), Settings()), "Escuchar frase", cancel.Token);
            if (closed || cancel.IsCancellationRequested) return;
            player.Play(sample);
            if (player.Problem is { } problem) status.Text = problem;
            dialog.SecondaryButtonText = "Detener";
            timer.Start();
        }

        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (review is not null) return;
            args.Cancel = true;
            UiTask.Run(work.Track(RunAsync(GenerateAsync)));
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (player.IsPlaying) Stop();
            else UiTask.Run(work.Track(RunAsync(ListenAsync)));
        };

        try
        {
            UiTask.Run(work.Track(RunAsync(LoadAsync)));
            ContentDialogResult? answer;
            try
            {
                answer = await DialogGate.ShowAsync(dialog);
            }
            finally
            {
                closed = true;
                Stop();
                await work.CloseAsync(services.LongActions, Title, scope);
            }

            if (answer == ContentDialogResult.Primary && review is not null && workspace is not null)
            {
                if (!ReferenceEquals(project, session.Project) || !ReferenceEquals(sequence, session.Sequence))
                {
                    session.Notify(NotificationSeverity.Warning, Title, "Cambió la secuencia. Vuelve a abrir el doblaje.");
                }
                else if (session.InsertDubbing(workspace, review))
                {
                    services.Settings.Current.Voice.CopyFrom(Settings());
                    services.Settings.SaveIfChanged();
                }
            }
        }
        finally
        {
            workspace?.Dispose();
        }
    }

    private static int NextOverrun(DubbingReview review, int current)
    {
        for (int n = 1; n <= review.Lines.Count; n++)
        {
            int index = (current + n) % review.Lines.Count;
            if (review.Lines[index].Overrun > Time.Zero) return index;
        }

        return current;
    }

    private static StackPanel Row(UIElement left, UIElement right) =>
        new() { Orientation = Orientation.Horizontal, Spacing = 12, Children = { left, right } };
}
