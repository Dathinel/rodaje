using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Translate;
using Rodaje.App.Shell;
using Rodaje.App.Views.Analysis;
using Rodaje.Core.Model;
using Rodaje.Engine.Presentation;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Translate;

/// <summary>
/// «Traducir pista»: elige la pista de subtítulos (la del clip seleccionado por defecto), el idioma de origen (o
/// detectarlo) y el de destino; traduce con <c>modulo-traducir</c> como un trabajo cancelable y crea una pista nueva
/// encima con los mismos tiempos y estilo, en un paso del historial. Si algo falla, el proyecto no cambia. Al cerrarlo con
/// la traducción en marcha, la barra de avisos dice «Cancelando…» hasta que el módulo lo confirma (<see cref="DialogWork"/>).
/// </summary>
internal static class TranslateDialog
{
    public const string ActionId = "tools.translateTrack";


    public static async Task ShowAsync(EditorServices services, LongActionScope? scope = null)
    {
        EditorSession session = services.Session;
        if (services.Shell.XamlRoot is not { } root)
        {
            return;
        }

        if (services.Modules is not { } modules || !new ModuleSubtitleTranslator(modules).IsInstalled)
        {
            session.Notify(NotificationSeverity.Informational, "Traducir pista", ModuleSubtitleTranslator.NotInstalled);
            return;
        }

        IReadOnlyList<Track> tracks = SubtitleTrackTranslation.TranslatableTracks(session.Sequence);
        if (tracks.Count == 0)
        {
            session.Notify(NotificationSeverity.Informational, "Traducir pista", "No hay subtítulos ni textos que traducir: crea antes los subtítulos.");
            return;
        }

        var translator = new ModuleSubtitleTranslator(modules);
        var panel = new StackPanel { Spacing = 8, Width = AnalysisUi.PreviewWidth };
        // Los desplegables llevan textos y se elige por posición: mostrar una propiedad del elemento enlaza por reflexión, que con Native AOT
        // no encuentra la propiedad de un record de C# y deja los elementos en blanco.
        var track = new ComboBox { Header = "Pista", Width = AnalysisUi.PreviewWidth };
        TrackChoice[] trackChoices = [.. tracks.Select(t => new TrackChoice(t.Id, Fmt($"{(t.Name.Length > 0 ? t.Name : "Pista")} ({SubtitleTrackTranslation.Collect(t).Count} textos)")))];
        track.ItemsSource = trackChoices.Select(c => c.Label).ToArray();
        string? preferred = session.TranslatableTrack()?.Id;
        track.SelectedIndex = Math.Max(0, Array.FindIndex(trackChoices, c => c.TrackId == preferred));

        TranslationLanguage detect = new("auto", "Detectar");
        TranslationLanguage[] sources = [detect, .. SubtitleTrackTranslation.Languages];
        IReadOnlyList<TranslationLanguage> targets = SubtitleTrackTranslation.Languages;
        var source = new ComboBox { Header = "Idioma del original", Width = AnalysisUi.PreviewWidth };
        source.ItemsSource = sources.Select(l => l.Name).ToArray();
        source.SelectedIndex = 0;
        var target = new ComboBox { Header = "Traducir a", Width = AnalysisUi.PreviewWidth };
        target.ItemsSource = targets.Select(l => l.Name).ToArray();
        int last = targets.ToList().FindIndex(l => l.Code == services.Settings.Current.TranslationTarget);
        target.SelectedIndex = last >= 0 ? last : 1;

        Project project = session.Project;
        string sequenceId = session.SequenceId;
        var names = new TextBox
        {
            Header = "Un término por línea, con las mismas mayúsculas",
            PlaceholderText = "Por ejemplo, Rodaje",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = ProtectedTerms.Recall(project),
            MinHeight = 72, MaxHeight = 122, Width = AnalysisUi.PreviewWidth, IsSpellCheckEnabled = false,
        };
        var protect = new CheckBox { Content = "Proteger términos en este proyecto", IsChecked = names.Text.Length > 0 };
        var useGlossary = new CheckBox();
        var store = new TranslationGlossaryStore(AppDataPaths.Root);
        TranslationGlossary? glossary = null;
        var glossaryError = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(glossaryError, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        names.Visibility = protect.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        protect.Checked += (_, _) => names.Visibility = Visibility.Visible;
        protect.Unchecked += (_, _) => names.Visibility = Visibility.Collapsed;
        const string Intro = "Se crea una pista nueva encima con los mismos tiempos. La original no cambia.";
        const string SameLanguage = "Elige un idioma distinto del original.";
        var busy = new Views.Shared.OperationProgressView { Width = AnalysisUi.PreviewWidth, ShowMessage = false, ShowCancel = false };
        var status = new TextBlock
        {
            Text = Intro,
            TextWrapping = TextWrapping.Wrap,
            Width = AnalysisUi.PreviewWidth,
        };
        var row = new StackPanel { Spacing = 4, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(status);
        row.Children.Add(busy);
        panel.Children.Add(track);
        panel.Children.Add(source);
        panel.Children.Add(target);
        panel.Children.Add(useGlossary);
        panel.Children.Add(glossaryError);
        panel.Children.Add(protect);
        panel.Children.Add(names);
        var advice = new Shared.AiAdvicePanel();
        panel.Children.Add(advice.Panel);
        panel.Children.Add(row);

        ContentDialog dialog = AnalysisUi.Dialog(root, "Traducir pista", "Traducir", panel);
        using var work = new DialogWork();
        bool running = false;
        bool loading = false;
        int request = 0;

        void Refresh()
        {
            track.IsEnabled = source.IsEnabled = target.IsEnabled = protect.IsEnabled = names.IsEnabled = !running;
            bool same = Chosen(target, targets) is { } to && Chosen(source, sources)?.Code == to.Code;
            useGlossary.IsEnabled = !running && glossary?.Entries.Count > 0;
            dialog.IsSecondaryButtonEnabled = !running && !loading && Chosen(target, targets) is not null;
            dialog.IsPrimaryButtonEnabled = !running && !loading && Chosen(track, trackChoices) is not null && Chosen(target, targets) is not null && !same;
            if (same || status.Text == SameLanguage)
            {
                status.Text = same ? SameLanguage : Intro;
            }
        }

        async Task LoadGlossaryAsync()
        {
            int version = ++request;
            glossary = null;
            useGlossary.Content = "Cargando glosario…";
            useGlossary.IsChecked = false;
            glossaryError.Visibility = Visibility.Collapsed;
            dialog.SecondaryButtonText = "Glosario…";
            loading = true;
            Refresh();
            try
            {
                if (Chosen(target, targets) is not { } language) return;
                TranslationGlossary loaded = await Task.Run(() => store.Load(language.Code));
                if (request != version) return;
                glossary = loaded;
                useGlossary.IsChecked = loaded.Entries.Count > 0;
                useGlossary.Content = loaded.Entries.Count == 0
                    ? $"Sin glosario para {language.Name}"
                    : $"Usar glosario · {language.Name} ({loaded.Entries.Count})";
            }
            catch (Exception ex) when (ex is TranslationException or IOException or UnauthorizedAccessException)
            {
                if (request != version) return;
                useGlossary.Content = "Se traducirá sin glosario";
                dialog.SecondaryButtonText = "Reintentar";
                glossaryError.Text = $"No se pudo abrir el glosario. {ex.Message}";
                glossaryError.Visibility = Visibility.Visible;
            }
            finally
            {
                if (version == request)
                {
                    loading = false;
                    Refresh();
                }
            }
        }

        void Estimate() => advice.Show(Chosen(track, trackChoices) is { } c && session.Sequence.FindTrack(c.TrackId) is { } chosen
            ? translator.Estimate(SubtitleTrackTranslation.Collect(chosen))
            : null);
        Estimate();
        track.SelectionChanged += (_, _) =>
        {
            Refresh();
            Estimate();
        };
        source.SelectionChanged += (_, _) => Refresh();
        target.SelectionChanged += (_, _) => UiTask.Run(LoadGlossaryAsync);

        (string TrackId, TranslationLanguage Target, TrackTranslation Result)? done = null;
        ProtectedTerms? terms = null;
        TranslationSource? original = null;
        // La espera (GetDeferral) se pide dentro del evento, antes del primer await.
        dialog.PrimaryButtonClick += (_, args) => UiTask.Run(work.Track(TranslateAsync(args)));
        async Task TranslateAsync(ContentDialogButtonClickEventArgs args)
        {
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            running = true;
            Refresh();
            try
            {
                TrackChoice chosenTrack = Chosen(track, trackChoices)!;
                TranslationLanguage to = Chosen(target, targets)!;
                string? from = Chosen(source, sources) is { Code: not "auto" } s ? s.Code : null;
                if (!ReferenceEquals(project, session.Project) || sequenceId != session.SequenceId ||
                    session.Sequence.FindTrack(chosenTrack.TrackId) is not { } current)
                {
                    throw new TranslationException("La pista cambió. Cierra y vuelve a abrir Traducir pista.");
                }

                terms = ProtectedTerms.Prepare(project, current, protect.IsChecked == true ? names.Text : "",
                    useGlossary.IsChecked == true ? glossary : null);
                original = new TranslationSource(current);
                IReadOnlyList<SubtitleText> texts = SubtitleTrackTranslation.Collect(current);
                status.Text = Fmt($"Traduciendo {texts.Count} textos al {to.Name.ToLower(CultureInfo.CurrentCulture)}… (sigue en Trabajos si cierras)");
                Task<TrackTranslation> call;
                // El avance del trabajo de módulo (etapa, porcentaje, tiempo restante) va al diálogo y a la barra de avisos.
                using (ModuleJobList.CaptureNext(j =>
                {
                    busy.Operation = j.Operation;
                    scope?.Follow(j.Operation);
                }))
                {
                    call = translator.TranslateAsync(texts, from, to.Code, "Traducir subtítulos", work.Token);
                }

                TrackTranslation result = await call;
                done = (chosenTrack.TrackId, to, result);
            }
            catch (OperationCanceledException)
            {
                status.Text = "Cancelado.";
                args.Cancel = true;
            }
#pragma warning disable CA1031 // Un fallo del módulo se explica en el diálogo; el proyecto no cambia.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                status.Text = ex switch
                {
                    ModuleException error when modules.Find(SubtitleTrackTranslation.ModuleId) is { } module => ModuleManager.Friendly(module, error),
                    TranslationException or ModuleException => ex.Message,
                    _ => "No se pudo traducir. El proyecto no cambió.",
                };
                if (ex is not (TranslationException or ModuleException))
                {
                    UiTask.Report(ex, notify: false);
                }

                args.Cancel = true;
            }
            finally
            {
                running = false;
                busy.Operation = null;
                Refresh();
                deferral.Complete();
            }
        }

        ContentDialogResult? answer;
        do
        {
            UiTask.Run(LoadGlossaryAsync);
            answer = await DialogGate.ShowAsync(dialog);
            request++;
            if (answer == ContentDialogResult.Secondary && glossary is not null && Chosen(target, targets) is { } language)
            {
                await TranslationGlossaryEditor.ShowAsync(root, services, language, store, glossary);
            }
        }
        while (answer == ContentDialogResult.Secondary);
        await work.CloseAsync(services.LongActions, "Traducir pista", scope);
        if (answer != ContentDialogResult.Primary || done is not { } d)
        {
            return;
        }

        TrackTranslation translation = d.Result;
        if (terms is not null)
        {
            terms.Review(translation);
            if (!await ConfirmTermsAsync(root, terms, translation.Untranslated.Count))
            {
                return;
            }

            translation = terms.Apply();
        }

        if (!ReferenceEquals(project, session.Project) || sequenceId != session.SequenceId ||
            session.Sequence.FindTrack(d.TrackId) is not { } translatedTrack || original?.Matches(translatedTrack) != true)
        {
            session.Notify(NotificationSeverity.Warning, "Traducir pista", "El original cambió durante la traducción. Vuelve a traducir la pista.");
            return;
        }

        services.Settings.Current.TranslationTarget = d.Target.Code;
        services.Settings.SaveIfChanged();
        if (session.AddTranslatedTrack(d.TrackId, translation.Texts, d.Target) && translation.Untranslated.Count > 0)
        {
            session.Notify(NotificationSeverity.Warning, "Traducir pista",
                Fmt($"El modelo no tradujo {translation.Untranslated.Count} textos. Revisa la pista nueva por si quedan originales."));
        }
    }

    private static async Task<bool> ConfirmTermsAsync(XamlRoot root, ProtectedTerms terms, int untranslated)
    {
        var panel = new StackPanel { Spacing = 8, Width = AnalysisUi.PreviewWidth };
        ContentDialog dialog = AnalysisUi.Dialog(root, "Verificar términos", "Crear pista", panel);
        dialog.DefaultButton = ContentDialogButton.None;
        IReadOnlyList<ProtectedTerms.Correction> edits = terms.Corrections;
        string summary = edits.Count == 0
            ? Fmt($"Todos los términos coinciden. Textos verificados · {terms.ProtectedCount}.")
            : Fmt($"Revisa {edits.Count} de {terms.ProtectedCount} textos con términos. Comprueba las propuestas antes de crear la pista.");
        if (untranslated > 0)
        {
            summary += Fmt($" Textos sin traducir en la pista completa · {untranslated}.");
        }

        panel.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap });
        if (edits.Count == 0)
        {
            dialog.IsPrimaryButtonEnabled = true;
            return await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary;
        }

        var back = new Button { Content = "Anterior" };
        var next = new Button { Content = "Siguiente" };
        var position = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(back);
        row.Children.Add(position);
        row.Children.Add(next);
        var original = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 96 };
        var rules = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var model = new TextBox { Header = "Traducción del modelo", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 88 };
        var translated = new TextBox
        {
            Header = "Corrige la traducción", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 78, MaxHeight = 148,
            IsSpellCheckEnabled = false,
        };
        var check = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(check, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        panel.Children.Add(row);
        panel.Children.Add(original);
        panel.Children.Add(rules);
        panel.Children.Add(model);
        panel.Children.Add(translated);
        panel.Children.Add(check);
        var pending = new HashSet<int>(Enumerable.Range(0, edits.Count));
        int index = 0;

        void Validate()
        {
            ProtectedTerms.Correction edit = edits[index];
            edit.Text = translated.Text.ReplaceLineEndings("\n");
            string? problem = edit.Source.Problem(edit.Text);
            if (problem is null)
            {
                pending.Remove(index);
            }
            else
            {
                pending.Add(index);
            }

            check.Text = problem ?? (pending.Count == 0 ? "Todos los términos coinciden." : Fmt($"Correcto. Textos pendientes · {pending.Count}."));
            dialog.IsPrimaryButtonEnabled = pending.Count == 0;
        }

        void Show(int at)
        {
            index = at;
            ProtectedTerms.Correction edit = edits[index];
            original.Header = $"Original · {Timecode.Format(edit.Source.Start)}";
            original.Text = edit.Source.Text;
            rules.Text = string.Join(" · ", edit.Source.Matches.Where(m => m.Source is not null).Select(m => $"{m.Source} → {m.Term}"));
            rules.Visibility = rules.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            model.Text = edit.ModelText;
            bool proposed = edit.Text != edit.ModelText;
            model.Visibility = proposed ? Visibility.Visible : Visibility.Collapsed;
            translated.Header = proposed ? "Revisa la propuesta" : "Corrige la traducción";
            translated.Text = edit.Text;
            position.Text = Fmt($"{index + 1} de {edits.Count}");
            back.IsEnabled = index > 0;
            next.IsEnabled = index + 1 < edits.Count;
            Validate();
        }

        translated.TextChanged += (_, _) => Validate();
        back.Click += (_, _) => Show(index - 1);
        next.Click += (_, _) => Show(index + 1);
        Show(0);
        return await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    private static string Fmt(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    private sealed record TrackChoice(string TrackId, string Label);

    /// <summary>El elemento elegido en un desplegable de textos hecho con <paramref name="items"/>, o null si no hay.</summary>
    private static T? Chosen<T>(ComboBox box, IReadOnlyList<T> items)
        where T : class =>
        box.SelectedIndex >= 0 && box.SelectedIndex < items.Count ? items[box.SelectedIndex] : null;
}
