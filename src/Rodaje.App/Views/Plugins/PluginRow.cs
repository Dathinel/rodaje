using System.ComponentModel;
using Microsoft.UI.Xaml;
using Rodaje.App.Services.Packages;
using Rodaje.App.Views.Plugins.Logic;
using Rodaje.Packages;

namespace Rodaje.App.Views.Plugins;

/// <summary>
/// Una fila de la página de complementos. Repite el avance de su descarga (que vive en la página) con una suscripción
/// propia que la página suelta al rehacer la lista (<see cref="Dispose"/>): la plantilla se enlaza a la fila, no a la descarga.
/// </summary>
/// <param name="othersOpen">Hay otras instancias de Rodaje abiertas: no se puede desinstalar ni actualizar.</param>
/// <param name="hasUpdate">Hay una versión publicada más nueva que la instalada.</param>
/// <param name="download">La descarga de este complemento (en curso o no).</param>
/// <param name="missingModelBytes">Lo que ocupan los modelos que le faltan a este módulo instalado (0 si ninguno).</param>
internal sealed partial class PluginRow(PluginEntry entry, IPackageDownloader downloader, bool othersOpen, bool hasUpdate, DownloadState download,
    long missingModelBytes = 0) : INotifyPropertyChanged, IDisposable
{
    private readonly RelayedPropertyChanged _notices = new(download, "Download");

    public event PropertyChangedEventHandler? PropertyChanged
    {
        add => _notices.Add(this, value);
        remove => _notices.Remove(value);
    }

    /// <summary>Suelta la suscripción a la descarga; la página lo hace antes de rehacer la lista.</summary>
    public void Dispose() => _notices.Dispose();

    public double DownloadPercent => Download.Percent;

    public string DownloadText => Download.Text;

    public string DownloadDetail => Download.Detail;

    public Visibility DownloadActiveVisibility => Download.ActiveVisibility;

    public Visibility DownloadIdleVisibility => Download.IdleVisibility;

    /// <summary>El módulo está instalado pero le faltan modelos: el botón los baja en vez de reinstalar.</summary>
    public bool NeedsModels { get; } = missingModelBytes > 0 && !hasUpdate;

    public DownloadState Download { get; } = download;

    public PluginEntry Entry { get; } = entry;

    public PluginGuide Guide { get; } = new(entry, hasUpdate, missingModelBytes);

    public Visibility LocationVisibility => Guide.Location.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public Visibility DetailVisibility => Entry.IsInstalled ? Visibility.Visible : Visibility.Collapsed;

    public Visibility RowVisibility { get; private set; } = Visibility.Visible;

    public bool ApplyFilter(PluginFilter filter, string[] words)
    {
        bool show = Guide.Matches(filter, words);
        Visibility next = show ? Visibility.Visible : Visibility.Collapsed;
        if (RowVisibility != next)
        {
            RowVisibility = next;
            _notices.Raise(this, nameof(RowVisibility));
        }
        return show;
    }

    public string Name { get; } = entry.Name;

    public override string ToString() => Name;

    public string Description { get; } = entry.Description;

    public string Glyph { get; } = entry.Kind == PackageKind.Module ? "\uE945" : "\uE7B8";

    public string State { get; } = entry.Installed is not { } installed ? "No instalado"
        : $"{(installed.Origin == PackageOrigin.Bundled ? "Incluido" : "Instalado")} · {installed.Manifest.Version}"
          + (missingModelBytes > 0 ? $" · faltan modelos ({PackageService.FormatSize(missingModelBytes)})" : "")
          + (hasUpdate ? " · actualización disponible" : "");

    public string WorksIn { get; } = "Funciona en: " + string.Join(", ", entry.WorksIn);

    public string Contents { get; } = entry.Installed is { } p
        ? p.Manifest.Module is null ? $"Ver {PluginActions.Describe(p.Manifest)}" : "Ver funciones"
        : "";

    public Uri? Repository { get; } = entry.Repository;

    public string RepositoryText { get; } = entry.Repository is { } uri ? uri.Host + uri.AbsolutePath : "";

    public Visibility RepositoryVisibility { get; } = entry.Repository is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility InstallVisibility { get; } =
        (entry.Catalog is not null && (!entry.IsInstalled || hasUpdate)) || missingModelBytes > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string InstallText { get; } = entry.IsBundledTranslator && missingModelBytes > 0 ? "Instalar desde archivo…"
        : hasUpdate ? "Actualizar" : missingModelBytes > 0 ? "Bajar modelos" : "Instalar";

    private readonly bool _canDownloadAlone = missingModelBytes > 0 && !hasUpdate || downloader.IsAvailable;

    private readonly bool _canDownloadWithOthers = missingModelBytes > 0 && !hasUpdate || downloader.IsAvailable && !hasUpdate;

    /// <summary>Actualizar reemplaza archivos que otra instancia puede tener abiertos: espera a que se cierre.</summary>
    public bool CanDownload => CanUninstallNow ? _canDownloadAlone : _canDownloadWithOthers;

    public string InstallTooltip { get; } = entry.IsBundledTranslator && missingModelBytes > 0
        ? $"Instalar modulo-traducir-{entry.InstalledVersion}.paquete en tu perfil para poder bajar Qwen"
        : missingModelBytes > 0 && !hasUpdate ? "Descargar sus modelos (Hugging Face o las releases del proyecto), comprobar su hash y dejarlos en la carpeta del módulo"
        : !downloader.IsAvailable ? downloader.UnavailableReason ?? ""
        : hasUpdate ? "Descargar la versión nueva desde GitHub, comprobar su firma y su hash, y reemplazar la instalada"
        : "Descargar desde GitHub, comprobar su firma y su hash, e instalar";

    public Visibility UninstallVisibility { get; } = entry.CanUninstall ? Visibility.Visible : Visibility.Collapsed;

    public bool CanUninstallNow { get; private set; } = !othersOpen;

    /// <summary>Actualiza el permiso al abrirse o cerrarse otra instancia sin reemplazar la fila.</summary>
    public void UpdateCanUninstallNow(bool canUninstallNow)
    {
        if (CanUninstallNow == canUninstallNow)
        {
            return;
        }

        CanUninstallNow = canUninstallNow;
        _notices.Raise(this, nameof(CanUninstallNow));
        _notices.Raise(this, nameof(CanDownload));
    }

    public double StateOpacity { get; } = entry.IsInstalled ? 1 : 0.6;
}

/// <summary>Un paquete que no se pudo cargar.</summary>
internal sealed partial class ProblemRow(PackageProblem problem)
{
    public string Folder { get; } = problem.Directory;

    public string Message { get; } = problem.Message;

    public override string ToString() => $"{Folder}: {Message}";
}
