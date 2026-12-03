using System.Text.Json.Nodes;
using Rodaje.Core.Collab;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Collab;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Tests.Serialization;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Editing.Organize;

/// <summary>Sección y nota de los clips: comandos, límites, formato del archivo y parches de la sala.</summary>
public sealed class ClipSectionNoteTests
{
    private static TrimFixture Three() =>
        new TrimFixture().Add("v1", "x", "m1", 0, 10, 0, "l").Add("a1", "xa", "m1", 0, 10, 0, "l").Add("v1", "y", "m1", 20, 30, 20).Add("v2", "z", "m2", 0, 10, 5);

    [Fact]
    public void La_seccion_va_a_varios_clips_en_un_paso_y_se_deshace()
    {
        TrimFixture f = Three();
        var stack = new UndoStack(f.Project);

        stack.Execute(Edits.SetClipSection("seq", ["x", "z"], "  Fondo "));

        Assert.Equal("Sección del clip", stack.UndoDescription);
        Assert.Equal("Fondo", f.Clip("x").Section);
        Assert.Equal("Fondo", f.Clip("z").Section);
        Assert.Null(f.Clip("y").Section);
        // Solo los clips pedidos: el audio enlazado de «x» no entra si no está en la selección.
        Assert.Null(f.Clip("xa").Section);
        f.AssertValid();

        Assert.True(stack.Undo());
        Assert.Null(f.Clip("x").Section);
        Assert.Null(f.Clip("z").Section);
        Assert.False(stack.CanUndo);
        Assert.True(stack.Redo());
        Assert.Equal("Fondo", f.Clip("z").Section);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Vacio_o_nulo_quita_la_seccion_y_la_nota(string? nothing)
    {
        TrimFixture f = Three();
        var stack = new UndoStack(f.Project);
        stack.Execute(Edits.SetClipSection("seq", ["x", "y"], "Personas"));
        stack.Execute(Edits.SetClipNote("seq", ["x", "y"], "Falta el color"));

        stack.Execute(Edits.SetClipSection("seq", ["x", "y"], nothing));
        Assert.Equal("Quitar sección", stack.UndoDescription);
        stack.Execute(Edits.SetClipNote("seq", ["x"], nothing));
        Assert.Equal("Quitar nota", stack.UndoDescription);

        Assert.Null(f.Clip("x").Section);
        Assert.Null(f.Clip("y").Section);
        Assert.Null(f.Clip("x").Note);
        Assert.Equal("Falta el color", f.Clip("y").Note);
        stack.Undo();
        Assert.Equal("Falta el color", f.Clip("x").Note);
    }

    [Fact]
    public void La_nota_va_a_varios_clips_en_un_paso_y_se_deshace()
    {
        TrimFixture f = Three();
        var stack = new UndoStack(f.Project);

        stack.Execute(Edits.SetClipNote("seq", ["x", "y", "z"], "Revisar el corte"));

        Assert.Equal("Nota del clip", stack.UndoDescription);
        Assert.All(new[] { "x", "y", "z" }, id => Assert.Equal("Revisar el corte", f.Clip(id).Note));
        stack.Undo();
        Assert.All(new[] { "x", "y", "z" }, id => Assert.Null(f.Clip(id).Note));
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void Los_limites_de_longitud_y_de_una_linea_se_respetan_al_editar()
    {
        TrimFixture f = Three();

        TimelineEdits.SetClipSection(f.Ctx, ["x"], new string('s', Clip.MaxSectionLength));
        TimelineEdits.SetClipNote(f.Ctx, ["x"], new string('n', Clip.MaxNoteLength));
        f.AssertValid();

        AssertFails(() => TimelineEdits.SetClipSection(f.Ctx, ["y"], new string('s', Clip.MaxSectionLength + 1)), "hasta 40");
        AssertFails(() => TimelineEdits.SetClipNote(f.Ctx, ["y"], new string('n', Clip.MaxNoteLength + 1)), "hasta 280");
        AssertFails(() => TimelineEdits.SetClipNote(f.Ctx, ["y"], "dos\nlíneas"), "una sola línea");
        AssertFails(() => TimelineEdits.SetClipSection(f.Ctx, ["no-existe"], "Fondo"), "No existe");
        AssertFails(() => TimelineEdits.SetClipSection(f.Ctx, [], "Fondo"), "ningún clip");
        Assert.Null(f.Clip("y").Section);
        Assert.Null(f.Clip("y").Note);
    }

    [Fact]
    public void Una_pista_bloqueada_no_se_anota()
    {
        TrimFixture f = Three().Lock("v2");

        Assert.ThrowsAny<EditException>(() => TimelineEdits.SetClipSection(f.Ctx, ["x", "z"], "Fondo"));

        Assert.Null(f.Clip("x").Section);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("con\ttabulador", 1)]
    [InlineData(null, 0)]
    public void El_validador_rechaza_seccion_y_nota_vacias_largas_o_con_control(string? bad, int expected)
    {
        TrimFixture f = Three();
        f.Clip("x").Section = bad;
        Assert.Equal(expected, ModelValidator.Validate(f.Project).Count(e => e.Contains("sección", StringComparison.Ordinal)));
        f.Clip("x").Section = null;
        f.Clip("x").Note = bad;
        Assert.Equal(expected, ModelValidator.Validate(f.Project).Count(e => e.Contains("nota", StringComparison.Ordinal)));

        f.Clip("x").Section = new string('s', Clip.MaxSectionLength + 1);
        f.Clip("x").Note = new string('n', Clip.MaxNoteLength + 1);
        Assert.Equal(2, ModelValidator.Validate(f.Project).Count);
    }

    [Fact]
    public void Ida_y_vuelta_con_seccion_y_nota_sin_cambiar_la_version_del_archivo()
    {
        TrimFixture f = Three();
        string plain = ProjectSerializer.Serialize(f.Project);
        TimelineEdits.SetClipSection(f.Ctx, ["x"], "Primer plano");
        TimelineEdits.SetClipNote(f.Ctx, ["x"], "Ñandú: revisar «audio»");

        string written = ProjectSerializer.Serialize(f.Project);
        Project read = ProjectSerializer.Deserialize(written);

        Clip x = read.Sequences[0].GetClip("x").Clip;
        Assert.Equal("Primer plano", x.Section);
        Assert.Equal("Ñandú: revisar «audio»", x.Note);
        Assert.Equal(written, ProjectSerializer.Serialize(read));
        // Son anotaciones: un Rodaje anterior abre el archivo igual, así que no piden una versión más alta.
        Assert.Equal((int)JsonNode.Parse(plain)!["schemaVersion"]!, (int)JsonNode.Parse(written)!["schemaVersion"]!);
    }

    [Fact]
    public void Sin_seccion_ni_nota_el_archivo_no_lleva_los_campos()
    {
        TrimFixture f = Three();
        TimelineEdits.SetClipSection(f.Ctx, ["x"], "Fondo");
        TimelineEdits.SetClipNote(f.Ctx, ["x"], "nota");
        string plain = ProjectSerializer.Serialize(Three().Project);

        TimelineEdits.SetClipSection(f.Ctx, ["x"], null);
        TimelineEdits.SetClipNote(f.Ctx, ["x"], null);

        string written = ProjectSerializer.Serialize(f.Project);
        Assert.Equal(plain, written);
        Assert.DoesNotContain("\"section\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("\"note\"", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_proyecto_viejo_se_abre_sin_seccion_ni_nota_y_se_guarda_igual()
    {
        string old = File.ReadAllText(Path.Combine(ProjectSchemaTests.FindRepoRoot(), "tests", "Rodaje.Core.Tests", "Serialization", "ejemplos", "proyecto-v4.rodaje"));

        Project project = ProjectSerializer.Deserialize(old);

        List<Clip> clips = [.. project.Sequences.SelectMany(s => s.AllTracks).SelectMany(t => t.Clips)];
        Assert.NotEmpty(clips);
        Assert.All(clips, c => Assert.Null(c.Section));
        Assert.All(clips, c => Assert.Null(c.Note));
        Assert.DoesNotContain("\"section\"", ProjectSerializer.Serialize(project), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_archivo_con_una_seccion_demasiado_larga_no_se_abre()
    {
        TrimFixture f = Three();
        f.Clip("x").Section = new string('s', Clip.MaxSectionLength + 1);

        var ex = Assert.Throws<ProjectFormatException>(() => ProjectSerializer.Deserialize(ProjectSerializer.Serialize(f.Project)));

        Assert.Contains("sección", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>En la sala los clips viajan enteros dentro del parche: la sección y la nota llegan al otro equipo.</summary>
    [Fact]
    public void La_seccion_y_la_nota_viajan_en_el_parche_de_colaboracion()
    {
        Project a = SharedStateTests.Rich();
        Project b = a.Clone();
        Sequence sequence = a.Sequences.First(s => s.AllTracks.Any(t => !t.Locked && t.Clips.Count > 0));
        string clipId = sequence.AllTracks.First(t => !t.Locked && t.Clips.Count > 0).Clips[0].Id;
        SharedState before = SharedState.Capture(a);
        var stack = new UndoStack(a);
        stack.Execute(Edits.SetClipSection(sequence.Id, [clipId], "Fondo"));
        stack.Execute(Edits.SetClipNote(sequence.Id, [clipId], "Cambiar por la toma 3"));

        Patch patch = PatchDiff.Create(before, SharedState.Capture(a), new ElementVersions(), new PatchHeader("p1", 0, "k:a", "Nota del clip"))!;

        Assert.True(PatchApply.TryApply(b, new ElementVersions(), patch).IsAccepted);
        Clip received = b.Sequences.First(s => s.Id == sequence.Id).GetClip(clipId).Clip;
        Assert.Equal("Fondo", received.Section);
        Assert.Equal("Cambiar por la toma 3", received.Note);
        Assert.Equal(SharedState.Capture(a).Hash, SharedState.Capture(b).Hash);
    }
}
