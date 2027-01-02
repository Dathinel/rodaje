using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services.Settings;
using Rodaje.App.Views.Inspector;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Rodaje.App.Theme;

/// <summary>El tema y el acento elegidos llevados a los pinceles sin reiniciar (D-056).</summary>
internal static partial class ThemeResources
{
    private static readonly Dictionary<SolidColorBrush, Color> Originals = [];
    private static readonly WindowsThemeFollower Follower = new();

    // Vivo mientras dure la app: si se recoge, Windows deja de avisar.
    private static UISettings? _windows;

    private static readonly HashSet<string> Untouched = new(StringComparer.Ordinal)
    {
        "DangerBrush", "DangerTextBrush", "TransparentBrush", "ScrimBrush", "ScrimTextBrush", "ShadeBrush", "SafeZoneFillBrush", "SafeZoneStrokeBrush", "SafeZoneTextBrush", "SafeZoneNoteBrush",
    };

    /// <summary>Se dispara tras aplicar un tema o acento; las vistas que derivan colores (línea de tiempo) los recalculan.</summary>
    public static event EventHandler? ThemeChanged;

    /// <summary>El tema aplicado, ya con el acento propio si lo hay.</summary>
    public static ThemeDefinition Current { get; private set; } = Themes.Graphite;

    /// <summary>Factor del tamaño del texto de la línea de tiempo (<see cref="Personalization.FontFactor"/>).</summary>
    public static double TimelineFontScale { get; set; } = 1;

    /// <summary>El tema de WinUI del aplicado: con fondo claro, los pinceles de fábrica de los controles son los del tema claro.</summary>
    public static ElementTheme RequestedTheme => Themes.IsLight(Current) ? ElementTheme.Light : ElementTheme.Dark;

    /// <summary>Lleva <see cref="RequestedTheme"/> a la raíz de la ventana y a lo abierto encima (diálogos, menús).</summary>
    public static void ApplyRequestedTheme(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.RequestedTheme = RequestedTheme;
        if (root.XamlRoot is { } xamlRoot)
        {
            foreach (Popup popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
            {
                if (popup.Child is FrameworkElement child)
                {
                    child.RequestedTheme = RequestedTheme;
                }
            }
        }
    }

    public static double TimelineSize(string key) => Math.Round(Size(key) * TimelineFontScale, 1);

    /// <summary>Los temas propios de <c>%LOCALAPPDATA%\Rodaje\temas</c>.</summary>
    public static ThemeStore Store { get; } = new(ThemeStore.DefaultFolder);

    /// <summary>Al arrancar: lee los temas propios y aplica el tema, el acento y la fuente de los ajustes. Devuelve los avisos.</summary>
    public static IReadOnlyList<string> ApplyFromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var warnings = new List<string>(Store.Load());
        if (ApplyCurrent(settings) is { } warning)
        {
            warnings.Add(warning);
        }

        return warnings;
    }

    /// <summary>Aplica lo que dicen los ajustes con los temas ya leídos; avisa si el tema elegido no existe.</summary>
    public static string? ApplyCurrent(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _controlDepth = settings.ControlDepth;
        TimelineFontScale = Personalization.FontFactor(settings.TimelineFontSize);
        bool windowsIsLight = settings.Theme == Personalization.FollowWindowsTheme && WindowsIsLight();
        Follower.Applied(settings.Theme, windowsIsLight);
        ThemeDefinition theme = Themes.Resolve(settings.Theme, Store.Own, windowsIsLight, out string? warning);
        ApplyTheme(theme, settings.Accent);
        return warning;
    }

    /// <summary>
    /// «Seguir a Windows» en caliente: cuando Windows cambia de modo claro a oscuro (o al revés) con la app abierta, se vuelve
    /// a aplicar el tema de los ajustes. El aviso llega en otro hilo: pasa por la cola de la interfaz.
    /// </summary>
    public static void FollowWindows(DispatcherQueue dispatcher, Func<AppSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(settings);
        _windows ??= new UISettings();
        _windows.ColorValuesChanged += (_, _) => dispatcher.RunLater(() =>
        {
            AppSettings current = settings();
            if (Follower.ShouldReapply(current.Theme, WindowsIsLight()))
            {
                ApplyCurrent(current);
            }
        });
    }

    /// <summary>Windows está en modo claro (fondo de las apps claro).</summary>
    public static bool WindowsIsLight()
    {
        Color background = new UISettings().GetColorValue(UIColorType.Background);
        return Personalization.Luminance(ToArgb(background)) > 0.5;
    }

    /// <summary>
    /// Lleva el tema a los pinceles de la paleta y a los de los controles de WinUI (ControlColors.xaml) en caliente: cada
    /// gris de los controles se deriva del tema por su nivel (<see cref="ControlTint"/>) y la familia del naranja de
    /// fábrica toma el acento. Con el contraste alto de Windows no se toca ningún color (mandan los del sistema), pero se
    /// avisa igual del cambio: el tamaño del texto de la línea de tiempo viaja por el mismo evento.
    /// </summary>
    public static void ApplyTheme(ThemeDefinition theme, uint? accent)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (IsHighContrast)
        {
            RefreshDepth();
            ThemeChanged?.Invoke(null, EventArgs.Empty);
            return;
        }

        if (accent is { } wanted)
        {
            theme = Themes.WithAccent(theme, Themes.FitAccent(theme, wanted).Accent);
        }

        Current = theme;
        bool light = Themes.IsLight(theme);
        uint accentColor = theme.Color("AccentBrush");
        uint hover = light ? Personalization.Darken(accentColor, 0.12) : Personalization.Lighten(accentColor, 0.18);
        uint pressed = light ? Personalization.Darken(accentColor, 0.25) : Personalization.Darken(accentColor, 0.13);
        var handled = new HashSet<string>(Themes.Slots.Select(s => s.Key), StringComparer.Ordinal);
        foreach (string key in handled)
        {
            SetBrush(key, theme.Color(key));
        }

        SetBrush("AccentHoverBrush", hover);
        SetBrush("AccentPressedBrush", pressed);
        handled.UnionWith(["AccentHoverBrush", "AccentPressedBrush"]);
        handled.UnionWith(Untouched);
        var all = AllBrushes(Application.Current.Resources, own: false, stockLight: false).Where(b => !handled.Contains(b.Key)).ToList();
        // Por pincel y no por clave: en WinUI AccentButtonBackground es el mismo pincel que AccentFillColorDefaultBrush.
        var fixedColors = new Dictionary<SolidColorBrush, uint>();
        foreach ((string key, SolidColorBrush brush, _, _) in all)
        {
            if (FixedColor(key, theme, light, hover, pressed) is { } color)
            {
                fixedColors[brush] = color;
            }
        }

        foreach ((_, SolidColorBrush brush, bool own, bool stockLight) in all)
        {
            if (!Originals.TryGetValue(brush, out Color original))
            {
                original = brush.Color;
                Originals[brush] = original;
            }

            uint o = ToArgb(original);
            // Los propios (ControlColors.xaml) se derivan del tema por niveles. De los de fábrica de WinUI, en un tema claro
            // se invierten los grises opacos pensados para oscuro; los de su tema claro ya son claros.
            uint mapped = fixedColors.TryGetValue(brush, out uint fixedColor) ? fixedColor : AccentFamily(o, accentColor, hover, pressed)
                ?? (own ? ControlTint.Derive(o, theme) : null)
                ?? (light && !stockLight && Personalization.Alpha(o) == 0xFF && Personalization.IsAchromatic(o) ? Personalization.Invert(o) : o);
            Color color = ToColor(mapped);
            if (brush.Color != color)
            {
                brush.Color = color;
            }
        }

        RefreshDepth();
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static uint ToArgb(Color color) => Personalization.FromArgb(color.A, color.R, color.G, color.B);

    public static Color ToColor(uint argb) =>
        Windows.UI.Color.FromArgb(Personalization.Alpha(argb), Personalization.Red(argb), Personalization.Green(argb), Personalization.Blue(argb));

    /// <summary>El naranja de fábrica y sus variantes (al pasar, pulsado), con cualquier alfa, pasan al acento elegido.</summary>
    private static uint? AccentFamily(uint original, uint accent, uint hover, uint pressed)
    {
        uint rgb = original & 0x00FFFFFF;
        uint? target = rgb switch
        {
            0xE8833A => accent,
            0xEE9A5C => hover,
            0xC96D29 => pressed,
            _ => null,
        };
        return target is { } t ? Personalization.WithAlpha(t, Personalization.Alpha(original)) : null;
    }

    /// <summary>El fondo de página siempre; en un tema claro, el botón de acento de WinUI con el acento y su texto (AA, <see cref="Themes.WithAccent"/>), las pestañas y los avisos.</summary>
    private static uint? FixedColor(string key, ThemeDefinition theme, bool light, uint hover, uint pressed) => key switch
    {
        "ApplicationPageBackgroundThemeBrush" => theme.Color("BackgroundBrush"),
        "AccentButtonBackground" when light => theme.Color("AccentBrush"),
        "AccentButtonBackgroundPointerOver" when light => hover,
        "AccentButtonBackgroundPressed" when light => pressed,
        "AccentButtonForeground" or "AccentButtonForegroundPointerOver" or "AccentButtonForegroundPressed" when light => theme.Color("AccentForegroundBrush"),
        // TabViewItem toma estas del tema de la aplicación (oscuro) aunque el suyo sea claro.
        "TabViewItemHeaderForeground" when light => theme.Color("TextMutedBrush"),
        "TabViewItemHeaderForegroundSelected" or "TabViewItemHeaderForegroundPointerOver" or "TabViewItemHeaderForegroundPressed" when light => theme.Color("TextBrush"),
        "TabViewItemHeaderBackgroundSelected" when light => theme.Color("PanelBrush"),
        // Lo mismo con los fondos de color de InfoBar y el ámbar de las advertencias: los del tema claro de WinUI.
        "InfoBarSuccessSeverityBackgroundBrush" when light => 0xFFDFF6DD,
        "InfoBarWarningSeverityBackgroundBrush" when light => 0xFFFFF4CE,
        "InfoBarErrorSeverityBackgroundBrush" when light => 0xFFFDE7E9,
        "SystemFillColorCautionBrush" when light => 0xFF9D5D00,
        _ => null,
    };

    private static bool IsOwn(ResourceDictionary dictionary) =>
        dictionary.Source is { } source && source.AbsolutePath.StartsWith("/Theme/", StringComparison.OrdinalIgnoreCase);

    private static void SetBrush(string key, uint argb)
    {
        if (Application.Current.Resources[key] is SolidColorBrush brush)
        {
            Color color = ToColor(argb);
            if (brush.Color != color)
            {
                brush.Color = color;
            }
        }
    }

    /// <summary>
    /// Los pinceles con su clave; <c>Own</c> marca los de los diccionarios de <c>Theme\</c> (ControlColors.xaml y la paleta) y
    /// <c>StockLight</c> los del tema claro de fábrica de WinUI.
    /// </summary>
    private static IEnumerable<(string Key, SolidColorBrush Brush, bool Own, bool StockLight)> AllBrushes(ResourceDictionary dictionary, bool own, bool stockLight)
    {
        own |= IsOwn(dictionary);
        foreach (KeyValuePair<object, object> entry in dictionary)
        {
            if (entry.Key is not string key) continue;
            if (entry.Value is SolidColorBrush brush)
            {
                yield return (key, brush, own, stockLight);
            }
            else if (own && entry.Value is LinearGradientBrush surface && surface.GradientStops.Count == 2)
            {
                RegisterDepth(key, surface);
            }
        }

        foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
        {
            foreach (var pair in AllBrushes(merged, own, stockLight))
            {
                yield return pair;
            }
        }

        foreach (KeyValuePair<object, object> entry in dictionary.ThemeDictionaries)
        {
            if (entry.Value is ResourceDictionary themed)
            {
                foreach (var pair in AllBrushes(themed, own, stockLight || ("Light".Equals(entry.Key) && !IsOwn(themed))))
                {
                    yield return pair;
                }
            }
        }
    }
}
