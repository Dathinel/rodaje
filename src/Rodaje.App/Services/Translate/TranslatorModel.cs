using Rodaje.App.Services.Modules;
using Rodaje.Packages;
using Rodaje.Packages.Download;

namespace Rodaje.App.Services.Translate;

/// <summary>
/// Si el modelo del traductor está antes de abrir el módulo: los de <c>module.models</c> del <c>paquete.json</c> instalado
/// tienen que estar en la carpeta del módulo con su tamaño exacto, donde los deja «Bajar modelos» en Complementos.
/// </summary>
public static class TranslatorModel
{
    public const string Missing = "Falta el modelo del traductor. Bájalo desde Complementos › Módulos de IA («Bajar modelos»).";

    internal static string BundledInstructions(string version) =>
        $"Para usar Qwen, abre Complementos › Instalar desde archivo, elige modulo-traducir-{version}.paquete de esta versión de Rodaje y pulsa «Bajar modelos».";

    /// <summary>En desarrollo, el propio módulo resuelve la carpeta de modelos del repositorio.</summary>
    public static bool IsMissing(ModuleDescriptor module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (module.Origin == ModuleOrigin.Development) return false;
        var models = ModuleModels.Read(Path.Combine(module.Directory, PackageManifest.FileName));
        return models.Any(m => module.Origin == ModuleOrigin.Bundled
            ? MissingInBundle(module.Directory, m) : !m.IsPresentIn(module.Directory));
    }

    // Mismo orden que ModelFiles.Search del traductor. El almacén por hash no es una ruta
    // que este módulo pueda abrir directamente. Un GGUF incompleto tampoco sirve.
    internal static bool MissingInBundle(string directory, ModuleModel model)
    {
        var local = new FileInfo(model.PathIn(directory));
        if (local.Exists) return local.Length != model.Size;
        string name = Path.GetFileName(model.File);
        foreach (string folder in ExternalFolders(directory))
        {
            var file = new FileInfo(Path.Combine(folder, name));
            if (file.Exists) return file.Length != model.Size;
        }

        return true;
    }

    private static IEnumerable<string> ExternalFolders(string directory)
    {
        if (Environment.GetEnvironmentVariable("RODAJE_MODELOS") is { Length: > 0 } models)
            yield return models;
        if (Environment.GetEnvironmentVariable("RODAJE_ENTORNO") is { Length: > 0 } environment)
            yield return Path.Combine(environment, "modelos");
        for (DirectoryInfo? folder = new(directory); folder is not null; folder = folder.Parent)
        {
            yield return Path.Combine(folder.FullName, ".entorno", "modelos");
            if (folder.Name == "worktrees" && folder.Parent?.Name == ".claude" && folder.Parent.Parent is { } repo)
                yield return Path.Combine(repo.FullName, ".entorno", "modelos");
        }
    }
}
