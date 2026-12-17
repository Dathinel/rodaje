using Rodaje.App.Services.Packages;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Services.Translate;
using Rodaje.Packages;

namespace Rodaje.App.Views.Plugins.Logic;

internal enum PluginFilter { All, Installed, Available, Updates, MissingModels }

/// <summary>Índice de una ficha del catálogo. Se construye al actualizar paquetes, nunca al teclear.</summary>
internal sealed class PluginGuide
{
    private readonly string _index;
    private readonly bool _installed;
    private readonly bool _update;
    private readonly bool _missing;
    public string Location { get; }

    public PluginGuide(PluginEntry entry, bool hasUpdate, long missingBytes)
    {
        _installed = entry.IsInstalled;
        _update = hasUpdate;
        _missing = missingBytes > 0;
        var manifest = entry.Installed?.Manifest;
        (string location, string terms) = entry.Id switch
        {
            "rodaje-filtros" => ("Biblioteca › Filtros", "gradación etalonaje look película color"),
            "rodaje-transiciones" => ("Biblioteca › Transiciones", "pasar de plano crossfade disolver encadenado"),
            "rodaje-titulos" or "plano-lectura" => ("Biblioteca › Texto", "rótulos letras cartelas subtítulos lectura crédito"),
            "rodaje-fuentes" => ("Inspector › Texto › Fuente", "tipografía letras fonts"),
            "rodaje-zonas" or "plano-encuadres" => ("Visor › Zonas seguras", "márgenes encuadre vertical redes recorte"),
            "rodaje-camaras" => ("Biblioteca › Filtros · Inspector › Color y LUT", "normalizar log convertir cámara revelar"),
            "rodaje-sonidos" or "plano-sonidos" => ("Biblioteca › Audio › Sonidos de paquetes", "efecto sonido foley sfx preescucha"),
            "rodaje-preajustes-pro" or "plano-revision" => ("Exportar › Preajustes", "compartir revisión entrega render formato"),
            "rodaje-360" => ("Biblioteca › Filtros", "panorama esfera vr realidad virtual"),
            "modulo-subtitulos" => ("Herramientas › Texto y voz › Subtítulos automáticos", "subtitular transcribir dictado convertir audio en texto captions"),
            "modulo-traducir" => ("Herramientas › Texto y voz › Traducir pista", "traducción traducir subtítulos idiomas glosario montaje automático qwen"),
            "modulo-voz" => ("Herramientas › Texto y voz › Texto a voz", "narrar locución narración doblaje doblar hablantes tts leer"),
            "modulo-audio-ia" => ("Herramientas › Audio › Reducir ruido, quitar silencios o bajar música", "quitar ruido limpiar voz denoise diálogo evitar pausas ducking"),
            "modulo-vision" => ("Herramientas › Imagen › Quitar fondo o reencuadre automático", "recortar persona seguimiento cara rostro retrato vertical"),
            "modulo-raw" => ("Archivo › Importar CinemaDNG", "revelado raw imágenes dng secuencia"),
            "rodaje-codificadores-gpl" => ("Exportar › Avanzado", "compresión codificar h264 h265"),
            _ => ("", ""),
        };
        Location = _missing && entry.IsBundledTranslator
            ? TranslatorModel.BundledInstructions(entry.InstalledVersion!) : location;
        string items = manifest is null ? "" : string.Join(' ', manifest.Items.Select(i => $"{i.Name} {i.Id}"));
        string functions = string.Join(' ', manifest?.Module?.Functions ?? entry.Catalog?.Provides ?? []);
        _index = KeyNames.Fold($"{entry.Id} {entry.Name} {entry.Description} {manifest?.Author} {manifest?.License} {location} {terms} {items} {functions}");
    }

    public static string[] Words(string query) => KeyNames.Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public bool Matches(PluginFilter filter, string[] words)
    {
        bool show = filter switch
        {
            PluginFilter.Installed => _installed,
            PluginFilter.Available => !_installed,
            PluginFilter.Updates => _update,
            PluginFilter.MissingModels => _missing,
            _ => true,
        };
        if (!show) return false;
        foreach (string word in words)
            if (!_index.Contains(word, StringComparison.Ordinal)) return false;
        return true;
    }
}
