using Rodaje.App.Services.Versions;
using Rodaje.App.Services.Format;
using Rodaje.App.Services.Modules;
using Rodaje.App.Views.Vision;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Versions;

public sealed class ProjectVersionsTests
{
    private sealed class FrozenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 6, 4, 3, 2, 1, TimeSpan.Zero);
    }

    private static Project Build(string folder)
    {
        var media = new MediaRef
        {
            Id = "m", Name = "Toma ñ", Path = Path.Combine(folder, "vídeo.mp4"), HasVideo = true,
            FrameRate = Rational.Fps30, Duration = Time.FromSeconds(60), Width = 1920, Height = 1080,
        };
        var clip = new Clip { Id = "c", MediaId = "m", SourceOut = Time.FromSeconds(10) };
        clip.Effects.Add(new EffectInstance
        {
            Id = "color", Type = BuiltInEffects.Color,
            Options = { [BuiltInEffects.ColorOptions.Lut] = "file:" + Path.Combine(folder, "frío.cube").Replace('\\', '/') },
        });
        var track = new Track { Id = "v", Name = "Imagen", Kind = TrackKind.Video, Clips = [clip] };
        var seq = new Sequence { Id = "s", Name = "Principal", VideoTracks = [track] };
        return new Project { Id = "p", Name = "Corto", Sequences = [seq], Media = [media] };
    }

    [Theory]
    [InlineData(1080, 1920)]
    [InlineData(1080, 1080)]
    [InlineData(1080, 1350)]
    public void ElReencuadreSoloAfectaALaCopiaYCancelarNoDejaRestos(int width, int height)
    {
        using var temp = new TempDirectory();
        var store = new ProjectVersions(temp.File("Corto.rodaje"));
        Project project = Build(temp.Path);
        project.Media[0].HasAudio = true;
        project.Sequences[0].AudioTracks.Add(new Track
        {
            Id = "a", Kind = TrackKind.Audio,
            Clips = [new Clip { Id = "ca", MediaId = "m", SourceOut = Time.FromSeconds(10) }],
        });
        var original = ProjectSerializer.Serialize(project);
        var proposal = new ModuleProposal("Reencuadre", "s", [], p =>
        [
            SequenceFormatEdit.Command("s", width, height, p.GetSequence("s").FrameRate, ClipFit.Fit),
            Edits.SetTransformKeys("s", "c", [new TransformKey(Time.Zero, 5, 6, 2), new TransformKey(Time.FromSeconds(1), 10, 8, 2)]),
        ]);
        Assert.Throws<OperationCanceledException>(() => ReframeVersion.Save(store, project.Clone(), proposal, new CancellationToken(true)));
        Assert.Empty(store.List());
        ProjectVersion saved = ReframeVersion.Save(store, project.Clone(), proposal, CancellationToken.None);
        var sequence = store.Load(saved).GetSequence("s");
        Assert.Equal((width, height), (sequence.Width, sequence.Height));
        Assert.Contains(sequence.VideoTracks[0].Clips[0].Effects, e => e.Type == BuiltInEffects.Transform);
        Assert.Equal(Time.FromSeconds(10), sequence.AudioTracks[0].Clips[0].SourceOut);
        Assert.Equal(original, ProjectSerializer.Serialize(project));
    }

    [Fact]
    public void GuardaCambiosPendientesConMediosYLutSinAlterarOriginalNiHistorial()
    {
        using var temp = new TempDirectory();
        string path = temp.File("Corto.rodaje");
        Project project = Build(temp.Path);
        ProjectSerializer.Save(project, path);
        byte[] original = File.ReadAllBytes(path);
        var stack = new UndoStack(project);
        stack.Execute(Edits.SetEffectEnabled("s", "c", "color", false));
        var store = new ProjectVersions(path, new FrozenClock());
        Assert.Empty(store.List());
        Assert.False(Directory.Exists(store.Folder));
        ProjectVersion version = store.Save(project.Clone(), "  Primer corte 🎬  ");
        Assert.Equal("Primer corte 🎬", version.Name);
        Assert.Equal(version, Assert.Single(store.List()));
        Assert.Contains("Primer corte", version.Label, StringComparison.Ordinal);
        Assert.False(stack.IsClean);
        Assert.Equal(1, stack.Count);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".bak"));
        Assert.Equal(ProjectSerializer.Serialize(project), ProjectSerializer.Serialize(store.Load(version)));
        Assert.True(stack.Undo());
        Assert.True(project.Sequences[0].GetClip("c").Clip.Effects[0].Enabled);
        Assert.False(store.Load(version).Sequences[0].GetClip("c").Clip.Effects[0].Enabled);
        Assert.Single(Directory.GetFiles(store.Folder));

        string moved = temp.File("Movido");
        Directory.CreateDirectory(moved);
        Directory.Move(store.Folder, Path.Combine(moved, "Corto.versiones"));
        var reopened = new ProjectVersions(Path.Combine(moved, "Corto.rodaje"));
        Project restored = reopened.Load(Assert.Single(reopened.List()));
        Assert.Equal(Path.Combine(moved, "vídeo.mp4"), restored.Media[0].Path);
        Assert.Equal("file:" + Path.Combine(moved, "frío.cube").Replace('\\', '/'),
            restored.Sequences[0].GetClip("c").Clip.Effects[0].Options[BuiltInEffects.ColorOptions.Lut]);
    }

    [Fact]
    public void MismaHoraYMismoNombreConservanLasDosVersionesYLasCopiasSinSobrescribir()
    {
        using var temp = new TempDirectory();
        string original = temp.File("Corto.rodaje");
        File.WriteAllText(original, "original");
        string occupied = temp.File("Corto (Revisión).rodaje");
        File.WriteAllText(occupied, "otro montaje");
        var store = new ProjectVersions(original, new FrozenClock());
        Project project = Build(temp.Path);
        ProjectVersion first = store.Save(project, "Revisión");
        project.Name = "Otro corte";
        ProjectVersion second = store.Save(project, "Revisión");
        Assert.NotEqual(first.Path, second.Path);
        Assert.Equal(2, store.List().Count);
        string copy = store.RestoreCopy(first);
        string again = store.RestoreCopy(first);
        Assert.NotEqual(copy, again);
        Assert.Equal(temp.Path, Path.GetDirectoryName(copy));
        Assert.Equal("original", File.ReadAllText(original));
        Assert.Equal("otro montaje", File.ReadAllText(occupied));
        Assert.Equal("Corto", ProjectSerializer.Load(copy).Name);
        Assert.Equal("vídeo.mp4", ProjectSerializer.Load(again).Media[0].Path);
        Assert.Equal("Otro corte", store.Load(second).Name);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.pendiente", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("../otra")]
    [InlineData(@"..\otra")]
    [InlineData("oculto:flujo")]
    [InlineData("incompleto.")]
    public void RechazaNombresInvalidosAntesDeEscribir(string name)
    {
        using var temp = new TempDirectory();
        var store = new ProjectVersions(temp.File("Corto.rodaje"));
        Assert.Throws<ArgumentException>(() => store.Save(Build(temp.Path), name));
        Assert.False(Directory.Exists(store.Folder));
        Assert.False(ProjectVersions.IsValidName(new string('a', ProjectVersions.MaxNameLength + 1)));
    }

    [Fact]
    public void UnaVersionCorruptaNoSustituyeLaAnteriorNiCreaUnaCopia()
    {
        using var temp = new TempDirectory();
        var store = new ProjectVersions(temp.File("Corto.rodaje"));
        ProjectVersion good = store.Save(Build(temp.Path), "Sana");
        ProjectVersion bad = store.Save(Build(temp.Path), "Dañada");
        File.WriteAllText(bad.Path, "{");
        File.WriteAllText(Path.Combine(store.Folder, "ajeno.rodaje"), "otro");
        Assert.Equal(2, store.List().Count);
        Assert.Throws<ProjectFormatException>(() => store.RestoreCopy(bad));
        Assert.Throws<IOException>(() => store.RestoreCopy(good with { Path = temp.File("otro.rodaje") }));
        Assert.Empty(Directory.GetFiles(temp.Path));
        Assert.Equal("Corto", store.Load(good).Name);
    }

    [Fact]
    public void CompararIdentificaRecortesEfectosYCambiosDePistaAunqueNoCambieElTotal()
    {
        using var temp = new TempDirectory();
        Project before = Build(temp.Path);
        Project after = before.Clone();
        Sequence seq = after.Sequences[0];
        Clip clip = seq.GetClip("c").Clip;
        clip.SourceOut = Time.FromSeconds(8);
        VersionComparison comparison = VersionComparison.Compare(before, after, "s");
        Assert.Equal((0, 0, 1), (comparison.Added, comparison.Removed, comparison.Modified));
        Assert.Contains("Recortado", Assert.Single(comparison.Examples), StringComparison.Ordinal);
        Assert.Contains("0:10.000 → 0:08.000", comparison.Summary, StringComparison.Ordinal);
        clip.SourceOut = Time.FromSeconds(10);
        clip.Effects[0].Enabled = false;
        Assert.Equal(1, VersionComparison.Compare(before, after, "s").Modified);
        clip.Effects[0].Enabled = true;
        seq.VideoTracks[0].Clips.Clear();
        seq.VideoTracks.Add(new Track { Id = "nueva", Name = "Otra", Clips = [clip] });
        Assert.Contains("Movido", Assert.Single(VersionComparison.Compare(before, after, "s").Examples), StringComparison.Ordinal);
        clip.Id = "otra";
        comparison = VersionComparison.Compare(before, after, "s");
        Assert.Equal((1, 1, 0), (comparison.Added, comparison.Removed, comparison.Modified));
    }
}
