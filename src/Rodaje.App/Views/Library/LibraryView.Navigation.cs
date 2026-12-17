using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Shell;
using Rodaje.App.Views.Inspector;

namespace Rodaje.App.Views.Library;

/// <summary>Navegación del material en bruto, compartida por la biblioteca y el buscador de la ventana.</summary>
internal sealed partial class LibraryView
{
    private bool _allFolders;

    internal LibraryOrganization Organization => _organization;

    /// <summary>Prueba de ventana con fichas efímeras. No altera la organización del proyecto que se abrió.</summary>
    internal async Task PreviewForSelfTestAsync(LibraryOrganization preview, Func<Task> run)
    {
        LibraryOrganization previous = _organization;
        string? folderId = _folderId;
        bool markers = _markersOpen;
        bool transcript = _transcriptOpen;
        _organization = preview;
        try
        {
            RefreshMarks();
            ShowFolder(null);
            await run();
        }
        finally
        {
            _organization = previous;
            _subclipItems.Clear();
            RefreshMarks();
            ShowFolder(folderId);
            if (markers) ShowMarkers();
            else if (transcript) ShowTranscript();
        }
    }

    internal bool ShowFolder(string? folderId)
    {
        if (folderId is not null && _organization.FindFolder(folderId) is null)
        {
            return false;
        }

        _folderId = folderId;
        MediaTab.IsChecked = true;
        ClearLibraryFilters();
        return true;
    }

    internal bool ShowCollection(string collectionId)
    {
        if (_organization.FindCollection(collectionId) is null)
        {
            return false;
        }

        MediaTab.IsChecked = true;
        ClearLibraryFilters(collectionId);
        return true;
    }

    internal bool ShowMedia(string mediaId) => RevealItem(mediaId, null);

    internal bool ShowSubclip(string subclipId) =>
        _organization.FindSubclip(subclipId) is { } subclip && RevealItem(subclip.MediaId, subclip.Id);

    private bool RevealItem(string mediaId, string? subclipId)
    {
        if (!_itemsById.ContainsKey(mediaId) || !ShowFolder(_organization.FolderOf(mediaId))
            || Media.FirstOrDefault(i => i.Id == mediaId && i.Subclip?.Id == subclipId) is not { } item)
        {
            return false;
        }

        ListViewBase view = DetailsToggle.IsChecked == true ? MediaList : MediaGrid;
        view.SelectedItems.Clear();
        view.SelectedItem = item;
        DispatcherQueue.RunAfterEvent(() =>
        {
            if (view.SelectedItem == item)
            {
                view.ScrollIntoView(item);
            }
        });
        return true;
    }

    private void OnMediaPanelSizeChanged(object sender, SizeChangedEventArgs e) => LimitFolderHeight();

    // En paneles pequeños varias filas de carpetas podían dejar al material sin espacio para desplazarse.
    private void LimitFolderHeight()
    {
        if (MediaPanel.ActualHeight > 0)
        {
            double available = MediaPanel.ActualHeight;
            FolderGrid.MaxHeight = Math.Max(58, Media.Count == 0 ? available - 80 : available * 0.28);
        }
    }

    private void UpdateFolderPath(LibraryQuery query)
    {
        string name = query.IsGlobal
            ? _organization.FindCollection(_collectionId)?.Name ?? "Todos los medios"
            : _organization.FindFolder(_folderId)?.Name ?? RootName;
        FolderPathText.Text = $"{name} · {Media.Count + Folders.Count}";
        string path = query.IsGlobal ? name : string.Join(" › ", _organization.PathTo(_folderId).Select(f => f.Name).Prepend(RootName));
        ToolTipService.SetToolTip(FolderNavigator, $"{path}\nVer carpetas y colecciones");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(FolderNavigator, $"Material en bruto, carpetas y colecciones. {path}");
    }

    private static string FolderLabel(string name, int depth) => new string(' ', Math.Min(12, depth) * 2) + name;

    private MenuFlyout NavigationFlyout()
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(MenuItem("Todos los medios", "\uE8A9", (_, _) => ClearLibraryFilters(allFolders: true)));
            menu.Items.Add(MenuItem(RootName, "\uE80F", (_, _) => ShowFolder(null)));
            foreach ((LibraryFolder folder, int depth) in _organization.Tree())
            {
                menu.Items.Add(MenuItem(FolderLabel(folder.Name, depth + 1), "\uE8B7", (_, _) => ShowFolder(folder.Id)));
            }

            if (_organization.Collections.Count > 0)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                foreach (SmartBin bin in _organization.Collections)
                {
                    MenuFlyoutItem entry = MenuItem(bin.Name, "\uE71C", (_, _) => ShowCollection(bin.Id));
                    ToolTipService.SetToolTip(entry, string.Join(bin.MatchAll ? " y " : " o ", bin.Rules.Select(r => r.Describe())));
                    menu.Items.Add(entry);
                }
            }
        };
        return menu;
    }

    private MenuFlyout FolderActionsFlyout()
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(MenuItem("Nueva carpeta…", "\uE8F4", OnNewFolderClick));
            if (!Query().IsGlobal && _organization.FindFolder(_folderId) is { } folder)
            {
                AddFolderActions(menu, folder);
            }

            if (CanSaveCollection())
            {
                menu.Items.Add(MenuItem("Guardar filtros como colección…", "\uE71C", (_, _) => UiTask.Run(SaveCollectionAsync())));
            }

            if (_organization.FindCollection(_collectionId) is { } bin)
            {
                menu.Items.Add(MenuItem("Renombrar colección…", "\uE8AC", (_, _) => UiTask.Run(RenameCollectionAsync(bin.Id))));
                menu.Items.Add(MenuItem("Borrar colección…", "\uE74D", (_, _) => UiTask.Run(DeleteCollectionAsync(bin.Id))));
            }

            if (CanClearFilters())
            {
                menu.Items.Add(MenuItem("Quitar filtros", "\uE711", (_, _) => ClearLibraryFilters()));
            }
        };
        return menu;
    }

    private void AddFolderActions(MenuFlyout menu, LibraryFolder folder)
    {
        string id = folder.Id;
        menu.Items.Add(MenuItem("Renombrar carpeta…", "\uE8AC", (_, _) => UiTask.Run(RenameFolderAsync(id))));
        var move = new MenuFlyoutSubItem { Text = "Mover carpeta a", Icon = new FontIcon { Glyph = "\uE8DE" } };
        if (folder.ParentId is not null)
        {
            move.Items.Add(MenuItem(RootName, "\uE80F", (_, _) => ApplyFolderChange(_organization.MoveFolder(id, null))));
        }

        foreach ((LibraryFolder target, int depth) in _organization.MoveTargets(id))
        {
            move.Items.Add(MenuItem(FolderLabel(target.Name, depth), "\uE8B7", (_, _) => ApplyFolderChange(_organization.MoveFolder(id, target.Id))));
        }

        if (move.Items.Count > 0)
        {
            menu.Items.Add(move);
        }

        IReadOnlyList<LibraryFolder> siblings = _organization.Children(folder.ParentId);
        if (siblings.Count > 1)
        {
            MenuFlyoutItem before = MenuItem("Adelantar carpeta", "\uE74A", (_, _) => ApplyFolderChange(_organization.StepFolder(id, -1)));
            MenuFlyoutItem after = MenuItem("Retrasar carpeta", "\uE74B", (_, _) => ApplyFolderChange(_organization.StepFolder(id, 1)));
            before.IsEnabled = siblings[0].Id != id;
            after.IsEnabled = siblings[^1].Id != id;
            menu.Items.Add(before);
            menu.Items.Add(after);
            if (siblings.Any(f => f.Order > 0))
            {
                menu.Items.Add(MenuItem("Ordenar este nivel por nombre", "\uE8CB", (_, _) => ApplyFolderChange(_organization.SortFoldersByName(folder.ParentId))));
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        MenuFlyoutItem delete = MenuItem("Eliminar carpeta", "\uE74D", (_, _) => UiTask.Run(DeleteFolderAsync(id)));
        ToolTipService.SetToolTip(delete, "Sus medios y carpetas pasan al nivel superior y permanecen en el proyecto.");
        menu.Items.Add(delete);
    }

    private void ApplyFolderChange(bool changed)
    {
        if (changed)
        {
            SaveOrganization();
            ApplyFilter();
        }
    }
}
