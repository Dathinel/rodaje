using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Views.Export;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Export;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    /// <summary>Abre la revisión real y prueba el salto en una copia sintética sin alterar la sesión.</summary>
    private static async Task PreflightAsync(MainWindow window)
    {
        if (window.Session.Sequence.Duration <= Time.Zero)
        {
            return;
        }

        window.ShowPage(ShellPage.Export);
        ContentDialog? dialog = null;
        try
        {
            for (int i = 0; i < 150 && window.ExportPage?.FindName("ReviewButton") is not Button { IsEnabled: true, IsLoaded: true }; i++)
            {
                await Task.Delay(100);
            }

            if (window.ExportPage?.FindName("ReviewButton") is not Button { IsEnabled: true } button)
            {
                throw new InvalidOperationException("La revisión del rango no se habilitó en Exportar.");
            }

            new ButtonAutomationPeer(button).Invoke();
            dialog = await ReviewPopupAsync(window);
            await CaptureElementAsync(dialog, "exportar-revision");
            dialog.Hide();
            for (int i = 0; i < 100 && DialogGate.IsOpen; i++)
            {
                await Task.Delay(25);
            }

            if (DialogGate.IsOpen || !button.IsEnabled)
            {
                throw new InvalidOperationException("Cerrar la revisión no devolvió el control a Exportar.");
            }

            dialog = null;
            var project = new Project
            {
                Media = [new MediaRef { Id = "a", Name = "Plano de llegada.mp4", HasVideo = true, Duration = Time.FromSeconds(2) }],
                Sequences = [new Sequence
                {
                    Id = "prueba",
                    VideoTracks = [new Track
                    {
                        Id = "v", Kind = TrackKind.Video,
                        Clips =
                        [
                            new Clip { Id = "primero", MediaId = "a", SourceOut = Time.FromSeconds(1) },
                            new Clip { Id = "segundo", MediaId = "a", Start = Time.FromSeconds(2), SourceOut = Time.FromSeconds(1) },
                        ],
                    }],
                }],
            };
            var review = new ExportView.ReviewDialog(window.XamlRoot!, "Secuencia de prueba");
            Task<ReviewFinding?> selection = review.ShowAsync(new ExportRequest(project, "prueba", "", ExportPresets.YouTube1080p.Settings));
            dialog = await ReviewPopupAsync(window);
            await CaptureElementAsync(dialog, "exportar-revision-avisos");
            if (dialog.Content is not StackPanel panel ||
                panel.Children.OfType<ScrollViewer>().Single().Content is not StackPanel rows ||
                rows.Children.OfType<StackPanel>().SelectMany(r => r.Children.OfType<HyperlinkButton>()).ToArray() is not [_, var gap] ||
                FrameworkElementAutomationPeer.CreatePeerForElement(gap)?.GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke)
            {
                throw new InvalidOperationException("La revisión no muestra los dos avisos con enlaces accesibles.");
            }

            invoke.Invoke();
            if (await selection.WaitAsync(TimeSpan.FromSeconds(5)) is not { Kind: ReviewKind.PictureGap } target ||
                target.Start != Time.FromSeconds(1))
            {
                throw new InvalidOperationException("El enlace al hueco no apunta al segundo uno.");
            }

            dialog = null;
            Program.Metrics.Note("autoprueba: revisión de exportación, archivo ausente y salto al hueco correctos");
        }
        finally
        {
            dialog?.Hide();
            window.ClosePage();
        }
    }

    private static async Task<ContentDialog> ReviewPopupAsync(MainWindow window)
    {
        for (int i = 0; i < 600; i++)
        {
            await Task.Delay(50);
            ContentDialog? dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.XamlRoot)
                .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
            if (dialog?.Content is StackPanel panel && panel.Children.OfType<ProgressBar>().Any(p => p.Visibility == Visibility.Collapsed))
            {
                return dialog;
            }
        }

        throw new TimeoutException("La revisión de exportación no terminó en 30 segundos.");
    }
}
