using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Settings;
using Rodaje.App.Views.Inspector;

namespace Rodaje.App.Shell;

/// <summary>Las preguntas del editor con diálogos reales: ContentDialog de WinUI y los de archivos de Windows.</summary>
internal sealed class ShellDialogs(Window window, nint hwnd, SettingsStore settings, Func<string?> currentProjectPath) : IEditorDialogs
{
    public async Task<UnsavedChangesChoice> AskSaveChangesAsync(string projectName)
    {
        if (window.Content?.XamlRoot is not { } root)
        {
            return UnsavedChangesChoice.Cancel;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "¿Guardar los cambios?",
            Content = $"«{projectName}» tiene cambios sin guardar. Si no los guardas, se pierden.",
            PrimaryButtonText = "Guardar",
            SecondaryButtonText = "No guardar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await DialogGate.ShowAsync(dialog) switch
        {
            ContentDialogResult.Primary => UnsavedChangesChoice.Save,
            ContentDialogResult.Secondary => UnsavedChangesChoice.Discard,
            _ => UnsavedChangesChoice.Cancel,
        };
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText) =>
        ConfirmAsync(title, message, confirmText, CancellationToken.None);

    /// <summary>Como <see cref="ConfirmAsync(string, string, string)"/>, pero la pregunta se retira sola (como un «no») si se cancela <paramref name="withdrawn"/>.</summary>
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, CancellationToken withdrawn)
    {
        if (window.Content?.XamlRoot is not { } root)
        {
            return false;
        }

        // Lo que no se deshace no se confirma con Intro: el botón por defecto es Cancelar.
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirmText,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
        };
        // Se cancela desde el hilo de la sala: el diálogo se cierra en el de la interfaz.
        Microsoft.UI.Dispatching.DispatcherQueue dispatcher = window.DispatcherQueue;
        using CancellationTokenRegistration hide = withdrawn.Register(() => dispatcher.RunLater(dialog.Hide));
        return await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary && !withdrawn.IsCancellationRequested;
    }

    public Task<string?> PickProjectToOpenAsync()
    {
        IReadOnlyList<string> picked = FileDialogs.Open(hwnd, "Abrir proyecto", multiple: false,
            FileDialogFolderPolicy.OpenFolder(settings.Current), FileDialogs.ProjectFilter, FileDialogs.AllFilter);
        string? path = picked.Count > 0 ? picked[0] : null;
        Remember(path, project: true);
        return Task.FromResult(path);
    }

    public Task<string?> PickProjectSavePathAsync(string suggestedFileName)
    {
        string? path = FileDialogs.Save(hwnd, "Guardar proyecto", suggestedFileName, "rodaje",
            FileDialogFolderPolicy.SaveFolder(settings.Current, SaveDialogKind.Project,
                currentProjectPath() is { } project ? Path.GetDirectoryName(project) : null), FileDialogs.ProjectFilter);
        return Task.FromResult(path);
    }

    public void ProjectSavedAs(string path)
    {
        if (settings.ReadOnly) return;
        FileDialogFolderPolicy.RememberSave(settings.Current, SaveDialogKind.Project, path);
        Remember(path, project: true, updateOpen: false);
    }

    public Task<IReadOnlyList<string>> PickMediaFilesAsync()
    {
        IReadOnlyList<string> picked = FileDialogs.Open(hwnd, "Importar medios", multiple: true,
            FileDialogFolderPolicy.OpenFolder(settings.Current), FileDialogs.MediaFilter, FileDialogs.AllFilter);
        Remember(picked.Count > 0 ? picked[0] : null, project: false);
        return Task.FromResult(picked);
    }

    private void Remember(string? path, bool project, bool updateOpen = true)
    {
        if (path is null || Path.GetDirectoryName(path) is not { } folder)
        {
            return;
        }

        if (project)
        {
            settings.Current.LastProjectFolder = folder;
        }
        else
        {
            settings.Current.LastMediaFolder = folder;
        }

        if (updateOpen)
        {
            FileDialogFolderPolicy.RememberOpen(settings.Current, path);
        }
    }
}
