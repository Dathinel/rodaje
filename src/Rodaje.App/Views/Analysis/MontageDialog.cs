using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Modules;
using Rodaje.App.Shell;
using Rodaje.App.Views.Subtitles;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Analysis;

internal static class MontageDialog
{
    internal const string Title = "Montaje automático (beta)";
    private const double Width = 428;

    internal static async Task ShowAsync(EditorServices services, LongActionScope scope)
    {
        var session = services.Session;
        if (services.Shell.XamlRoot is not { } root) return;
        session.Pause();
        long version = session.EditVersion;
        string id = session.SequenceId;
        var snapshot = session.Project.Clone();
        Sequence original = snapshot.GetSequence(id);
        var library = MontageInputs.Library(snapshot);
        if (library.Count == 0)
        {
            session.Notify(NotificationSeverity.Informational, Title, "Importa material en la biblioteca. También puedes seleccionar tomas en la línea de tiempo.");
            return;
        }

        var selected = MontageInputs.Selected(snapshot, original, session.SelectedClipIds);
        bool canRank = services.Modules is { } modules && StoryRanker.Available(modules);
        bool canTranscribe = services.Modules?.FindByFunction(AutoSubtitles.Function) is not null || snapshot.Transcripts.Count != 0;
        bool silero = services.Modules?.FindByFunction(ModuleVoiceDetector.Function) is not null;
        var panel = new StackPanel { Spacing = 10, Width = Width };
        var config = new StackPanel { Spacing = 8 };
        panel.Children.Add(config);
        ComboBox Choice(string header, string automationId)
        {
            var combo = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch, Width = Width };
            AutomationProperties.SetAutomationId(combo, automationId);
            config.Children.Add(combo);
            return combo;
        }

        var style = Choice("Estilo", "MontageStyle");
        foreach (var item in MontagePreset.All) style.Items.Add(item.Label);
        var help = new TextBlock { TextWrapping = TextWrapping.Wrap };
        config.Children.Add(help);
        var sources = Choice("Material", "MontageMaterial");
        var support = Choice("Planos de apoyo", "MontageSupport");
        var length = Choice("Duración aproximada", "MontageLength");
        var pace = Choice("Ritmo", "MontagePace");
        pace.Items.Add("Pausado · deja más contexto");
        pace.Items.Add("Natural");
        pace.Items.Add("Ágil · cortes más cortos");
        pace.SelectedIndex = 1;
        var captions = new CheckBox { Content = "Crear subtítulos editables", IsEnabled = canTranscribe };
        bool vision = services.Modules?.FindByFunction(Vision.VisionTools.ReframeFunction) is not null;
        var framing = Choice("Encuadre vertical", "MontageFraming");
        framing.Items.Add("Rellenar con el centro de la imagen");
        framing.Items.Add("Encajar sin recortar");
        if (vision) framing.Items.Add("Seguir rostros con Visión · centro si no hay rostro");
        framing.SelectedIndex = vision ? 2 : 0;
        var languageModel = new CheckBox { Content = "Valorar las frases con Qwen local", IsChecked = canRank && canTranscribe };
        var review = new CheckBox { Content = "Revisar los cortes antes de crear la secuencia" };
        AutomationProperties.SetAutomationId(review, "MontageReview");
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
        var raise = new CheckBox { Content = "Subir subtítulos para dejar libres los rótulos inferiores", Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(raise, "MontageRaiseCaptions");
        captions.Checked += (_, _) => raise.Visibility = Visibility.Visible;
        captions.Unchecked += (_, _) => raise.Visibility = Visibility.Collapsed;
        var fill = new CheckBox { Content = "Rellenar el cuadro al mezclar formatos · recorte central", IsChecked = true };
        config.Children.Add(fill);
        config.Children.Add(captions);
        config.Children.Add(raise);
        config.Children.Add(languageModel);
        config.Children.Add(review);
        config.Children.Add(details);
        var progress = new ProgressBar { Visibility = Visibility.Collapsed, Maximum = 1 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Multiple, Visibility = Visibility.Collapsed,
            Height = 230, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(list, "Cortes que se conservarán");
        panel.Children.Add(progress);
        panel.Children.Add(status);
        panel.Children.Add(list);
        var scroll = new ScrollViewer { Content = panel, MaxHeight = Math.Max(180, root.Size.Height - 220) };
        var dialog = AnalysisUi.Dialog(root, Title, "Montar", scroll);
        dialog.DefaultButton = ContentDialogButton.None;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(scope.Token);
        List<MontageChoice> choices = [], broll = [];
        List<int> lengths = [];
        MontageOptions? options = null;
        MontagePlan? plan = null;
        Sequence? result = null;
        Task work = Task.CompletedTask;
        bool busy = false;
        MontagePreset Preset() => MontagePreset.All[Math.Max(0, style.SelectedIndex)];
        MontageChoice? Selected() => sources.SelectedIndex >= 0 && sources.SelectedIndex < choices.Count ? choices[sources.SelectedIndex] : null;

        void RefreshSupport()
        {
            broll.Clear();
            support.Items.Clear();
            bool voice = Preset().Style == MontageStyle.Narration;
            if (voice && Selected() is { } main)
            {
                bool OtherVideo(MontageSource s) => s.Media.HasVideo && s.Media.Id != main.Sources[0].Media.Id && s.Seconds >= 0.5;
                var chosen = selected.Where(OtherVideo).ToList();
                var all = library.Where(OtherVideo).ToList();
                if (chosen.Count > 0) broll.Add(new($"Selección · {chosen.Count} planos", chosen));
                if (all.Count > 1) broll.Add(new($"Biblioteca · {all.Count} videos y fotos", all));
                foreach (var shot in all) broll.Add(new(shot.Media.Name, [shot]));
                foreach (var item in broll) support.Items.Add(item.Label);
                if (broll.Count > 0) support.SelectedIndex = 0;
            }

            dialog.IsPrimaryButtonEnabled = Selected() is not null && (!voice || broll.Count > 0);
            status.Text = Selected() is null ? (voice ? "Importa una narración con sonido." : "Este estilo necesita video. Prueba otro estilo o importa una toma compatible.")
                : voice && broll.Count == 0 ? "Añade un video o una foto de apoyo a la biblioteca."
                : "Se creará una secuencia nueva a partir de los originales, sin copiar efectos. Podrás deshacerla con Ctrl+Z.";
        }

        bool? preferredCaptions = null;
        captions.Click += (_, _) => preferredCaptions = captions.IsChecked == true;
        int? preferredSeconds = null;
        bool adjustingLength = false;
        length.SelectionChanged += (_, _) =>
        {
            if (!adjustingLength && length.SelectedIndex >= 0) preferredSeconds = lengths[length.SelectedIndex];
        };

        void RefreshStyle()
        {
            var previous = Selected();
            var preset = Preset();
            help.Text = preset.Help;
            bool voice = preset.Style == MontageStyle.Narration;
            bool vertical = preset.Style == MontageStyle.Short;
            sources.Header = voice ? "Narración" : "Material";
            support.Visibility = voice ? Visibility.Visible : Visibility.Collapsed;
            length.Visibility = preset.TargetSeconds == 0 ? Visibility.Collapsed : Visibility.Visible;
            review.Visibility = voice ? Visibility.Collapsed : Visibility.Visible;
            framing.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
            fill.Visibility = voice || preset.Style == MontageStyle.Travel ? Visibility.Visible : Visibility.Collapsed;
            languageModel.Visibility = preset.Ranked && canRank && canTranscribe ? Visibility.Visible : Visibility.Collapsed;
            captions.IsChecked = canTranscribe && preset.Style != MontageStyle.Travel
                && (preferredCaptions ?? (vertical || preset.Style == MontageStyle.Comedy));
            captions.Visibility = preset.Style == MontageStyle.Travel ? Visibility.Collapsed : Visibility.Visible;
            lengths = [15, 30, 45, 60, 90, 120, 180];
            adjustingLength = true;
            length.Items.Clear();
            foreach (int seconds in lengths) length.Items.Add($"{seconds} s");
            length.SelectedIndex = Math.Max(0, lengths.IndexOf(preferredSeconds ?? preset.TargetSeconds));
            adjustingLength = false;
            details.Text = (silero ? "Voz con Silero." : "Voz por energía. Audio con IA activa Silero.")
                + (preset.Ranked && !canRank ? " Traducir 1.1 añade la selección por contenido con Qwen." : "")
                + (canTranscribe ? "" : " Instala Subtítulos automáticos para transcribir.")
                + (voice ? " Si faltan imágenes, se reutilizarán." : "");
            sources.Items.Clear();
            choices = MontageInputs.Choices(preset.Style, selected, library);
            foreach (var item in choices) sources.Items.Add(item.Label);
            if (choices.Count > 0)
            {
                int index = previous is null ? -1 : choices.FindIndex(choice => choice.Sources.SequenceEqual(previous.Sources));
                sources.SelectedIndex = Math.Max(0, index);
            }
            RefreshSupport();
        }

        style.SelectionChanged += (_, _) => RefreshStyle();
        sources.SelectionChanged += (_, _) => RefreshSupport();
        var first = selected.Count > 0 ? selected[0] : library[0];
        style.SelectedIndex = !first.Media.HasVideo && first.Media.HasAudio ? 1 : first.Media.IsStillImage ? 7 : first.Media.HasAudio ? 0 : 5;
        if (choices.Count == 0) RefreshStyle();

        void RefreshSelection()
        {
            if (plan is null || list.Visibility != Visibility.Visible || busy) return;
            double duration = list.SelectedRanges.Sum(range => plan.Cuts.Skip(range.FirstIndex).Take((int)range.Length).Sum(c => c.Length));
            status.Text = $"{list.SelectedItems.Count} de {plan.Cuts.Count} cortes · {AutoSubtitles.Clock(Time.FromSeconds(duration))}\n"
                + plan.Method + (plan.Warnings.Count == 0 ? "" : "\n" + string.Join(" ", plan.Warnings));
            dialog.IsPrimaryButtonEnabled = list.SelectedItems.Count > 0;
        }

        list.SelectionChanged += (_, _) => RefreshSelection();
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (busy || plan is null) return;
            plan = null;
            options = null;
            list.Visibility = Visibility.Collapsed;
            list.Items.Clear();
            dialog.SecondaryButtonText = "";
            dialog.PrimaryButtonText = "Montar";
            config.Visibility = Visibility.Visible;
            status.Text = "Cambia las opciones y pulsa Montar para volver a analizar el material.";
            progress.Value = 0;
            dialog.IsPrimaryButtonEnabled = true;
            scroll.ChangeView(null, 0, null, disableAnimation: true);
            style.Focus(FocusState.Programmatic);
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (!busy && dialog.IsPrimaryButtonEnabled) work = CreateAsync();
        };

        async Task CreateAsync()
        {
            if (Selected() is not { } main || busy) return;
            busy = true;
            list.IsEnabled = false;
            dialog.IsSecondaryButtonEnabled = false;
            dialog.IsPrimaryButtonEnabled = false;
            progress.Visibility = Visibility.Visible;
            var token = cancel.Token;
            try
            {
                if (plan is null)
                {
                    options = new MontageOptions(Preset(), lengths[Math.Max(0, length.SelectedIndex)],
                        pace.SelectedIndex switch { 0 => 0.75, 2 => 1.35, _ => 1 },
                        captions.IsChecked == true, Preset().Style == MontageStyle.Short ? framing.SelectedIndex != 1 : fill.IsChecked == true,
                        languageModel.IsChecked == true)
                    {
                        RaiseCaptions = raise.IsChecked == true,
                    };
                    var updates = new Progress<(double Fraction, string Message)>(p =>
                    {
                        if (!busy || token.IsCancellationRequested || plan is not null) return;
                        status.Text = p.Message;
                        progress.Value = p.Fraction;
                        scope.Report(p.Fraction, p.Message);
                    });
                    config.Visibility = Visibility.Collapsed;
                    status.Text = "Preparando el material…";
                    var manager = services.Modules;
                    plan = await Task.Run(() => MontageAnalysis.PlanAsync(snapshot, main.Sources, options, manager, updates, token), token);
                    token.ThrowIfCancellationRequested();
                    if (plan.Cuts.Count == 0) throw new EditException("No se encontraron cortes. Prueba otro estilo o elige más material.");
                    if (review.IsChecked == true && options.Preset.Style != MontageStyle.Narration)
                    {
                        list.Items.Clear();
                        var excerpts = new MontageBuilder.TranscriptWindows();
                        foreach (var cut in plan.Cuts)
                        {
                            var source = cut.Input.Source;
                            string range = AutoSubtitles.Range(source.In + Time.FromSeconds(cut.Start), source.In + Time.FromSeconds(cut.End));
                            string text = MontagePlanner.Excerpt(cut, excerpts).ReplaceLineEndings(" ");
                            if (text.Length > 46) text = text[..45] + "…";
                            string label = $"{range} · {cut.Reason}\n" + (text.Length == 0 ? source.Media.Name : text);
                            list.Items.Add(label);
                        }

                        list.Visibility = Visibility.Visible;
                        list.SelectAll();
                        scroll.ChangeView(null, 0, null, disableAnimation: true);
                        dialog.PrimaryButtonText = "Crear secuencia";
                        dialog.SecondaryButtonText = "Cambiar opciones";
                        scope.Report(null, "");
                        return;
                    }
                }

                var cuts = list.Visibility == Visibility.Visible
                    ? list.SelectedRanges.SelectMany(r => plan.Cuts.Skip(r.FirstIndex).Take((int)r.Length)).ToList() : plan.Cuts;
                var material = support.SelectedIndex >= 0 ? broll[support.SelectedIndex].Sources : [];
                status.Text = "Preparando la secuencia editable…";
                var draft = await Task.Run(() => MontageBuilder.Build(snapshot, original, options!, cuts, material, token), token);
                token.ThrowIfCancellationRequested();
                if (options!.Preset.Style == MontageStyle.Short && framing.SelectedIndex == 2 && services.Modules is { } visionModules)
                {
                    list.Visibility = Visibility.Collapsed;
                    progress.Value = 0;
                    var activity = new Progress<(double Fraction, string Message)>(p =>
                    {
                        if (token.IsCancellationRequested || !busy) return;
                        status.Text = p.Message;
                        progress.Value = p.Fraction;
                        scope.Report(p.Fraction, p.Message);
                    });
                    string warning = await Task.Run(() => MontageAnalysis.FollowFacesAsync(snapshot, draft, visionModules, activity, token), token);
                    token.ThrowIfCancellationRequested();
                    plan = plan with { Method = plan.Method + " · Visión", Warnings = warning.Length > 0 ? [.. plan.Warnings, warning] : plan.Warnings };
                }

                plan = plan.CheckCaptions(draft, options.Captions);
                result = draft;
                dialog.Hide();
            }
            catch (OperationCanceledException)
            {
                status.Text = "Montaje cancelado. Se conserva el proyecto.";
                dialog.Hide();
            }
            catch (Exception ex) when (ex is MediaException or IOException or UnauthorizedAccessException or ModuleException
                or EditException or InvalidOperationException or NotSupportedException or ArgumentException or FfmpegNotFoundException)
            {
                plan = null;
                config.Visibility = Visibility.Visible;
                list.Visibility = Visibility.Collapsed;
                dialog.SecondaryButtonText = "";
                dialog.PrimaryButtonText = "Volver a intentar";
                status.Text = "No se pudo preparar el montaje. " + ex.Message;
                scope.Report(null, "");
            }
            finally
            {
                busy = false;
                progress.Visibility = Visibility.Collapsed;
                list.IsEnabled = dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = true;
                RefreshSelection();
            }
        }

        await DialogGate.ShowAsync(dialog);
        if (result is null) await cancel.CancelAsync();
        await (cancel.IsCancellationRequested ? services.LongActions.ShowCancellingAsync(Title, work, scope) : work);
        if (cancel.IsCancellationRequested || result is null || plan is null) return;
        if (session.AddMontage(result, version, id))
        {
            string message = $"{result.Name} · {AutoSubtitles.Clock(result.Duration)}. Vuelve desde Secuencia › Abrir montaje. "
                + plan.Method + " " + string.Join(" ", plan.Warnings);
            session.Notify(plan.Warnings.Count == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning, Title, message.Trim());
        }
    }
}
