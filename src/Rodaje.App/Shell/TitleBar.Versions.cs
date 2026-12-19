using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Versions;
using Rodaje.App.Theme;
using Rodaje.App.Views.Inspector;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Shell;

internal sealed partial class TitleBar
{
    private void OnVersionsClick(object sender, RoutedEventArgs e) => UiTask.Run(OpenVersionsAsync());

    internal async Task OpenVersionsAsync(ProjectVersions? localStore = null)
    {
        if (DialogGate.IsOpen || Session is not { } session || XamlRoot is null)
        {
            return;
        }

        if (session.IsBusy || session.IsInGesture || session.CollabHistory is not null)
        {
            session.Notify(NotificationSeverity.Informational, "Versiones del montaje",
                session.CollabHistory is not null ? "Sal de la sala para gestionar las versiones locales del proyecto."
                : "Termina la edición o la operación en curso antes de gestionar las versiones.");
            return;
        }

        if (localStore is null && session.FilePath is null && !await session.SaveAsAsync())
        {
            return;
        }

        string? path = session.FilePath;
        if ((path is null && localStore is null) || session.CollabHistory is not null)
        {
            return;
        }

        Project original = session.Project;
        try
        {
            var store = localStore ?? new ProjectVersions(path!);
            List<ProjectVersion> versions = await Task.Run(store.List);
            if (XamlRoot is null || !StillOpen())
            {
                return;
            }

            var name = new TextBox { PlaceholderText = "Ej. Corte para revisión", MaxLength = ProjectVersions.MaxNameLength };
            AutomationProperties.SetName(name, "Nombre de la nueva versión");
            var save = new Button { Content = "Guardar versión", IsEnabled = false };
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(name);
            Grid.SetColumn(save, 1);
            row.Children.Add(save);
            var source = new ComboBox { Header = "Versión de partida", HorizontalAlignment = HorizontalAlignment.Stretch };
            var target = new ComboBox { Header = "Comparar con", HorizontalAlignment = HorizontalAlignment.Stretch };
            var message = VersionText("");
            var counts = VersionText("");
            counts.Foreground = ThemeResources.Brush("AccentBrush");
            var summary = VersionText("");
            var examples = VersionText("");
            var body = new StackPanel { Spacing = 8, Width = Math.Clamp(XamlRoot.Size.Width - 120, 220, 408) };
            body.Children.Add(VersionText("Guarda el montaje actual con sus cambios pendientes. Las versiones usan los mismos archivos de medios."));
            body.Children.Add(row);
            body.Children.Add(message);
            body.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 4, 0, 0), Background = ThemeResources.Brush("StrokeBrush") });
            body.Children.Add(source);
            body.Children.Add(target);
            body.Children.Add(counts);
            body.Children.Add(summary);
            body.Children.Add(examples);
            body.Children.Add(VersionText("Restaurar crea una copia de la versión de partida junto al proyecto. El montaje abierto sigue intacto."));
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Versiones del montaje",
                Content = new ScrollViewer { Content = body, MaxHeight = Math.Max(140, XamlRoot.Size.Height - 240) },
                PrimaryButtonText = "Restaurar como copia",
                IsPrimaryButtonEnabled = false,
                CloseButtonText = "Cerrar",
            };
            bool writing = false;
            bool ready = false;
            int generation = 0;
            name.TextChanged += (_, _) => save.IsEnabled = !writing && ProjectVersions.IsValidName(name.Text);
            save.Click += (_, _) => UiTask.Run(SaveVersionAsync());
            dialog.Closing += (_, args) => args.Cancel = writing;
            source.SelectionChanged += (_, _) => QueueRefresh();
            target.SelectionChanged += (_, _) => QueueRefresh();
            void QueueRefresh()
            {
                if (!ready || writing) return;
                // Nunca habilitar Restaurar con el resultado de una selección anterior.
                dialog.IsPrimaryButtonEnabled = false;
                int ticket = ++generation;
                DispatcherQueue.RunAfterEvent(() =>
                {
                    if (ready && !writing && ticket == generation) UiTask.Run(CompareAsync());
                });
            }
            Populate();
            ContentDialogResult? result = await DialogGate.ShowAsync(dialog);
            generation++;
            ready = false;
            if (result == ContentDialogResult.Primary && source.SelectedIndex >= 0 && !StillOpen())
            {
                session.Notify(NotificationSeverity.Warning, "Versiones del montaje", "El proyecto cambió o está ocupado. No se restauró la copia; vuelve a intentarlo.");
            }
            else if (result == ContentDialogResult.Primary && source.SelectedIndex >= 0)
            {
                ProjectVersion selected = versions[source.SelectedIndex];
                string copy = await Task.Run(() => store.RestoreCopy(selected));
                session.Notify(NotificationSeverity.Success, "Copia restaurada", Path.GetFileName(copy),
                    new NotificationAction("Abrir copia", () => UiTask.Run(session.OpenProjectAsync(copy))),
                    new NotificationAction("Mostrar", () => ExplorerCommands.Show(session, copy)));
            }

            void Populate()
            {
                ready = false;
                source.Items.Clear();
                target.Items.Clear();
                target.Items.Add("Montaje actual");
                foreach (ProjectVersion version in versions)
                {
                    source.Items.Add(version.Label);
                    target.Items.Add(version.Label);
                }

                source.Visibility = target.Visibility = versions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (versions.Count == 0)
                {
                    message.Text = "Aún no hay versiones. Escribe un nombre para guardar la primera.";
                    return;
                }

                source.SelectedIndex = 0;
                target.SelectedIndex = 0;
                ready = true;
                UiTask.Run(CompareAsync());
            }

            async Task SaveVersionAsync()
            {
                if (writing || !StillOpen() || !ProjectVersions.IsValidName(name.Text))
                {
                    return;
                }

                writing = true;
                generation++;
                dialog.IsPrimaryButtonEnabled = save.IsEnabled = name.IsEnabled = source.IsEnabled = target.IsEnabled = false;
                message.Text = "Guardando versión…";
                try
                {
                    string label = name.Text;
                    Project snapshot = session.Project.Clone();
                    ProjectVersion version = await Task.Run(() => store.Save(snapshot, label));
                    name.Text = "";
                    versions.Insert(0, version);
                    message.Text = $"«{version.Name}» se guardó en {Path.GetFileName(store.Folder)}.";
                    Populate();
                }
                catch (Exception ex) when (VersionFailure(ex))
                {
                    message.Text = "No se guardó la versión. " + ex.Message;
                }
                finally
                {
                    writing = false;
                    name.IsEnabled = source.IsEnabled = target.IsEnabled = true;
                    save.IsEnabled = ProjectVersions.IsValidName(name.Text);
                    if (!dialog.IsPrimaryButtonEnabled && name.Text.Length > 0)
                    {
                        await CompareAsync();
                    }
                }
            }

            async Task CompareAsync()
            {
                if (!ready || source.SelectedIndex < 0 || target.SelectedIndex < 0)
                {
                    return;
                }

                int ticket = ++generation;
                dialog.IsPrimaryButtonEnabled = false;
                counts.Text = "Comparando…";
                examples.Text = summary.Text = "";
                await Task.Delay(120);
                if (ticket != generation || !StillOpen())
                {
                    return;
                }

                ProjectVersion left = versions[source.SelectedIndex];
                ProjectVersion? right = target.SelectedIndex == 0 ? null : versions[target.SelectedIndex - 1];
                Project? current = right is null ? session.Project.Clone() : null;
                string sequenceId = session.SequenceId;
                try
                {
                    VersionComparison delta = await Task.Run(() =>
                        VersionComparison.Compare(store.Load(left), current ?? store.Load(right!), sequenceId));
                    if (ticket != generation)
                    {
                        return;
                    }

                    counts.Text = $"Clips   +{delta.Added} añadido{Plural(delta.Added)}    −{delta.Removed} quitado{Plural(delta.Removed)}    {delta.Modified} modificado{Plural(delta.Modified)}";
                    static string Plural(int count) => count == 1 ? "" : "s";
                    summary.Text = delta.Summary;
                    examples.Text = string.Join(Environment.NewLine, delta.Examples);
                    dialog.IsPrimaryButtonEnabled = true;
                }
                catch (Exception ex) when (VersionFailure(ex))
                {
                    if (ticket == generation)
                    {
                        counts.Text = "No se pudo comparar. " + ex.Message;
                    }
                }
            }
        }
        catch (Exception ex) when (VersionFailure(ex))
        {
            session.Notify(NotificationSeverity.Error, "Versiones del montaje", ex.Message);
        }

        bool StillOpen() => ReferenceEquals(original, session.Project) && session.FilePath == path
            && session.CollabHistory is null && !session.IsBusy && !session.IsInGesture;
    }

    private static TextBlock VersionText(string text) => new()
    {
        Style = ThemeResources.Style("LabelTextStyle"),
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.None,
    };

    private static bool VersionFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or NotSupportedException or ProjectFormatException;
}
