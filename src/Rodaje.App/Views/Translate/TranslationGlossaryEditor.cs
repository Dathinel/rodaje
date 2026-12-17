using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Translate;
using Rodaje.App.Shell;
using Rodaje.App.Views.Analysis;

namespace Rodaje.App.Views.Translate;

/// <summary>El borrador se puede exportar. Solo Guardar sustituye el glosario del idioma.</summary>
internal static class TranslationGlossaryEditor
{
    public static async Task ShowAsync(XamlRoot root, EditorServices services, TranslationLanguage target,
        TranslationGlossaryStore store, TranslationGlossary initial)
    {
        var panel = new StackPanel { Width = AnalysisUi.PreviewWidth, Spacing = 8 };
        ContentDialog dialog = AnalysisUi.Dialog(root, $"Glosario · {target.Name}", "Guardar", panel);
        dialog.DefaultButton = ContentDialogButton.None;
        var list = new ListView { Height = 150, SelectionMode = ListViewSelectionMode.Single };
        AutomationProperties.SetName(list, "Términos y traducciones");
        var source = new TextBox { Header = "Original", PlaceholderText = "Ej. primer plano", IsSpellCheckEnabled = false };
        var translation = new TextBox { Header = $"Traducción · {target.Name}", IsSpellCheckEnabled = false };
        var pair = new Grid { ColumnSpacing = 8 };
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(translation, 1);
        pair.Children.Add(source);
        pair.Children.Add(translation);
        var apply = new Button();
        var remove = new Button { Content = "Quitar" };
        var clear = new Button();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(apply);
        actions.Children.Add(remove);
        actions.Children.Add(clear);
        var import = new Button { Content = "Importar TSV…" };
        var export = new Button { Content = "Exportar TSV…" };
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var files = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        files.Children.Add(import);
        files.Children.Add(export);
        files.Children.Add(count);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        panel.Children.Add(new TextBlock
        {
            Text = services.Settings.ReadOnly ? "Perfil de solo lectura. Puedes exportar una copia."
                : $"Se usa en todos tus proyectos. Respeta las mayúsculas. Hasta {TranslationGlossary.MaxLength} caracteres por campo.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(pair);
        panel.Children.Add(actions);
        panel.Children.Add(list);
        panel.Children.Add(files);
        panel.Children.Add(status);

        TranslationGlossary draft = initial;
        bool busy = false;
        bool updating = false;
        int index = -1;
        void Refresh()
        {
            GlossaryTerm? selected = index >= 0 ? draft.Entries[index] : null;
            bool editing = source.Text != (selected?.Source ?? "") || translation.Text != (selected?.Target ?? "");
            source.IsEnabled = translation.IsEnabled = !busy;
            list.IsEnabled = import.IsEnabled = !editing && !busy;
            export.IsEnabled = list.IsEnabled && draft.Entries.Count > 0;
            apply.Content = index < 0 ? "Agregar" : "Actualizar";
            apply.IsEnabled = editing && !busy;
            clear.Content = editing ? "Descartar edición" : "Nuevo";
            clear.IsEnabled = !busy && (editing || index >= 0);
            remove.IsEnabled = list.IsEnabled && index >= 0;
            count.Text = $"{draft.Entries.Count} / {TranslationGlossary.MaxEntries}";
            dialog.IsPrimaryButtonEnabled = !busy && !editing && !services.Settings.ReadOnly && !initial.Entries.SequenceEqual(draft.Entries);
        }

        void Select(int at)
        {
            updating = true;
            index = at;
            list.SelectedIndex = at;
            source.Text = at < 0 ? "" : draft.Entries[at].Source;
            translation.Text = at < 0 ? "" : draft.Entries[at].Target;
            updating = false;
            status.Text = "";
            Refresh();
        }

        void ShowDraft(TranslationGlossary value, string message)
        {
            updating = true;
            draft = value;
            list.ItemsSource = draft.Entries.Select(t => $"{t.Source} → {t.Target}").ToArray();
            Select(-1);
            status.Text = message;
        }

        void Changed()
        {
            if (updating) return;
            Refresh();
            status.Text = apply.IsEnabled ? $"Pulsa «{apply.Content}» para incluir el cambio en la lista." : "";
        }

        source.TextChanged += (_, _) => Changed();
        translation.TextChanged += (_, _) => Changed();
        list.SelectionChanged += (_, _) =>
        {
            if (!updating) Select(list.SelectedIndex);
        };
        clear.Click += (_, _) =>
        {
            Select(-1);
            source.Focus(FocusState.Programmatic);
        };
        remove.Click += (_, _) => ShowDraft(draft.Remove(index), "Término retirado. Pulsa Guardar para confirmar la lista.");
        apply.Click += (_, _) =>
        {
            try
            {
                ShowDraft(draft.Edit(index, source.Text, translation.Text), "Pulsa Guardar para confirmar la lista.");
                source.Focus(FocusState.Programmatic);
            }
            catch (TranslationException ex)
            {
                status.Text = ex.Message;
            }
        };

        (string Name, string Spec) filter = ("Glosario TSV (*.tsv)", "*.tsv");
        async Task<bool> TransferAsync(Func<Task> transfer)
        {
            busy = true;
            Refresh();
            status.Text = "Procesando glosario…";
            try
            {
                await transfer();
                return true;
            }
            catch (Exception ex) when (ex is TranslationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                status.Text = $"No se pudo completar la operación. {ex.Message}";
                return false;
            }
            finally
            {
                busy = false;
                Refresh();
            }
        }

        import.Click += (_, _) =>
        {
            IReadOnlyList<string> paths = FileDialogs.Open(services.Player.WindowHandle, "Importar glosario", false,
                FileDialogFolderPolicy.OpenFolder(services.Settings.Current), filter);
            if (paths.Count == 0) return;
            UiTask.Run(TransferAsync(async () =>
            {
                TranslationGlossary incoming = await Task.Run(() => TranslationGlossary.Read(paths[0]));
                TranslationGlossary merged = draft.Merge(incoming);
                int added = merged.Entries.Count - draft.Entries.Count;
                ShowDraft(merged, added > 0 ? $"Términos nuevos · {added}. Pulsa Guardar para confirmar la lista." : "El archivo no contiene términos nuevos.");
            }));
        };
        export.Click += (_, _) =>
        {
            string? path = FileDialogs.Save(services.Player.WindowHandle, "Exportar glosario", $"glosario-{target.Code}.tsv", "tsv",
                FileDialogFolderPolicy.SaveFolder(services.Settings.Current, SaveDialogKind.Subtitles), filter);
            if (path is null) return;
            UiTask.Run(TransferAsync(async () =>
            {
                await Task.Run(() => store.Export(path, draft));
                status.Text = $"Copia exportada a {Path.GetFileName(path)}.";
            }));
        };
        async Task SaveAsync(ContentDialogButtonClickEventArgs args)
        {
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            args.Cancel = true;
            try
            {
                args.Cancel = !await TransferAsync(() => Task.Run(() => store.Save(target.Code, initial, draft)));
            }
            finally
            {
                deferral.Complete();
            }
        }

        dialog.PrimaryButtonClick += (_, args) => UiTask.Run(SaveAsync(args));
        dialog.Closing += (_, args) => args.Cancel = busy;
        ShowDraft(initial, "Selecciona una fila para editarla o importa dos columnas TSV en UTF-8.");
        await DialogGate.ShowAsync(dialog);
    }
}
