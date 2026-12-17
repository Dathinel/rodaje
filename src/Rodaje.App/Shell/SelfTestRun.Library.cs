using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Views.Library;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    private static async Task RawMaterialAsync(MainWindow window)
    {
        if (window.Session.MainTrack?.Clips.FirstOrDefault() is not { Generator: null } clip)
        {
            return;
        }

        MediaRef source = window.Session.Project.GetMedia(clip.MediaId);
        string original = source.Name;
        var org = new LibraryOrganization();
        LibraryFolder camera = org.CreateFolder(null, "Cámara 1");
        org.CreateFolder(null, "Audio");
        org.CreateFolder(camera.Id, "Recursos");
        org.StepFolder(camera.Id, -1);
        org.MoveMedia([source.Id], camera.Id);
        org.SetDisplayName(source, "Toma de apertura");
        org.SetRating(source.Id, 4);
        Subclip excerpt = org.AddSubclip(source.Id, "Primer segundo", Time.Zero, Time.FromSeconds(1));
        SmartBin bin = org.SaveCollection(SmartBin.FromFilters("Selección", new LibraryQuery(MinRating: 4), org));
        LibraryView library = window.LibraryPane;
        await library.PreviewForSelfTestAsync(org, async () =>
        {
            if (library.Folders.Count != 2 || library.Folders[0].Id != camera.Id
                || library.Folders[0].Summary != "1 medio · 1 carpeta" || library.Media.Any(item => item.Id == source.Id))
            {
                throw new InvalidOperationException("La biblioteca no respetó el orden o el contenido de las carpetas.");
            }

            await CaptureAsync(window, "biblioteca-brutos");
            if (!library.ShowMedia(source.Id) || library.Folders.Count != 1)
            {
                throw new InvalidOperationException("La biblioteca no reveló la carpeta del medio.");
            }

            ListViewBase view = ((GridView)library.FindName("MediaGrid")).Visibility == Microsoft.UI.Xaml.Visibility.Visible
                ? (GridView)library.FindName("MediaGrid") : (ListView)library.FindName("MediaList");
            if (view.SelectedItem is not MediaItem { IsSubclip: false, Name: "Toma de apertura" } media)
            {
                throw new InvalidOperationException("El nombre local del medio no aparece seleccionado en la biblioteca.");
            }

            await CaptureAsync(window, "biblioteca-subclips");
            Task rename = library.RenameMediaAsync(media);
            ContentDialog? dialog = null;
            try
            {
                for (int i = 0; i < 40 && dialog is null && !rename.IsCompleted; i++)
                {
                    await Task.Delay(25);
                    dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.XamlRoot).Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
                }

                if (dialog?.Content is not StackPanel panel || panel.Children.OfType<TextBox>().FirstOrDefault() is not { Text: "Toma de apertura" } box)
                {
                    throw new InvalidOperationException("El diálogo de nombre no mostró la ficha elegida.");
                }

                box.Text = "Apertura de la entrevista";
                // El ContentDialog vive en un Popup separado del árbol de la ventana.
                await CaptureElementAsync(dialog, "biblioteca-renombrar");
            }
            finally
            {
                dialog?.Hide();
                await rename.WaitAsync(TimeSpan.FromSeconds(5));
            }

            if (media.Name != "Toma de apertura" || source.Name != original || !library.ShowSubclip(excerpt.Id)
                || view.SelectedItem is not MediaItem { Subclip: { } selected } || selected.Id != excerpt.Id
                || !library.ShowCollection(bin.Id) || library.Folders.Count != 0 || library.Media.Count != 2
                || library.ShowCollection("inexistente") || library.ShowMedia("inexistente") || library.ShowFolder("inexistente"))
            {
                throw new InvalidOperationException("Falló la cancelación del nombre o la navegación por subclip y colección.");
            }
        });
    }
}
