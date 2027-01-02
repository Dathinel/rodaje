using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Packages;
using Rodaje.App.Services.Settings;
using Rodaje.App.Shell;
using Rodaje.App.Views.Plugins.Logic;
using Rodaje.App.Views.Relink;
using Rodaje.Packages;

namespace Rodaje.App.Views.Plugins;

internal sealed partial class CommunityCard(CommunityPackage package, PackageScan installed)
{
    public CommunityPackage Package { get; } = package;
    public string Title { get; } = $"{package.Manifest.Name} · {package.Manifest.Version}";

    public override string ToString() => Title;
    public string Author { get; } = $"{package.Manifest.Author} · {package.Manifest.License}";
    public string State { get; } = package.State(installed).Label;
}

internal sealed partial class PluginsView
{
    private Action? _cancelCommunity;
    private string? _communityFolder;
    private CommunityScan? _communityScan;
    private CommunityPackage? SelectedCommunity => (CommunityList.SelectedItem as CommunityCard)?.Package;

    private void OnCommunityClick(object sender, RoutedEventArgs e) => UiTask.Run(OpenCommunityAsync);

    internal async Task OpenCommunityAsync()
    {
        if (_services is null) return;
        ManagerPanel.Visibility = Visibility.Collapsed;
        CommunityPanel.Visibility = Visibility.Visible;
        await RunCommunityAsync("Abriendo comunidad…", async (catalog, token) =>
        {
            // Leer la preferencia no toca la carpeta elegida, que puede estar en una unidad desconectada.
            if (_communityScan is null)
            {
                _communityFolder = await Task.Run(catalog.RememberedFolder, token);
                CommunityStatus.Text = _communityFolder is null ? "Solo se admiten paquetes de contenido sin código."
                    : "Pulsa Actualizar para consultar esta carpeta.";
            }

            FilterCommunity();
        });
        CommunityChoose.Focus(FocusState.Programmatic);
    }

    private void OnCommunityBack(object sender, RoutedEventArgs e)
    {
        if (_cancelCommunity is not null) return;
        CommunityPanel.Visibility = Visibility.Collapsed;
        ManagerPanel.Visibility = Visibility.Visible;
        CommunityButton.Focus(FocusState.Programmatic);
    }

    private void OnCommunityChoose(object sender, RoutedEventArgs e)
    {
        if (FolderDialog.Pick(OwnerWindow(), "Carpeta de paquetes de la comunidad", null) is { } folder)
            UiTask.Run(ScanCommunityAsync(folder, remember: true));
    }

    private void OnCommunityReload(object sender, RoutedEventArgs e)
    {
        if (_communityFolder is { } folder) UiTask.Run(ScanCommunityAsync(folder, remember: false));
    }

    internal Task ScanCommunityAsync(string folder, bool remember) =>
        RunCommunityAsync("Leyendo paquetes y comprobando su contenido…", async (catalog, token) =>
        {
            CommunityScan scan = await Task.Run(() => catalog.Scan(folder, token), token);
            token.ThrowIfCancellationRequested();
            if (remember && _services?.Settings.ReadOnly == false) await Task.Run(() => catalog.Remember(folder), token);
            _communityScan = scan;
            _communityFolder = folder;
            if (remember) CommunityQuery.Text = "";
            CommunityStatus.Text = scan.Problems.Count > 0 ? $"Avisos · {scan.Problems.Count}. Revisa los archivos omitidos."
                : scan.Packages.Count == 0 ? "No hay archivos .paquete en el primer nivel de esta carpeta."
                : "Carpeta consultada. Pulsa Actualizar para volver a leerla.";
            FilterCommunity();
        });

    private void OnCommunityForget(object sender, RoutedEventArgs e) => UiTask.Run(RunCommunityAsync("Quitando la carpeta…", async (catalog, token) =>
    {
        if (_services?.Settings.ReadOnly == false) await Task.Run(() => catalog.Remember(null), token);
        _communityScan = null;
        _communityFolder = null;
        CommunityQuery.Text = "";
        CommunityStatus.Text = "Se quitó la carpeta de la vista. Se conservan los paquetes y los complementos instalados.";
        FilterCommunity();
    }));

    private void FilterCommunity()
    {
        if (_services is null) return;
        string? previous = SelectedCommunity?.Sha256;
        string[] words = PluginGuide.Words(CommunityQuery.Text);
        CommunityCard[] rows = [.. (_communityScan?.Packages ?? []).Where(p => p.Matches(words))
            .Select(p => new CommunityCard(p, _services.Packages.Installed))];
        CommunityList.ItemsSource = rows;
        CommunityList.SelectedIndex = rows.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(rows, row => row.Package.Sha256 == previous));
        CommunityCount.Text = _communityScan is null ? "" : $"{rows.Length} de {_communityScan.Packages.Count}";
        CommunityPath.Text = _communityFolder ?? "Sin carpeta seleccionada";
        ToolTipService.SetToolTip(CommunityPath, _communityFolder);
        CommunityProblems.Visibility = _communityScan?.Problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CommunityEmpty.Text = _communityFolder is null
            ? "Elige una carpeta con archivos .paquete. También puedes compartir una plantilla exportada desde la biblioteca."
            : _communityScan is null ? "Pulsa Actualizar para explorar la última carpeta que elegiste."
            : _communityScan.Packages.Count == 0 ? "No hay paquetes disponibles. Copia un .paquete a esta carpeta y pulsa Actualizar."
            : "No hay coincidencias. Prueba con otro nombre, autor o elemento.";
        ShowCommunityDetails();
    }

    private void ShowCommunityDetails()
    {
        CommunityPackage? entry = SelectedCommunity;
        CommunityEmpty.Visibility = entry is null ? Visibility.Visible : Visibility.Collapsed;
        CommunityDetails.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        if (entry is null || _services is null) return;
        PackageManifest manifest = entry.Manifest;
        CommunityState state = entry.State(_services.Packages.Installed);
        CommunityTitle.Text = manifest.Name;
        CommunityAuthor.Text = $"{manifest.Author} · {manifest.License} · v{manifest.Version}";
        CommunityDescription.Text = manifest.Description ?? "";
        CommunityDescription.Visibility = CommunityDescription.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        string apps = string.Join(", ", manifest.Apps.Select(_services.Packages.Catalog.AppName));
        CommunityCompatibility.Text = $"{state.Label} · {apps}";
        CommunityInstall.Content = state.Action + "…";
        CommunityInstall.Visibility = state.Action is null ? Visibility.Collapsed : Visibility.Visible;
        CommunityItems.Header = $"Vista previa · {entry.Samples.Count} elementos";
        CommunityItems.ItemsSource = entry.Samples.Select(sample => sample.Title).ToArray();
        CommunityItems.SelectedIndex = 0;
        string size = entry.Bytes < 1 << 20 ? $"{Math.Max(1, (entry.Bytes + 1023) >> 10)} KiB" : PackageService.FormatSize(entry.Bytes);
        CommunityOrigin.Text = $"{manifest.Id} · {Path.GetFileName(entry.Path)} · {size}\nSHA-256 · {entry.Sha256}";
        CommunityDetails.ChangeView(null, 0, null, true);
        ShowCommunitySample();
    }

    private void ShowCommunitySample()
    {
        int index = CommunityItems.SelectedIndex;
        if (SelectedCommunity is not { } entry || index < 0 || index >= entry.Samples.Count) return;
        CommunitySample sample = entry.Samples[index];
        string? license = entry.Manifest.Items[index].License;
        CommunityDetail.Text = sample.Detail + (string.IsNullOrEmpty(license) ? "" : $" · {license}");
        CommunityPreview.Child = CommunityPreviewVisual.Create(sample);
        CommunityPreview.Visibility = CommunityPreview.Child is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCommunityInstall(object sender, RoutedEventArgs e)
    {
        if (SelectedCommunity is not { } entry || _services is not { } services ||
            entry.State(services.Packages.Installed).Action is not { } action) return;
        UiTask.Run(RunCommunityAsync("Revisa el paquete…", async (_, token) =>
        {
            if (!await ConfirmCommunityAsync(entry, action, "El autor y la licencia son datos declarados por quien preparó el paquete. Confirma que conoces su procedencia."))
            {
                CommunityStatus.Text = "Se canceló la instalación.";
                return;
            }

            CommunityStatus.Text = "Comprobando SHA-256 e instalando el contenido…";
            InstallResult result = await services.Packages.InstallCommunityAsync(entry, token);
            CommunityStatus.Text = $"«{result.Package.Manifest.Name}» instalado. Puedes retirarlo en el gestor.";
        }));
    }

    private void OnCommunityShare(object sender, RoutedEventArgs e)
    {
        if (_services is not { } services) return;
        IReadOnlyList<string> files = FileDialogs.Open(OwnerWindow(), "Elegir un paquete de contenido para compartir", false,
            FileDialogFolderPolicy.OpenFolder(services.Settings.Current), PackageFilter);
        if (files.Count == 0) return;
        UiTask.Run(RunCommunityAsync("Comprobando el paquete…", async (catalog, token) =>
        {
            CommunityPackage entry = await Task.Run(() => catalog.Inspect(files[0], token), token);
            token.ThrowIfCancellationRequested();
            if (FolderDialog.Pick(OwnerWindow(), "Carpeta donde dejar la copia", null) is not { } destination
                || !await ConfirmCommunityAsync(entry, "Compartir", $"Comprueba que tienes permiso para distribuirlo. Se guardará una copia sin sobrescribir archivos en\n{destination}"))
            {
                CommunityStatus.Text = "Se canceló la copia.";
                return;
            }

            CommunityStatus.Text = "Validando y copiando el paquete…";
            string path = await Task.Run(() => catalog.Share(entry, destination, token), token);
            CommunityStatus.Text = $"Copia guardada en {path}. Para verla en la lista, consulta la carpeta de destino.";
        }));
    }

    private async Task<bool> ConfirmCommunityAsync(CommunityPackage entry, string action, string note)
    {
        if (XamlRoot is null) return false;
        PackageManifest m = entry.Manifest;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"{action} «{m.Name}»",
            Content = new TextBlock
            {
                Text = $"{m.Author} · {m.License} · v{m.Version}\n{m.Id} · {m.Items.Count} elementos\n\n{note}\n\nSHA-256 · {entry.Sha256}",
                TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
            },
            PrimaryButtonText = action,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
        };
        return await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    private void OnCommunityProblems(object sender, RoutedEventArgs e)
    {
        if (_communityScan is not { } scan || XamlRoot is null) return;
        UiTask.Run(DialogGate.ShowAsync(new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Avisos de la comunidad", CloseButtonText = "Cerrar",
            Content = new ScrollViewer
            {
                MaxHeight = Math.Clamp(XamlRoot.Size.Height - 220, 100, 450),
                Content = new TextBlock { Text = string.Join("\n\n", scan.Problems), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            },
        }));
    }

    // Unloaded puede llegar tras reabrir la misma vista y cancelar la consulta nueva.
    // La ventana avisa en el momento en que retira la página del gestor.
    internal void CancelCommunity() => _cancelCommunity?.Invoke();

    private void OnCommunityCancel(object sender, RoutedEventArgs e) => CancelCommunity();

    private async Task RunCommunityAsync(string message, Func<CommunityCatalog, CancellationToken, Task> operation)
    {
        if (_services is null || _cancelCommunity is not null) return;
        using var cancellation = new CancellationTokenSource();
        _cancelCommunity = cancellation.Cancel;
        SetCommunityBusy(true);
        CommunityStatus.Text = message;
        try
        {
            await operation(new CommunityCatalog(_services.Packages), cancellation.Token);
            if (CommunityStatus.Text == message) CommunityStatus.Text = "";
        }
        catch (OperationCanceledException)
        {
            CommunityStatus.Text = "Operación cancelada.";
        }
        catch (Exception ex)
        {
            CommunityStatus.Text = SafeText.Truncate(SafeText.Clean(ex.Message), 300);
        }
        finally
        {
            _cancelCommunity = null;
            SetCommunityBusy(false);
        }
    }

    private void SetCommunityBusy(bool busy)
    {
        CommunityChoose.IsEnabled = CommunityShare.IsEnabled = CommunityBack.IsEnabled = CommunityInstall.IsEnabled = !busy;
        CommunityQuery.IsEnabled = !busy && _communityScan?.Packages.Count > 0;
        CommunityReload.IsEnabled = CommunityForget.IsEnabled = !busy && _communityFolder is not null;
        CommunityCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
}
