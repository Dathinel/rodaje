using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Rodaje.App.Services.Onboarding;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Views.Preferences;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Shell;

internal static partial class ChaosRun
{
    private sealed partial class Catalog
    {
        private async Task PanelsAsync()
        {
            await VisitAsync(ActionIds.Export, () => window.ExportPage is { IsLoaded: true, Model: not null }, wait: true);
            await VisitAsync(ActionIds.ShowShortcuts, () => window.ShortcutsPage?.IsLoaded == true);
            await VisitAsync(ActionIds.ShowPlugins, () => window.PluginsPage?.IsLoaded == true);
            await VisitAsync(ShellShortcuts.FindAction, () => Dialog?.Content is ActionFinderView finder
                && finder.FindName("Results") is ListView { SelectedItem: ActionResult { Id: "view.preferences.performance" } }, wait: true);

            var rootPanel = (FrameworkElement)window.Content;
            var history = (Button)rootPanel.FindName("HistoryButton");
            await VisitAsync(ActionIds.ShowHistory, () => history.Flyout?.IsOpen == true);
            history.Flyout?.Hide();
            await VisitAsync(ActionIds.ShowMixer, () => window.TimelinePane.Visibility == Visibility.Collapsed
                && rootPanel.FindName("Mixer") is UIElement { Visibility: Visibility.Visible });
            Router.Invoke(ActionIds.ShowMixer);

            await VisitAsync(ActionIds.GoToTime, () => Dialog is { Title: "Ir a tiempo", Content: StackPanel content }
                && content.Children.OfType<TextBox>().Any(box => box.Text.Length > 0));
            await VisitAsync(PlayerShortcuts.ProjectFormat, () => Dialog is { Title: "Formato del proyecto", PrimaryButtonText: "Aplicar" });
            await VisitAsync(PlayerShortcuts.FullScreen, () => window.PlayerPane.IsFullScreen);
            Router.Invoke(PlayerShortcuts.FullScreen);
            await ToggleAsync(PlayerShortcuts.SafeAreas, () => window.PlayerPane.ShownSafeZones is not null);
            await ToggleAsync(PlayerShortcuts.Scopes, () => window.PlayerPane.Scopes.Visibility == Visibility.Visible);
            await ToggleAsync(PlayerShortcuts.Compare, () => window.PlayerPane.FindName("CompareButton") is ToggleButton { IsChecked: true });

            // Empezar por Rendimiento. Abrir General cuando ya se ve General ocultaría un enlace al índice erróneo.
            int count = PreferenceSections.All.Count;
            for (int i = 1; i <= count; i++)
            {
                int index = i % count;
                await VisitAsync(PreferenceSections.All[index].Id, () => PreferenceVisible(index));
            }
            await VisitAsync(ActionIds.ShowPreferences, () => PreferenceVisible(0));

            await VisitAsync(ActionIds.LayoutMoreViewer, () => window.Settings.TimelineShare == TimelineProportion.MoreViewer);
            await VisitAsync(ActionIds.LayoutBalanced, () => window.Settings.TimelineShare == TimelineProportion.Balanced);
            await VisitAsync(ActionIds.LayoutMoreTimeline, () => window.Settings.TimelineShare == TimelineProportion.MoreTimeline);
            foreach (WorkspaceProfile profile in WorkspaceProfiles.Factory)
            {
                await VisitAsync(ShellShortcuts.Workspace(profile), () => window.Settings.Workspace == profile.Id
                    && window.Settings.TimelineShare == profile.TimelineShare && window.InspectorPane.CurrentTabName == profile.InspectorTab);
            }

            window.Settings.HintsShown.Add(OnboardingGuide.FirstEdit);
            window.Settings.HintsEnabled = false;
            await VisitAsync(ShellShortcuts.ResetHints, () => window.Settings.HintsEnabled && window.Settings.HintsShown.Count == 0);
            await VisitAsync(ShellShortcuts.MarkersPanel, () => window.LibraryPane.FindName("CategoryTitle") is TextBlock { Text: "Marcadores" });
            await VisitAsync(ShellShortcuts.TranscriptPanel, () => window.LibraryPane.FindName("CategoryTitle") is TextBlock { Text: "Transcripción" });
        }

        private bool PreferenceVisible(int index) => Dialog?.Content is PreferencesView view
            && view.FindName("Sections") is ListView sections && sections.SelectedIndex == index
            && view.FindName("CompactSections") is ComboBox compact && compact.SelectedIndex == index
            && view.FindName("Pages") is Grid pages && pages.Children[index].Visibility == Visibility.Visible
            && pages.Children.Count(page => page.Visibility == Visibility.Visible) == 1;

        private async Task FillersAsync()
        {
            MediaRef media = Session.Project.GetMedia(Video.Clips[0].MediaId);
            var transcript = new MediaTranscript
            {
                Id = "prueba-muletillas", MediaId = media.Id, Language = "es", Model = "sintético",
                Created = DateTime.UtcNow, MediaDuration = media.Duration,
                Words =
                [
                    new SpokenWord { Start = Time.Zero, End = Time.FromSeconds(0.3), Text = "hola", Confidence = 1 },
                    new SpokenWord { Start = Time.FromSeconds(0.5), End = Time.FromSeconds(0.7), Text = "eh", Confidence = 1 },
                    new SpokenWord { Start = Time.FromSeconds(1), End = Time.FromSeconds(1.3), Text = "mundo", Confidence = 1 },
                ],
            };
            if (!Session.Execute(new SetTranscriptCommand(media.Id, transcript)))
            {
                throw new InvalidOperationException("No se pudo preparar la transcripción del catálogo.");
            }

            Session.Select([Audio.Clips[0].Id]);
            await VisitAsync(TranscriptShortcuts.RemoveFillers, () => Dialog is { Title: "Quitar muletillas", IsPrimaryButtonEnabled: true }
                && window.LibraryPane.TranscriptPanel.Model.Fillers.Count == 1);
            Session.Undo();
        }
    }
}
