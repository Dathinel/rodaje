using Rodaje.App.Services;
using Rodaje.App.Views.Library;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests;

public sealed class ProjectFinderTests
{
    private static Time T(int value) => Time.FromSeconds(value);

    [Fact]
    public void UbicaMediosCarpetasSubclipsNotasTitulosComentariosYSubtitulos()
    {
        var source = new MediaRef { Id = "m", Name = "Entrevista", Path = "toma-07.mov", Duration = T(12) };
        var org = new LibraryOrganization();
        org.SetTags(source.Id, ["Café"]);
        org.SetDisplayName(source, "Primera cámara");
        var folder = org.CreateFolder(null, "Brutos del jueves");
        var sub = org.AddSubclip(source.Id, "Despedida", T(5), T(6));
        var sequence = new Sequence
        {
            Id = "s",
            VideoTracks =
            [
                new Track { Id = "v", Name = "V1", Clips =
                [
                    new Clip { Id = "a", MediaId = source.Id, Start = T(1), SourceOut = T(3), Section = "Inicio", Note = "Cortar al respirar" },
                    new Clip { Id = "b", Start = T(5), SourceOut = T(1), Generator = new ClipGenerator { Text = "Créditos" } },
                ] },
                new Track { Id = "t", Role = TrackRoles.Subtitles, Clips =
                [
                    new Clip { Id = "c", Start = T(4), SourceOut = T(1), Generator = new ClipGenerator { Text = "Mañana volvemos" } },
                ] },
            ],
            Regions = [new Region { Id = "r", Name = "Entradilla", Start = T(2), End = T(4) }],
            Markers = [new Marker { Id = "p", Time = T(3), Name = "Pendiente · Sofía", Note = "Revisar música", ReviewAuthor = "Sofía" }],
        };
        var finder = new ProjectFinder(new Project { Sequences = [sequence], Media = [source] }, sequence, org);
        Assert.Equal(folder.Id, Assert.Single(finder.Find("JUEVES brutos")).Id);
        Assert.Equal(sub.Id, Assert.Single(finder.Find("despedida")).Id);
        Assert.Equal(source.Id, Assert.Single(finder.Find("cafe toma-07")).Id);
        Assert.Equal(["a", sub.Id, "m"], finder.Find("camara").Select(row => row.Id));
        Assert.Equal(["a", sub.Id, "m"], finder.Find("entrevista").Select(row => row.Id));
        Assert.Equal(T(1), Assert.Single(finder.Find("respirar inicio")).At);
        Assert.Equal(T(2), Assert.Single(finder.Find("entradilla")).At);
        Assert.Equal(T(3), Assert.Single(finder.Find("sofia musica")).At);
        Assert.Equal(T(4), Assert.Single(finder.Find("subtitulo MANANA")).At);
        Assert.Equal(T(5), Assert.Single(finder.Find("creditos")).At);
        Assert.Empty(finder.Find("no-existe"));
    }

    [Fact]
    public void UnaFraseEnVideoYAudioEnlazadosSeUbicaUnaVezPorCadaUsoDelMedio()
    {
        Track MakeTrack(string id, TrackKind kind) => new()
        {
            Id = id, Kind = kind, Clips = [new Clip { Id = "c" + id, MediaId = "m", Start = T(10), SourceIn = T(2), SourceOut = T(6) }],
        };
        var sequence = new Sequence { Id = "s", VideoTracks = [MakeTrack("v", TrackKind.Video)], AudioTracks = [MakeTrack("a", TrackKind.Audio)] };
        sequence.VideoTracks[0].Clips.Add(new Clip { Id = "otra", MediaId = "m", Start = T(15), SourceIn = T(2), SourceOut = T(6) });
        var project = new Project
        {
            Media = [new MediaRef { Id = "m", Name = "Archivo", Duration = T(7), HasAudio = true, HasVideo = true }],
            Sequences = [sequence],
            Transcripts = [new MediaTranscript { Id = "voz", MediaId = "m", Words =
            [
                new SpokenWord { Start = T(0), End = T(1), Text = "Descartado" },
                new SpokenWord { Start = T(3), End = T(4), Text = "Buenos" },
                new SpokenWord { Start = T(4), End = T(5), Text = "días." },
            ] }],
        };
        var finder = new ProjectFinder(project, sequence, new LibraryOrganization());
        Assert.Equal([T(11), T(16)], finder.Find("buenos dias").Select(hit => hit.At!.Value));
        Assert.Empty(finder.Find("descartado"));
    }
}
