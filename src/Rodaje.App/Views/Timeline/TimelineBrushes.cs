using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services.Settings;
using Rodaje.App.Theme;
using Rodaje.Core.Model;
using Windows.UI;

namespace Rodaje.App.Views.Timeline;

/// <summary>Los pinceles del tema que usa la línea de tiempo (Palette.xaml); los derivados se recalculan al cambiar de tema.</summary>
internal sealed class TimelineBrushes
{
    public TimelineBrushes()
    {
        Background = Get("BackgroundBrush");
        Panel = Get("PanelBrush");
        Bar = Get("BarBrush");
        Control = Get("ControlBrush");
        ControlHover = Get("ControlHoverBrush");
        Stroke = Get("StrokeBrush");
        Text = Get("TextBrush");
        TextMuted = Get("TextMutedBrush");
        TextDisabled = Get("TextDisabledBrush");
        Accent = Get("AccentBrush");
        AccentSubtle = Get("AccentSubtleBrush");
        VideoTrack = Get("VideoTrackBrush");
        AudioTrack = Get("AudioTrackBrush");
        Keyframe = Get("KeyframeBrush");
        VideoClip = Get("VideoClipBrush");
        VideoClipEdge = Get("VideoClipEdgeBrush");
        TextClip = Get("TextClipBrush");
        TextClipEdge = Get("TextClipEdgeBrush");
        AudioClip = Get("AudioClipBrush");
        AudioClipEdge = Get("AudioClipEdgeBrush");
        Scrim = Get("ScrimBrush");
        ScrimText = Get("ScrimTextBrush");
        Transparent = Get("TransparentBrush");
        Danger = Get("DangerBrush");
        DangerText = Get("DangerTextBrush");

        Refresh();
        Theme.ThemeResources.ThemeChanged += (_, _) => Refresh();
    }

    /// <summary>Vuelve a derivar los translúcidos (onda, banda del nombre, región, fantasma…) de los pinceles de la paleta.</summary>
    private void Refresh()
    {
        Filmstrip.Color = WithAlpha(Color(VideoClipEdge), 0x58);
        Waveform.Color = WithAlpha(Color(AudioClipEdge), 0xC0);
        NameBand.Color = WithAlpha(Color(Background), 0x90);
        Region.Color = WithAlpha(Color(Accent), 0x14);
        RegionRuler.Color = WithAlpha(Color(Accent), 0x40);
        MarkerLine.Color = WithAlpha(Color(Keyframe), 0x60);
        TimeRange.Color = WithAlpha(Color(Text), 0x14);
        Ghost.Color = WithAlpha(Color(Accent), 0x50);
        MainLane.Color = WithAlpha(Color(Accent), 0x1A);
        LabelFade.Color = WithAlpha(Color(Panel), 0xB3);
        _videoInk.Color = InkOn(VideoClip);
        _textInk.Color = InkOn(TextClip);
        _audioInk.Color = InkOn(AudioClip);
    }

    private Color InkOn(Brush clip) =>
        ThemeResources.ToColor(Personalization.TextOn(ThemeResources.ToArgb(Color(clip)), ThemeResources.ToArgb(Color(Text))));

    public Brush Background { get; }

    public Brush Panel { get; }

    public Brush Bar { get; }

    public Brush Control { get; }

    public Brush ControlHover { get; }

    public Brush Stroke { get; }

    public Brush Text { get; }

    public Brush TextMuted { get; }

    public Brush TextDisabled { get; }

    public Brush Accent { get; }

    public Brush AccentSubtle { get; }

    /// <summary>Fondo de las filas y cabeceras de las pistas de video (de fábrica, el de los paneles).</summary>
    public Brush VideoTrack { get; }

    /// <summary>Fondo de las filas y cabeceras de las pistas de audio (de fábrica, el de los paneles).</summary>
    public Brush AudioTrack { get; }

    public Brush Keyframe { get; }

    public Brush VideoClip { get; }

    public Brush VideoClipEdge { get; }

    public Brush TextClip { get; }

    public Brush TextClipEdge { get; }

    public Brush AudioClip { get; }

    public Brush AudioClipEdge { get; }

    public Brush Scrim { get; }

    public Brush ScrimText { get; }

    public Brush Transparent { get; }

    /// <summary>Rojo de los avisos (desfase de un enlazado).</summary>
    public Brush Danger { get; }

    public Brush DangerText { get; }

    /// <summary>La zona apagada de un fundido en un clip con etiqueta: su nombre lleva la tinta del tema y no se lee sobre <see cref="Scrim"/>.</summary>
    public SolidColorBrush LabelFade { get; } = new();

    /// <summary>
    /// Fondo de la tira de película mientras llegan las miniaturas, y la separación entre ellas. Liso a propósito: un
    /// degradado con <c>SpreadMethod.Repeat</c> hace que WinUI pinte al 50 % los colores planos de toda la línea de tiempo.
    /// </summary>
    public SolidColorBrush Filmstrip { get; } = new();

    public SolidColorBrush Waveform { get; } = new();

    public SolidColorBrush NameBand { get; } = new();

    public SolidColorBrush Region { get; } = new();

    public SolidColorBrush RegionRuler { get; } = new();

    public SolidColorBrush MarkerLine { get; } = new();

    public SolidColorBrush TimeRange { get; } = new();

    public SolidColorBrush Ghost { get; } = new();

    public SolidColorBrush MainLane { get; } = new();

    public Brush ClipFill(TrackKind kind) => kind == TrackKind.Audio ? AudioClip : VideoClip;

    private readonly SolidColorBrush _videoInk = new();
    private readonly SolidColorBrush _textInk = new();
    private readonly SolidColorBrush _audioInk = new();

    /// <summary>La tinta del nombre de un clip sin etiqueta de color; con etiqueta, el cuerpo es un velo sobre la pista y vale <see cref="Text"/>.</summary>
    public Brush ClipInk(TrackKind kind, bool title) => title ? _textInk : kind == TrackKind.Audio ? _audioInk : _videoInk;

    public Brush TrackFill(TrackKind kind) => kind == TrackKind.Audio ? AudioTrack : VideoTrack;

    public Brush ClipEdge(TrackKind kind) => kind == TrackKind.Audio ? AudioClipEdge : VideoClipEdge;

    private readonly Dictionary<string, (Brush Solid, Brush Line, Brush Band, Brush Ruler)> _marked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Los pinceles de un marcador o una región con color propio (<c>#RRGGBB</c>): bandera y nombre, línea, banda de la
    /// región y su franja en la regla. Se crean una vez por color.
    /// </summary>
    public (Brush Solid, Brush Line, Brush Band, Brush Ruler)? Marked(string? color)
    {
        if (color is null || !MarkerStyle.IsColor(color))
        {
            return null;
        }

        if (!_marked.TryGetValue(color, out var brushes))
        {
            Color c = ColorHelper.FromArgb(0xFF, Convert.ToByte(color[1..3], 16), Convert.ToByte(color[3..5], 16), Convert.ToByte(color[5..7], 16));
            brushes = (new SolidColorBrush(c), new SolidColorBrush(WithAlpha(c, 0x60)), new SolidColorBrush(WithAlpha(c, 0x1C)), new SolidColorBrush(WithAlpha(c, 0x60)));
            _marked[color] = brushes;
        }

        return brushes;
    }

    private readonly Dictionary<string, Brush> _sections = new(StringComparer.Ordinal);

    /// <summary>El papel de la nota de un clip y la tinta de la nota y de la etiqueta de sección: fijos, para leerse sobre cualquier color de clip y en los dos temas.</summary>
    public Brush NotePaper { get; } = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xFF, 0xF3, 0xA3));

    public Brush TagInk { get; } = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x1F, 0x1B, 0x00));

    /// <summary>El fondo de la etiqueta de una sección (<see cref="ClipTags.SectionColor"/>); se crea una vez por nombre.</summary>
    public Brush Section(string name)
    {
        if (!_sections.TryGetValue(name, out Brush? brush))
        {
            (byte r, byte g, byte b) = ClipTags.SectionColor(name);
            _sections[name] = brush = new SolidColorBrush(ColorHelper.FromArgb(0xFF, r, g, b));
        }

        return brush;
    }

    private static Brush Get(string key) => (Brush)Application.Current.Resources[key];

    private static Color Color(Brush brush) => brush is SolidColorBrush solid ? solid.Color : Colors.Gray;

    private static Color WithAlpha(Color color, byte alpha) => ColorHelper.FromArgb(alpha, color.R, color.G, color.B);
}
