using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Shell;
using Rodaje.App.Views.Inspector;
using Rodaje.Core.Model;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Rodaje.App.Views.Library;

/// <summary>
/// Carpetas, búsqueda, filtro por tipo, favoritos y la lista con datos de la biblioteca de medios. Las reglas están en
/// Logic/ (sin WinUI, con pruebas); aquí solo se conectan con la vista y se guardan por proyecto.
/// </summary>
// CA1001: como en LibraryView.xaml.cs, la vista vive lo mismo que la ventana.
#pragma warning disable CA1001
internal sealed partial class LibraryView
#pragma warning restore CA1001
{
    private const string RootName = "Material en bruto";

    /// <summary>
    /// Códecs ya leídos por ruta (y fecha y tamaño del archivo), para no volver a abrirlo al cambiar de carpeta o de
    /// proyecto; un archivo que cambió se vuelve a leer, también si antes había fallado.
    /// </summary>
    private static readonly MediaCodecCache CodecCache = new();


    /// <summary>Proyecto (la instancia) cuya organización está cargada; cambia solo al abrir o crear otro.</summary>
    private Project? _organizationProject;

    /// <summary>Clave de <see cref="LibraryOrganizationStore"/> con la que se guarda la organización cargada.</summary>
    private string? _organizationKey;

    /// <summary>La última escritura de la organización en curso; las siguientes van detrás, en orden.</summary>
    private Task _organizationWrite = Task.CompletedTask;

    /// <summary>
    /// Lee las carpetas y favoritos del proyecto la primera vez que se ve (o si cambió de proyecto). No se poda: los
    /// medios que el proyecto ya no tiene se quedan en el archivo y la vista solo muestra los que existen (deshacer un
    /// «Quitar del proyecto» los devuelve a su carpeta).
    /// </summary>
    private void LoadOrganization(Project project)
    {
        if (ReferenceEquals(project, _organizationProject))
        {
            FollowProjectFile();
            return;
        }

        _organizationProject = project;
        _organizationKey = LibraryOrganizationStore.KeyFor(project.Id, _services?.Session.FilePath);
        _organization = _organizationStore.Load(_organizationKey, fallbackKey: project.Id);
        _savedRevision = _organization.Revision;
        _folderId = null;
        _collectionId = null;
        _allFolders = false;
        _subclipItems.Clear();
    }

    /// <summary>
    /// Al guardar por primera vez o con «Guardar como», la organización sigue al archivo nuevo; la del archivo anterior
    /// queda como estaba (es la de ese otro <c>.rodaje</c>).
    /// </summary>
    private void FollowProjectFile()
    {
        if (_services is null || !ReferenceEquals(_services.Session.Project, _organizationProject) || _organizationProject is null)
        {
            return;
        }

        string key = LibraryOrganizationStore.KeyFor(_organizationProject.Id, _services.Session.FilePath);
        if (key == _organizationKey)
        {
            return;
        }

        _organizationKey = key;
        _savedRevision = -1;
        SaveOrganization();
    }

    /// <summary>
    /// Toma una foto de la organización aquí (en el hilo de la interfaz, que es el que la cambia) y la escribe en segundo
    /// plano, una escritura tras otra: vaciar al disco con <c>Flush(true)</c> podía trabar la interfaz.
    /// </summary>
    private void SaveOrganization()
    {
        if (_organizationKey is null || _organization.Revision == _savedRevision)
        {
            return;
        }

        // También el archivo por id: es la plantilla de la que parte una copia del .rodaje hecha más tarde.
        IReadOnlyList<LibrarySaveRequest> requests = _organizationStore.PrepareWithTemplate(_organizationKey, _organizationProject?.Id, _organization);
        _savedRevision = _organization.Revision;
        if (requests.Count == 0)
        {
            return;
        }

        LibraryOrganization organization = _organization;
        DispatcherQueue? dispatcher = _dispatcher;
        _organizationWrite = _organizationWrite.ContinueWith(
            _ =>
            {
                try
                {
                    foreach (LibrarySaveRequest request in requests)
                    {
                        _organizationStore.Write(request);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    dispatcher?.RunLater(() =>
                    {
                        if (ReferenceEquals(organization, _organization))
                        {
                            // Que el próximo cambio vuelva a intentarlo.
                            _savedRevision = -1;
                        }

                        _services?.Session.Notify(NotificationSeverity.Warning, "No se pudieron guardar las carpetas de la biblioteca", ex.Message);
                    });
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    /// <summary>Muestra los medios y carpetas que corresponden a la carpeta abierta, la búsqueda, el tipo y los favoritos.</summary>
    private void ApplyFilter()
    {
        if (_services is null)
        {
            return;
        }

        Project project = _services.Session.Project;
        if (_organization.FindFolder(_folderId) is null)
        {
            _folderId = null;
        }

        LibraryQuery query = Query();
        Sync(Media, VisibleItems(project, query));

        IReadOnlyList<LibraryFolder> visible = LibraryFilter.Folders(_organization, query);
        IReadOnlyDictionary<string, string> summaries = LibraryFilter.FolderSummaries(project.Media, _organization, visible);
        List<FolderItem> folders = [.. visible.Select(f => new FolderItem(f, summaries[f.Id]))];
        bool sameFolders = Folders.Count == folders.Count
            && Folders.Zip(folders).All(p => p.First.Id == p.Second.Id && p.First.Name == p.Second.Name && p.First.Summary == p.Second.Summary);
        if (!sameFolders)
        {
            Folders.Clear();
            foreach (FolderItem folder in folders)
            {
                Folders.Add(folder);
            }
        }

        UpdateFolderPath(query);
        UpdateVisibility();
        ScheduleCoverScan();
        StartCodecScan();
    }

    /// <summary>Si la carpeta abierta tiene algún medio sin mirar el tipo (para explicar por qué no se ve nada).</summary>
    private bool FolderHasMedia() =>
        _services is not null && LibraryFilter.Apply(_services.Session.Project.Media, _organization, Query() with { Kind = LibraryKind.All }).Count > 0;

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void OnFavoritesToggleClick(object sender, RoutedEventArgs e) => ApplyFilter();

    private void OnDetailsToggleClick(object sender, RoutedEventArgs e)
    {
        if (_services is { } services)
        {
            services.Settings.Current.LibraryDetails = DetailsToggle.IsChecked == true;
            services.Settings.Save();
        }

        ApplyFilter();
    }

    internal void ApplyViewSettings()
    {
        DetailsToggle.IsChecked = _services?.Settings.Current.LibraryDetails == true;
        ApplyFilter();
    }

    private void OpenFolder(string? folderId)
    {
        _folderId = _organization.FindFolder(folderId)?.Id;
        ApplyFilter();
    }

    private void OnFolderClick(object sender, ItemClickEventArgs e)
    {
        // Abrir rehace las carpetas de esta cuadrícula: después de su ItemClick (tarea 91).
        if (e.ClickedItem is FolderItem folder)
        {
            DispatcherQueue.RunAfterEvent(() => OpenFolder(folder.Id));
        }
    }

    private void OnUpClick(object sender, RoutedEventArgs e) => OpenFolder(_organization.FindFolder(_folderId)?.ParentId);

    private void OnFolderKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.F2 && KeyboardShortcutHost.CurrentModifiers() == KeyModifiers.None
            && FolderUnder(e.OriginalSource) is { } folder)
        {
            e.Handled = true;
            DispatcherQueue.RunAfterEvent(() => UiTask.Run(RenameFolderAsync(folder.Id)));
        }
    }

    private void OnNewFolderClick(object sender, RoutedEventArgs e) => UiTask.Run(CreateFolderAsync([]));

    private async Task CreateFolderAsync(List<string> mediaIds)
    {
        LibraryOrganization organization = _organization;
        string? parentId = Query().IsGlobal ? null : _folderId;
        string parent = organization.FindFolder(parentId)?.Name ?? RootName;
        string? name = await AskNameAsync(mediaIds.Count == 0 ? "Nueva carpeta" : "Mover a una carpeta nueva", $"Nombre en «{parent}»", LibraryOrganization.DefaultFolderName, "Crear");
        if (name is null || !ReferenceEquals(organization, _organization)
            || (parentId is not null && organization.FindFolder(parentId) is null))
        {
            return;
        }

        LibraryFolder folder = organization.CreateFolder(parentId, name);
        organization.MoveMedia(mediaIds, folder.Id);
        SaveOrganization();
        ShowFolder(parentId);
        DispatcherQueue.RunAfterEvent(() =>
        {
            if (Folders.FirstOrDefault(f => f.Id == folder.Id) is { } item)
            {
                FolderGrid.ScrollIntoView(item);
            }
        });
    }

    private void OnFolderContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.OriginalSource is not FrameworkElement element || FolderUnder(element) is not { } item
            || _organization.FindFolder(item.Id) is not { } folder)
        {
            return;
        }

        args.Handled = true;
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("Abrir", "", (_, _) => OpenFolder(item.Id)));
        AddFolderActions(menu, folder);
        if (args.TryGetPosition(element, out Point point))
        {
            menu.ShowAt(element, new FlyoutShowOptions { Position = point });
        }
        else
        {
            menu.ShowAt(element);
        }
    }

    private async Task DeleteFolderAsync(string folderId)
    {
        if (_services is null || _organization.FindFolder(folderId) is not { } folder)
        {
            return;
        }

        LibraryOrganization organization = _organization;
        string? notice = LibraryFilter.DeleteFolderNotice(_services.Session.Project.Media, organization, folderId);
        if (notice is not null && !await ConfirmOrganizationDeleteAsync($"Eliminar «{folder.Name}»", notice))
        {
            return;
        }

        if (ReferenceEquals(organization, _organization) && _organization.FindFolder(folderId) is not null && _organization.DeleteFolder(folderId))
        {
            if (_folderId == folderId)
            {
                _folderId = folder.ParentId;
            }

            SaveOrganization();
            ApplyFilter();
        }
    }

    private async Task<bool> ConfirmOrganizationDeleteAsync(string title, string content)
    {
        if (XamlRoot is null || DialogGate.IsOpen)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = title, Content = content,
            PrimaryButtonText = "Eliminar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Close,
        };
        return await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>Pide el nombre nuevo; el diálogo no se cierra con un nombre vacío o repetido y dice por qué.</summary>
    private async Task RenameFolderAsync(string folderId)
    {
        if (_organization.FindFolder(folderId) is not { } folder)
        {
            return;
        }

        LibraryOrganization organization = _organization;
        string? name = await AskNameAsync("Renombrar carpeta", "Nombre", folder.Name, "Guardar", text => organization.NameProblem(folderId, text));
        if (name is not null && ReferenceEquals(organization, _organization))
        {
            ApplyFolderChange(organization.Rename(folderId, name));
        }
    }

    private async Task<string?> AskNameAsync(string title, string label, string initial, string accept, Func<string, string?>? validate = null)
    {
        if (DialogGate.IsOpen || XamlRoot is null)
        {
            return null;
        }

        var box = new TextBox { Header = label, MaxLength = LibraryOrganization.MaxNameLength, Text = LibraryOrganization.Clean(initial), MinWidth = 280 };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(box);
        content.Children.Add(problem);
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = content,
            PrimaryButtonText = accept,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            string clean = LibraryOrganization.Clean(box.Text);
            if ((clean.Length == 0 ? "Escribe un nombre." : validate?.Invoke(clean)) is { } message)
            {
                problem.Text = message;
                problem.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };
        return await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary ? LibraryOrganization.Clean(box.Text) : null;
    }

    private static FolderItem? FolderUnder(object? source) => source switch
    {
        SelectorItem { Content: FolderItem content } => content,
        FrameworkElement { DataContext: FolderItem context } => context,
        _ => null,
    };

    /// <summary>Lo arrastrado son medios de esta biblioteca (no archivos ni elementos).</summary>
    private bool IsMediaDrag(DragEventArgs e) => _dragMediaIds.Length > 0 && e.DataView.Contains(MediaDragFormat);

    private void OnFolderDragOver(object sender, DragEventArgs e)
    {
        if (IsMediaDrag(e) && FolderUnder(e.OriginalSource) is { } folder)
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = $"Mover a «{folder.Name}»";
            e.Handled = true;
        }
    }

    private void OnFolderDrop(object sender, DragEventArgs e)
    {
        if (IsMediaDrag(e) && FolderUnder(e.OriginalSource) is { } folder)
        {
            e.Handled = true;
            MoveMedia(_dragMediaIds, folder.Id);
        }
    }

    private void OnUpDragOver(object sender, DragEventArgs e)
    {
        if (IsMediaDrag(e) && _folderId is not null)
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = $"Mover a «{_organization.FindFolder(_organization.FindFolder(_folderId)?.ParentId)?.Name ?? RootName}»";
            e.Handled = true;
        }
    }

    private void OnUpDrop(object sender, DragEventArgs e)
    {
        if (IsMediaDrag(e) && _folderId is not null)
        {
            e.Handled = true;
            MoveMedia(_dragMediaIds, _organization.FindFolder(_folderId)?.ParentId);
        }
    }

    private void MoveMedia(IReadOnlyList<string> mediaIds, string? folderId)
    {
        _dragMediaIds = [];
        if (_organization.MoveMedia(mediaIds, folderId) > 0)
        {
            SaveOrganization();
            ApplyFilter();
        }
    }

    /// <summary>«Mover a»: la raíz, cada carpeta (sangrada según su profundidad) y una carpeta nueva.</summary>
    private void FillMoveMenu()
    {
        _moveItem.Items.Clear();
        List<string> ids = TargetIds();
        MenuFlyoutItem root = MenuItem(RootName, "", (_, _) => MoveTarget(null));
        root.IsEnabled = ids.Any(id => _organization.FolderOf(id) is not null);
        _moveItem.Items.Add(root);
        foreach ((LibraryFolder folder, int depth) in _organization.Tree())
        {
            string id = folder.Id;
            MenuFlyoutItem entry = MenuItem(FolderLabel(folder.Name, depth), "", (_, _) => MoveTarget(id));
            entry.IsEnabled = ids.Any(mediaId => _organization.FolderOf(mediaId) != id);
            _moveItem.Items.Add(entry);
        }

        _moveItem.Items.Add(new MenuFlyoutSeparator());
        _moveItem.Items.Add(MenuItem("Carpeta nueva…", "", (_, _) => UiTask.Run(CreateFolderAsync(TargetIds()))));
    }

    private void MoveTarget(string? folderId)
    {
        MoveMedia(TargetIds(), folderId);
    }

    private void ToggleFavoriteTarget()
    {
        if (_menuTarget is not { } item)
        {
            return;
        }

        bool favorite = !_organization.IsFavorite(item.Id);
        ForTargets(id => _organization.SetFavorite(id, favorite));
    }

    /// <summary>
    /// Con la lista abierta, lee en segundo plano el códec de los medios que se ven y aún no lo tienen (el proyecto no
    /// lo guarda), o que fallaron: esos solo se vuelven a abrir si el archivo cambió. Uno a la vez para no competir con
    /// la vista previa; un filtro nuevo corta la lectura anterior. Un error con un medio solo afecta a ese medio.
    /// </summary>
    private void StartCodecScan()
    {
        if (_dispatcher is not { } dispatcher)
        {
            return;
        }

        // Los que se ven primero; después el resto, para que la fecha, la cámara y el códec se puedan buscar.
        List<MediaItem> pending = [.. Media.Concat(_allMedia).Where(i => !i.IsSubclip && (!i.CodecsKnown || i.CodecsFailed)).Distinct()];
        int scan = Interlocked.Increment(ref _codecScan);
        if (pending.Count == 0)
        {
            return;
        }

        // Con la caché llena, los códecs salen de a miles por segundo: se juntan y la interfaz los aplica por tandas, con
        // un solo aviso pendiente a la vez en vez de uno por medio.
        var read = new System.Collections.Concurrent.ConcurrentQueue<(MediaItem Item, MediaCodecs Codecs)>();
        var apply = new CoalescedDispatch(dispatcher, () =>
        {
            while (read.TryDequeue(out (MediaItem Item, MediaCodecs Codecs) next))
            {
                next.Item.SetCodecs(next.Codecs);
            }

            ScheduleRefilter();
        }, DispatcherQueuePriority.Low);
        UiTask.Run(Task.Run(() =>
        {
            foreach (MediaItem item in pending)
            {
                if (Volatile.Read(ref _codecScan) != scan)
                {
                    return;
                }

                bool failedBefore = item.CodecsKnown && item.CodecsFailed;
                MediaCodecs codecs = CodecCache.ReadAll(item.Path, ReadCodecs);
                if (failedBefore && codecs.Failed)
                {
                    continue;
                }

                read.Enqueue((item, codecs));
                apply.Request();
            }
        }));
    }

    private static MediaCodecs ReadCodecs(string path)
    {
        MediaProbeResult result = new FfmpegMediaProber().Probe(path);
        return new MediaCodecs(result.Info?.Video?.Codec, result.Info?.Audio?.Codec, Failed: false, result.Info?.Tags.Created, result.Info?.Tags.Camera);
    }
}
