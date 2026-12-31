using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services;
using Rodaje.App.Views.Markers;
using Rodaje.Core.Commands;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    private static async Task ReviewsAsync(MainWindow window)
    {
        var session = window.Session;
        var library = window.LibraryPane;
        library.ShowMarkers();
        await Task.Delay(200);
        var panel = (MarkersPanel)library.FindName("MarkersView");
        var at = session.EditPosition;
        const string comment = "Bajar la música antes de la primera frase.";
        Task adding = panel.ReviewAsync(null);
        ContentDialog? dialog = null;
        try
        {
            for (int i = 0; i < 100 && dialog is null && !adding.IsCompleted; i++)
            {
                await Task.Delay(40);
                dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.XamlRoot)
                    .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
            }
            if (dialog?.Content is not StackPanel fields || dialog.IsPrimaryButtonEnabled)
                throw new InvalidOperationException("El diálogo de comentarios no se abrió vacío.");
            var inputs = fields.Children.OfType<TextBox>().ToArray();
            inputs[0].Text = "Eva";
            inputs[1].Text = comment;
            await Task.Delay(250);
            if (!dialog.IsPrimaryButtonEnabled)
                throw new InvalidOperationException("El comentario completo no se pudo añadir.");
            await CaptureElementAsync(dialog, "comentario-autor");
        }
        finally
        {
            dialog?.Hide();
            await adding.WaitAsync(TimeSpan.FromSeconds(5));
        }

        int before = session.Sequence.Markers.Count;
        session.Execute(Edits.AddReview(session.SequenceId, at, "Eva", comment));
        var row = panel.Items.Last(item => item.ReviewAuthor == "Eva" && item.Note == comment && item.At == at);
        await CaptureAsync(window, "comentarios");
        var pending = (ToggleButton)panel.FindName("Pending");
        pending.IsChecked = true;
        session.Execute(Edits.EditReview(session.SequenceId, row.Id, comment, true));
        if (panel.Items.Any(r => r.Id == row.Id)) throw new InvalidOperationException("Se mostró un comentario resuelto entre los pendientes.");
        window.ToggleMixer();
        if (!window.GoToHit(new ProjectHit(ProjectTarget.Marker, row.Id, comment, "Eva", at))
            || pending.IsChecked == true || ((ListView)panel.FindName("MarkerList")).SelectedItem is not MarkerItem selected || selected.Id != row.Id)
            throw new InvalidOperationException("La búsqueda no reveló el comentario resuelto.");
        if (!panel.Items.Any(r => r.Id == row.Id && r.Resolved) || !session.Undo()
            || !panel.Items.Any(r => r.Id == row.Id && !r.Resolved) || !session.Undo()
            || session.Sequence.Markers.Count != before)
            throw new InvalidOperationException("No se pudo resolver y deshacer el comentario en su fotograma.");
        library.ShowFolder(null);
    }
}
