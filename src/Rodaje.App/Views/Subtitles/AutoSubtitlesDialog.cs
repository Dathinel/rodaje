using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.Analysis;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Format;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Operations;
using Rodaje.App.Services.Titles;
using Rodaje.App.Services.Transcripts;
using Rodaje.App.Shell;
using Rodaje.App.Theme;
using Rodaje.App.Views.Analysis;
using Rodaje.App.Views.Transcript;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Subtitles;

/// <summary>
/// «Subtítulos automáticos» (menú del clip): transcribe la voz del clip con modulo-subtitulos, muestra los subtítulos como
/// quedarán (lista con tiempos y barra del clip; un clic lleva el cursor ahí) y, al aplicar, los pone en una pista de
/// subtítulos en un paso del historial, con sus palabras guardadas para editar por palabra. Cancelar o cerrar deja el
/// proyecto como estaba.
/// </summary>
internal static class AutoSubtitlesDialog
{
    public const string Label = "Subtítulos automáticos…";
    public const string Glyph = "";
    private const string Title = "Subtítulos automáticos";


    /// <summary>Lo que llama el menú, como acción larga: un fallo se avisa, no cierra la app.</summary>
    public static void Run(EditorServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        UiTask.Run(services.LongActions.RunAsync(SubtitleCommands.AutoSubtitles, Title, scope => ShowAsync(services, scope)));
    }

    public static async Task ShowAsync(EditorServices services, LongActionScope? scope = null)
    {
        EditorSession session = services.Session;
        IReadOnlyList<Clip> selected = AutoSubtitles.TargetClips(session.Sequence, session.SelectedClipIds, c => ClipAudioSource.HasAudio(session, c));
        if (selected.Count == 0 || services.Shell.XamlRoot is not { } root)
        {
            session.Notify(NotificationSeverity.Informational, Title, "Selecciona un clip con voz (un video con sonido o un clip de audio).");
            return;
        }

        if (services.Modules is not { } modules || modules.FindByFunction(AutoSubtitles.Function) is not { } module)
        {
            session.Notify(NotificationSeverity.Informational, Title, "Hace falta el módulo «Subtítulos automáticos». Instálalo desde Complementos › Módulos de IA.");
            return;
        }

        // Se transcribe el medio entero (D-061): la transcripción se guarda y sirve para todos sus clips, así que varios
        // clips del mismo medio son una sola pasada. Un medio de más de tres horas no cabe: se transcribe cada clip, sin guardarla.
        var works = new List<(Clip Clip, MediaRef Media, bool WholeMedia, (Time Start, Time End) Window)>();
        bool tooLong = false;
        foreach (Clip candidate in selected)
        {
            if (candidate.Speed is { Freeze: true } || session.Project.FindMedia(candidate.MediaId) is not { } found)
            {
                continue;
            }

            (Time Start, Time End) whole = MediaTranscriber.Window(found);
            bool all = whole.End > whole.Start && whole.End - whole.Start <= ModuleMedia.MaxAudioSpan;
            (Time Start, Time End) span = all ? whole : AutoSubtitles.Window(candidate);
            if (span.End <= span.Start || span.End - span.Start > ModuleMedia.MaxAudioSpan)
            {
                tooLong = true;
                continue;
            }

            works.Add((candidate, found, all, span));
        }

        if (works.Count == 0)
        {
            session.Notify(NotificationSeverity.Informational, Title, tooLong
                ? "El clip dura más de tres horas: córtalo y transcribe cada parte."
                : "Un fotograma congelado no tiene voz que transcribir.");
            return;
        }

        session.Pause();
        string sequenceId = session.SequenceId;
        ClipGenerator template = SubtitleStyles.NewSubtitle(session.Sequence);
        Rational frameRate = session.Sequence.FrameRate;
        Time firstStart = works.Min(w => w.Clip.Start);
        double clipSeconds = Math.Max(1e-6, (works.Max(w => w.Clip.End) - firstStart).ToSeconds());
        // Lo que de verdad pasa por el módulo: cada medio entero una vez, o el tramo de cada clip suelto.
        Time toTranscribe = works.Where(w => !w.WholeMedia).Aggregate(Time.Zero, (t, w) => t + (w.Window.End - w.Window.Start))
            + works.Where(w => w.WholeMedia).DistinctBy(w => w.Media.Id).Aggregate(Time.Zero, (t, w) => t + (w.Window.End - w.Window.Start));

        var panel = new StackPanel { Spacing = 4, Width = AnalysisUi.PreviewWidth };
        // Textos sueltos en las listas (como en los demás diálogos de análisis): sin enlaces a propiedades que AOT recorte.
        var language = new ComboBox
        {
            Header = "Idioma de la voz",
            Width = AnalysisUi.PreviewWidth,
            ItemsSource = AutoSubtitles.Languages.Select(l => l.Name).ToList(),
            SelectedIndex = Math.Max(0, AutoSubtitles.Languages.ToList().FindIndex(l => l.Id == services.Settings.Current.SubtitleLanguage)),
        };
        panel.Children.Add(language);
        var advice = new Views.Shared.AiAdvicePanel();
        advice.Show(AutoSubtitles.Estimate(modules, module, (Time.Zero, toTranscribe)));
        panel.Children.Add(advice.Panel);

        var again = new Button { Content = "Transcribir de nuevo", IsEnabled = false, Margin = new Thickness(0, 4, 0, 4) };
        panel.Children.Add(again);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var progress = new Views.Shared.OperationProgressView { Width = AnalysisUi.PreviewWidth, ShowMessage = false, ShowCancel = false };
        var activity = new ModuleDialogActivity();
        panel.Children.Add(status);
        panel.Children.Add(progress);

        Canvas bar = AnalysisUi.Preview();
        panel.Children.Add(bar);
        var list = new ListView { Height = 240, Width = AnalysisUi.PreviewWidth, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
        panel.Children.Add(list);
        panel.Children.Add(new TextBlock
        {
            Text = "Un clic en un subtítulo lleva el cursor ahí. Al aplicar van a una pista de subtítulos; un Ctrl+Z los quita todos.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
        });

        ContentDialog dialog = AnalysisUi.Dialog(root, Title, "Aplicar", panel, AnalysisApplyPhase.NeedsAnalysis);
        // La revisión y los nombres son por medio, aunque se hayan elegido varios recortes del mismo archivo.
        MediaRef? speakerMedia = works.All(w => w.WholeMedia && w.Media.Id == works[0].Media.Id) ? works[0].Media : null;
        string? speakerPath = speakerMedia?.Path;
        MediaTranscript? prior = speakerMedia is null ? null : session.Project.FindTranscript(speakerMedia.Id)?.Clone();
        MediaTranscript? reviewable = null;
        bool voicesEdited = false;
        if (speakerMedia is not null)
        {
            dialog.SecondaryButtonText = "Hablantes…";
            dialog.IsSecondaryButtonEnabled = false;
        }
        using var cancel = new CancellationTokenSource();
        ModuleJob? job = null;
        // La propuesta se descarta al empezar cada transcripción: si la nueva falla o se cancela, no queda la anterior.
        var draft = new TranscriptionDraft();
        // Las transcripciones nuevas de cada medio, si esta vez se pidieron al módulo: se guardan en el mismo paso que los subtítulos.
        var fresh = new Dictionary<string, MediaTranscript>();
        bool fromStored = false;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        int index = 0;
        void ShowActivity()
        {
            ModuleActivityView view = ModuleActivity.Describe(job, cancel.IsCancellationRequested, "Transcribiendo");
            // Avance de todos los clips, y la misma barra en el diálogo y en la de avisos.
            scope?.Report(view.IsIndeterminate ? null : OperationProgress.PhaseFraction(index + 1, works.Count, view.Progress),
                view.IsIndeterminate ? view.Text : "Transcribiendo la voz…");
            progress.Operation = scope?.Operation ?? activity.Current(job, cancel.IsCancellationRequested);
            status.Text = view.Text;
        }

        timer.Tick += (_, _) => ShowActivity();

        string Selected() => language.SelectedIndex >= 0 ? AutoSubtitles.Languages[language.SelectedIndex].Id : "auto";
        List<string> labels = [];

        void Show(IReadOnlyList<SubtitleCue> shown)
        {
            labels = [.. shown.Select(c => $"{AutoSubtitles.Range(c.Start, c.End)}   {c.Text.Replace('\n', ' ')}")];
            list.ItemsSource = labels;
            AnalysisUi.DrawRanges(bar, clipSeconds,
                shown.Select(c => new TimeRange((c.Start - firstStart).ToSeconds(), (c.End - firstStart).ToSeconds())),
                ThemeResources.Color("BeatMarkColor"));
        }

        async Task Transcribe(bool force = false)
        {
            dialog.IsSecondaryButtonEnabled = false;
            reviewable = null;
            voicesEdited = false;
            draft.Begin();
            Show(draft.Cues);
            again.IsEnabled = false;
            dialog.IsPrimaryButtonEnabled = true;
            progress.Visibility = Visibility.Visible;
            string wanted = Selected();
            job = null;
            activity.Restart();
            ShowActivity();
            timer.Start();
            try
            {
                fresh.Clear();
                fromStored = true;
                var segments = new List<SpeechSegment>();
                string? found = null;
                index = -1;
                foreach ((Clip clip, MediaRef media, bool wholeMedia, (Time Start, Time End) window) in works)
                {
                    // El trabajo del clip anterior ya terminó: su 100 % no cuenta para este.
                    index++;
                    job = null;
                    MediaTranscript? stored = !wholeMedia ? null
                        : fresh.GetValueOrDefault(media.Id) ?? (force ? null : MediaTranscriber.Reusable(session.Project, media.Id, wanted));
                    if (stored is not null)
                    {
                        segments.AddRange(AutoSubtitles.ToSequence(clip, stored));
                        found ??= stored.Language;
                        continue;
                    }

                    fromStored = false;
                    Transcript transcript = await AutoSubtitles.RunAsync(modules, module, media.Path, window, wanted,
                        $"Subtítulos de «{media.Name}»", cancel.Token, j => job = j);
                    found ??= transcript.Language;
                    if (wholeMedia)
                    {
                        string model = AutoSubtitles.Plan(modules, module) is { } plan ? Path.GetFileNameWithoutExtension(AiParameters.WhisperFile(plan.Subtitles.Model)) : "whisper";
                        fresh[media.Id] = MediaTranscriber.FromTranscript(transcript, media, "transcript-" + Guid.NewGuid().ToString("N"), wanted, model, DateTime.UtcNow);
                        segments.AddRange(AutoSubtitles.ToSequence(clip, fresh[media.Id]));
                    }
                    else
                    {
                        segments.AddRange(AutoSubtitles.ToSequence(clip, transcript));
                    }
                }

                segments.Sort((a, b) => a.Start.CompareTo(b.Start));
                IReadOnlyList<SubtitleCue> cues = AutoSubtitles.Cues(segments, frameRate);
                draft.Complete(wanted, segments, cues);
                if (speakerMedia is not null && draft.CanApply)
                {
                    reviewable = fresh.GetValueOrDefault(speakerMedia.Id) ?? MediaTranscriber.Reusable(session.Project, speakerMedia.Id, wanted)?.Clone();
                    dialog.IsSecondaryButtonEnabled = reviewable is { Words.Count: > 0 };
                }
                services.Settings.Current.SubtitleLanguage = wanted;
                services.Settings.SaveIfChanged();
                Show(cues);
                string origin = fromStored ? " de la transcripción guardada" : "";
                status.Text = cues.Count == 0
                    ? (works.Count > 1 ? "No se oyó voz en los clips." : "No se oyó voz en el clip.")
                    : string.Create(SpanishNumbers.Format, $"{cues.Count} subtítulos{origin}{(found is { Length: > 0 } && wanted == "auto" ? $" (idioma: {found})" : "")}. Revísalos y aplica.");
            }
            catch (OperationCanceledException)
            {
                draft.Fail();
                status.Text = "Cancelado. El proyecto no cambió.";
            }
            // «Transcribir de nuevo» la llama desde un manejador async void: ningún fallo puede escapar y cerrar la app.
#pragma warning disable CA1031 // Se muestra en el diálogo.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                draft.Fail();
                status.Text = ex is ModuleException error ? ModuleManager.Friendly(module, error) : "No se pudo transcribir: " + ex.Message + " El proyecto no cambió.";
                if (ex is not ModuleException)
                {
                    UiTask.Report(ex, notify: false);
                }

            }
            finally
            {
                timer.Stop();
                progress.Visibility = Visibility.Collapsed;
                // Lo que queda es revisar y aplicar: la barra de avisos no se queda en «Transcribiendo la voz… 32 %».
                scope?.Report(null, "");
                if (draft.Running)
                {
                    draft.Fail();
                }

                // Con la transcripción guardada siempre se puede pedir otra pasada de Whisper.
                again.IsEnabled = draft.CanTranscribe(Selected()) || (fromStored && draft.CanApply);
                // Activo mientras transcribe (aplica al terminar); después, solo si hay algo que aplicar.
                dialog.IsPrimaryButtonEnabled = draft.CanApply;
            }
        }

        language.SelectionChanged += (_, _) => again.IsEnabled = draft.CanTranscribe(Selected());
        Task current = Task.CompletedTask;
        again.Click += (_, _) => UiTask.Run(current = Transcribe(force: true));
        list.ItemClick += (_, e) =>
        {
            int index = e.ClickedItem is string label ? labels.IndexOf(label) : -1;
            if (index >= 0 && index < draft.Cues.Count)
            {
                session.Seek(draft.Cues[index].Start);
            }
        };

        current = Transcribe();
        dialog.PrimaryButtonClick += (_, args) => Rodaje.App.Services.Crashes.UiTask.Run(WaitForTranscription(args));
        async Task WaitForTranscription(ContentDialogButtonClickEventArgs args)
        {
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            try { await current; args.Cancel = !draft.CanApply; }
            finally { deferral.Complete(); }
        }
        ContentDialogResult? answer = await DialogGate.ShowAsync(dialog);
        while (answer == ContentDialogResult.Secondary && speakerMedia is not null && reviewable is not null)
        {
            SpeakerDraft? review = await SpeakerDialog.ShowAsync(root, speakerMedia, reviewable, "Usar en subtítulos");
            if (review?.Edited() is { } edited)
            {
                voicesEdited = true;
                reviewable = fresh[speakerMedia.Id] = edited;
                var split = works.SelectMany(w => AutoSubtitles.ToSequence(w.Clip, edited)).OrderBy(s => s.Start).ToList();
                draft.Complete(draft.Language, split, AutoSubtitles.Cues(split, frameRate));
                Show(draft.Cues);
                status.Text = $"{draft.Cues.Count} subtítulos con cortes por hablante. Al aplicar se guardan también las voces.";
                dialog.IsPrimaryButtonEnabled = draft.CanApply;
            }

            answer = await DialogGate.ShowAsync(dialog);
        }
        timer.Stop();
        if (answer != ContentDialogResult.Primary || draft.Running)
        {
            await cancel.CancelAsync();
            await services.LongActions.ShowCancellingAsync(Title, current, scope);
        }

        await current;

        if (answer != ContentDialogResult.Primary || !draft.CanApply || draft.Segments is not { } chosen)
        {
            return;
        }

        if (voicesEdited && speakerMedia is not null)
        {
            MediaTranscript? now = session.Project.FindTranscript(speakerMedia.Id);
            if (session.Project.FindMedia(speakerMedia.Id)?.Path != speakerPath
                || (prior is null ? now is not null : now is null || !prior.ContentEquals(now)))
            {
                session.Notify(NotificationSeverity.Informational, Title, "Cambió el medio o la transcripción. Vuelve a revisar los hablantes.");
                return;
            }
        }

        IReadOnlyList<SubtitleCue> applied = draft.Cues;
        var proposal = new ModuleProposal(AutoSubtitles.Description, sequenceId,
            [.. applied.Select(c => new PreviewMark(PreviewMarkKind.Clip, c.Start, c.End, c.Text))],
            _ => [.. fresh.Select(f => (ICommand)new SetTranscriptCommand(f.Key, f.Value)), AutoSubtitles.Command(sequenceId, chosen, template)]);
        if (services.Proposals is { } proposals)
        {
            proposals.Show(proposal);
            if (proposals.Apply())
            {
                session.Notify(NotificationSeverity.Success, Title, string.Create(SpanishNumbers.Format, $"Se pusieron {applied.Count} subtítulos."));
            }
        }
        else if (session.SequenceId == sequenceId)
        {
            session.Execute(proposal.CreateCommand(session.Project));
        }
    }
}
