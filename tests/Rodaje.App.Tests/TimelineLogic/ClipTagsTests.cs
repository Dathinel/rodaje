using Rodaje.App.Views.Timeline;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.TimelineLogic;

/// <summary>Qué cabe de la etiqueta de sección y de la nota en un clip, el color de cada sección y la lista de secciones.</summary>
public sealed class ClipTagsTests
{
    [Fact]
    public void En_un_clip_ancho_caben_la_etiqueta_y_la_nota_enteras()
    {
        Assert.Equal((60, ClipTags.NoteWidth, 2), ClipTags.Fit(width: 400, height: 60, sectionWidth: 60, hasNote: true));
    }

    [Fact]
    public void Al_estrecharse_primero_cede_la_nota_y_despues_la_etiqueta()
    {
        // 60 de etiqueta + 6 de separación + 10 de márgenes: a la nota le quedan 54, 39 y nada.
        Assert.Equal((60, 54, 2), ClipTags.Fit(130, 60, 60, hasNote: true));
        Assert.Equal((60, 0, 0), ClipTags.Fit(115, 60, 60, hasNote: true));
        Assert.Equal((60, 0, 0), ClipTags.Fit(70, 60, 60, hasNote: true));
        // La etiqueta se recorta antes de desaparecer.
        Assert.Equal((40, 0, 0), ClipTags.Fit(50, 60, 60, hasNote: true));
        Assert.Equal((0, 0, 0), ClipTags.Fit(2 * ClipTags.Margin + ClipTags.MinSectionWidth - 1, 60, 60, hasNote: true));
    }

    [Fact]
    public void Sin_seccion_la_nota_usa_todo_el_ancho_y_sin_nota_no_se_dibuja()
    {
        Assert.Equal((0, 50, 2), ClipTags.Fit(60, 60, 0, hasNote: true));
        Assert.Equal((0, 0, 0), ClipTags.Fit(2 * ClipTags.Margin + ClipTags.MinNoteWidth - 1, 60, 0, hasNote: true));
        Assert.Equal((60, 0, 0), ClipTags.Fit(400, 60, 60, hasNote: false));
    }

    [Theory]
    [InlineData(60, 2)]
    [InlineData(ClipTags.TwoLineHeight, 2)]
    [InlineData(ClipTags.TwoLineHeight - 1, 1)]
    [InlineData(ClipTags.OneLineHeight, 1)]
    [InlineData(ClipTags.OneLineHeight - 1, 0)]
    public void El_alto_de_la_pista_decide_las_lineas_de_la_nota(double height, int lines)
    {
        (double section, double note, int noteLines) = ClipTags.Fit(400, height, 60, hasNote: true);

        Assert.Equal(60, section);
        Assert.Equal(lines, noteLines);
        Assert.Equal(lines > 0 ? ClipTags.NoteWidth : 0, note);
    }

    [Fact]
    public void El_ancho_de_la_etiqueta_crece_con_el_nombre_hasta_un_tope()
    {
        Assert.True(ClipTags.SectionWidth("Fondo", 10) < ClipTags.SectionWidth("Primer plano", 10));
        Assert.Equal(ClipTags.MaxSectionWidth, ClipTags.SectionWidth(new string('s', Clip.MaxSectionLength), 10));
    }

    [Fact]
    public void El_color_es_el_mismo_para_el_mismo_nombre_y_no_depende_del_arranque()
    {
        Assert.Equal(ClipTags.SectionColor("Fondo"), ClipTags.SectionColor(new string("Fondo".ToCharArray())));
        Assert.NotEqual(ClipTags.SectionColor("Fondo"), ClipTags.SectionColor("Personas"));
        // Valor fijo: si cambiara, los proyectos de un grupo se verían distintos en cada equipo o en cada versión.
        Assert.Equal(((byte)137, (byte)230, (byte)184), ClipTags.SectionColor("Fondo"));
    }

    [Fact]
    public void Todos_los_colores_son_claros_para_leer_la_tinta_oscura()
    {
        for (int i = 0; i < 200; i++)
        {
            (byte r, byte g, byte b) = ClipTags.SectionColor("sección " + i);
            double luminance = ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / 255;
            Assert.True(luminance > 0.5, $"«sección {i}» da un color oscuro: {r},{g},{b}.");
        }
    }

    [Fact]
    public void Las_secciones_de_la_secuencia_salen_sin_repetir_y_en_orden()
    {
        var sequence = new Sequence
        {
            VideoTracks = [new Track { Clips = [new Clip { Section = "Personas" }, new Clip(), new Clip { Section = "fondo" }] }],
            AudioTracks = [new Track { Kind = TrackKind.Audio, Clips = [new Clip { Section = "Personas" }, new Clip { Section = "Ambiente" }] }],
        };

        Assert.Equal(["Ambiente", "fondo", "Personas"], ClipTags.Sections(sequence));
    }
}
