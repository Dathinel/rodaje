using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Views.Plugins;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    /// <summary>Usa la carpeta de ejemplos sin guardarla como preferencia, publicar ni instalar contenido.</summary>
    private static async Task CommunityAsync(MainWindow window)
    {
        if (Environment.GetEnvironmentVariable("RODAJE_PRUEBA_COMUNIDAD") is not { Length: > 0 } folder) return;
        window.ShowPage(ShellPage.Plugins);
        try
        {
            if (window.PluginsPage is not { } page) throw new InvalidOperationException("No se abrió el gestor de complementos.");
            await page.UpdatesChecked;
            await page.OpenCommunityAsync();
            await page.ScanCommunityAsync(folder, remember: false);
            var query = (TextBox)page.FindName("CommunityQuery");
            var list = (ListView)page.FindName("CommunityList");
            var items = (ComboBox)page.FindName("CommunityItems");
            var preview = (Border)page.FindName("CommunityPreview");
            if (list.Items.Count < 4 || ((TextBlock)page.FindName("CommunityOrigin")).Text.Contains("SHA-256", StringComparison.Ordinal) == false)
                throw new InvalidOperationException("La comunidad no muestra la colección Plano con su SHA-256. " +
                    ((TextBlock)page.FindName("CommunityStatus")).Text);
            await Task.Delay(180);
            await CaptureAsync(window, "comunidad");
            query.Text = "paso de madera";
            await Task.Delay(150);
            if (list.Items.Count != 1 || list.SelectedItem is not CommunityCard { Package.Manifest.Id: "plano-sonidos" }
                || items.Items.Count != 6 || preview.Child is not Viewbox { Child: Canvas wave } || wave.Children.Count != 64)
                throw new InvalidOperationException("La búsqueda y la muestra del sonido no coinciden.");
            await CaptureAsync(window, "comunidad-sonidos");
            query.Text = "subtitulo dia";
            await Task.Delay(150);
            if (list.SelectedItem is not CommunityCard { Package.Manifest.Id: "plano-lectura" } || preview.Child is not Border)
                throw new InvalidOperationException("No se encontró la muestra de texto por su nombre sin tildes.");
            items.SelectedIndex = 1;
            await Task.Delay(150);
            await CaptureAsync(window, "comunidad-estilo");
            query.Text = "zz-sin-coincidencias-de-comunidad";
            await Task.Delay(100);
            if (list.Items.Count != 0 || ((TextBlock)page.FindName("CommunityEmpty")).Visibility != Visibility.Visible)
                throw new InvalidOperationException("Una búsqueda vacía en comunidad dejó visible la ficha anterior.");
            query.Text = "";
            new ButtonAutomationPeer((Button)page.FindName("CommunityBack")).Invoke();
            await Task.Delay(150);
            if (((Grid)page.FindName("ManagerPanel")).Visibility != Visibility.Visible)
                throw new InvalidOperationException("No se volvió al catálogo del gestor.");
            Program.Metrics.Note("autoprueba: comunidad, carpeta, búsqueda, muestras de audio y texto y vuelta al gestor correctas");
        }
        finally
        {
            window.ClosePage();
        }
    }
}
