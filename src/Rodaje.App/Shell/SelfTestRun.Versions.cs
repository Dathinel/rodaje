using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services.Versions;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    private static async Task VersionsAsync(MainWindow window)
    {
        // El comando y los controles de Archivo usan un almacén temporal para no escribir junto al proyecto abierto.
        var session = window.Session;
        var state = (session.Project, session.FilePath, session.History.Count, session.IsDirty);
        var original = ProjectSerializer.Serialize(session.Project);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("rodaje-versiones-");
        try
        {
            var store = new ProjectVersions(Path.Combine(temp.FullName, "Entrevista.rodaje"));
            Project draft = session.Project.Clone();
            Clip? clip = draft.GetSequence(session.SequenceId).AllTracks.SelectMany(t => t.Clips).FirstOrDefault();
            if (clip is not null)
            {
                clip.Enabled = !clip.Enabled;
            }

            await Task.Run(() => store.Save(draft, "Primer corte"));
            var bar = ((Grid)window.Content!).Children.OfType<TitleBar>().Single();
            Task showing = bar.OpenVersionsAsync(store);
            ContentDialog? dialog = null;
            try
            {
                for (int i = 0; i < 100 && dialog is null && !showing.IsCompleted; i++)
                {
                    await Task.Delay(40);
                    dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.XamlRoot)
                        .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault(d => d.Title is "Versiones del montaje");
                }

                if (dialog?.Content is not ScrollViewer { Content: StackPanel body })
                {
                    throw new InvalidOperationException("No se abrió el diálogo de versiones del montaje.");
                }

                var fields = body.Children.OfType<Grid>().Single().Children;
                var name = fields.OfType<TextBox>().Single();
                var save = fields.OfType<Button>().Single();
                var choices = body.Children.OfType<ComboBox>().ToArray();
                await WaitUntilAsync(() => dialog.IsPrimaryButtonEnabled, "Falló la comparación con el montaje actual.");
                name.Text = "Para revisión";
                await WaitUntilAsync(() => save.IsEnabled, "El nombre no habilitó Guardar versión.");
                await CaptureElementAsync(dialog, "versiones-guardar");
                new ButtonAutomationPeer(save).Invoke();
                await WaitUntilAsync(() => choices[0].Items.Count == 2 && dialog.IsPrimaryButtonEnabled,
                    "No se completó la escritura y comparación de la segunda versión.");
                choices[0].SelectedIndex = 1;
                choices[1].SelectedIndex = 1;
                await WaitUntilAsync(() => dialog.IsPrimaryButtonEnabled, "Falló la comparación entre versiones.");
                if (clip is not null && !body.Children.OfType<TextBlock>().Any(b => b.Text.Contains("1 modificado", StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException("El cambio de estado del clip no aparece en la comparación.");
                }

                await CaptureElementAsync(dialog, "versiones-comparar");
            }
            finally
            {
                dialog?.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }

            if (store.List().Count != 2 || state != (session.Project, session.FilePath, session.History.Count, session.IsDirty)
                || ProjectSerializer.Serialize(session.Project) != original)
            {
                throw new InvalidOperationException("La autoprueba de versiones alteró la sesión o no conservó ambos cortes.");
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }

        static async Task WaitUntilAsync(Func<bool> ready, string failure)
        {
            for (int i = 0; i < 150 && !ready(); i++) await Task.Delay(40);
            if (!ready()) throw new InvalidOperationException(failure);
        }
    }
}
