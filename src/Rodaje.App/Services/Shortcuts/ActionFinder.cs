namespace Rodaje.App.Services.Shortcuts;

/// <summary>Busca en el registro actual, de modo que el buscador, los menús y el teclado compartan las mismas acciones.</summary>
public sealed class ActionFinder
{
    private readonly ShortcutRegistry _registry;
    private readonly IKeyboardLayout? _layout;
    private Entry[]? _index;

    private sealed record Entry(ShortcutAction Action, string Label, string Text, string Terms, IReadOnlyList<KeyChord> Keys);

    /// <summary>Una instancia por diálogo. Las teclas no cambian mientras está abierto.</summary>
    public ActionFinder(ShortcutRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _layout = KeyNames.DisplayLayout;
    }

    private static readonly string[] Suggestions =
    [
        ActionIds.Import, ActionIds.Split, ActionIds.AddMarker, ActionIds.ShowMixer,
        ActionIds.Export, ActionIds.ShowShortcuts, ActionIds.ShowPreferences,
    ];

    public static IReadOnlyList<ShortcutAction> Find(ShortcutRegistry registry, string? query, IReadOnlyList<string> recent) =>
        new ActionFinder(registry).Find(query, recent, []);

    public IReadOnlyList<ShortcutAction> Find(string? query, IReadOnlyList<string> recent, IReadOnlyList<string> pinned)
    {
        ArgumentNullException.ThrowIfNull(recent);
        ArgumentNullException.ThrowIfNull(pinned);
        string text = KeyNames.Fold((query ?? "").Trim());
        if (text.Length == 0)
        {
            return [.. pinned.Concat(recent).Concat(Suggestions).Distinct(StringComparer.Ordinal)
                .Where(id => id != ShellShortcuts.FindAction).Select(_registry.Find).OfType<ShortcutAction>()];
        }

        // Construir el índice solo cuando la persona empieza a escribir. Al teclear se reutilizan
        // la descripción normalizada y los nombres localizados de las teclas de cada acción.
        _index ??= [.. _registry.Actions.Where(a => a.Id != ShellShortcuts.FindAction).Select(IndexAction)];
        var search = new ShortcutSearch(query, _layout);
        if (search.KeysOnly && search.Chord is { } key)
        {
            var exact = _index.Where(e => e.Keys.Contains(key)).Select(e => e.Action).ToArray();
            if (exact.Length > 0) return exact;
        }

        string wholeTerm = $" {text} ";
        return [.. _index.Where(e => (search.Chord is { } chord && e.Keys.Contains(chord)) || search.MatchesText(e.Text))
            .OrderBy(e => Rank(e, text, wholeTerm)).Select(e => e.Action)];
    }

    private Entry IndexAction(ShortcutAction action)
    {
        var keys = _registry.GetKeys(action.Id);
        string text = ShortcutSearch.SearchText(action, keys, _layout);
        string terms = $" {Aliases(action.Id)} ";
        return new Entry(action, KeyNames.Fold(action.Label), text + terms, terms, keys);
    }

    // Vocabulario de montaje habitual en otros editores. Las etiquetas visibles siguen siendo las de Rodaje.
    private static string Aliases(string id) => id switch
    {
        ActionIds.Split => "dividir separar partir split playhead",
        ActionIds.BladeTool => "navaja tijeras razor blade",
        ActionIds.SpeedUp => "acelerar",
        ActionIds.SlowDown => "ralentizar camara lenta slow motion",
        ActionIds.ClipSpeed => "duracion rampas retiming time remapping",
        ActionIds.Reverse => "reversa reproducir al reves reverse",
        ActionIds.FreezeFrame => "imagen fija freeze frame",
        ActionIds.AddText => "titulo rotulo title text",
        ActionIds.ShowMixer => "consola volumen mixer audio",
        ActionIds.ShowPlugins => "plugins extensiones modulos comunidad paquetes",
        ShellShortcuts.Montage => "autoedit shorts reels ia gameplay highlights videoblog montaje automatico",
        ShellShortcuts.DubTrack => "doblaje locucion idiomas audio hablantes",
        ActionIds.ToggleSnapping => "iman magnetismo snapping",
        ActionIds.ZoomToFit => "encajar ver todo zoom fit",
        ActionIds.Import => "agregar archivos importar video import media",
        ActionIds.Export => "render renderizar guardar video export movie",
        ActionIds.GoToTime => "saltar codigo tiempo timecode",
        ActionIds.AddMarker => "poner marca marker",
        ActionIds.ShowShortcuts => "combinaciones teclas shortcuts",
        TimelineShortcuts.MuteTrack => "mute quitar sonido",
        TimelineShortcuts.CreateCompound => "anidar anidado nest compound",
        TimelineShortcuts.CloseGaps => "eliminar espacios vacios quitar huecos entre clips",
        TimelineShortcuts.RenderCache => "prerender previsualizar render cache",
        TimelineShortcuts.FadeInToCursor => "fade in",
        TimelineShortcuts.FadeOutFromCursor => "fade out",
        ShellShortcuts.TranscriptPanel => "transcribir editar por texto transcribe",
        _ => "",
    };

    private static int Rank(Entry entry, string query, string wholeTerm)
    {
        if (entry.Label == query) return 0;
        if (entry.Label.StartsWith(query, StringComparison.Ordinal)) return 1;
        // «Título» debe llevar a Añadir texto antes que a la pista de subtítulos.
        if (entry.Terms.Contains(wholeTerm, StringComparison.Ordinal)) return 2;
        return entry.Label.Contains(query, StringComparison.Ordinal) ? 3 : 4;
    }

    /// <summary>Los perfiles guardan identificadores, nunca etiquetas ni consultas escritas.</summary>
    public static List<string> NormalizePins(IReadOnlyList<string>? ids)
    {
        if (ids is not { Count: > 0 }) return [];
        List<string> result = [];
        foreach (string id in ids)
        {
            if (PinIds.All.Contains(id) && !result.Contains(id)) result.Add(id);
        }

        return result;
    }

    private static class PinIds
    {
        internal static readonly HashSet<string> All = ShortcutCatalog.All.Select(a => a.Id)
            .Where(id => id != ShellShortcuts.FindAction).ToHashSet(StringComparer.Ordinal);
    }

    public static void Remember(List<string> recent, string id)
    {
        ArgumentNullException.ThrowIfNull(recent);
        recent.Remove(id);
        recent.Insert(0, id);
        if (recent.Count > 5) recent.RemoveRange(5, recent.Count - 5);
    }
}
