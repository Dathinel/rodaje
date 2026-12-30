using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Fcpxml;
using Rodaje.Core.Interchange.Otio;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

public sealed class Pending109InterchangeTests
{
    private static string Xml(string crop = "", string duration = "0s") => $$"""
        <fcpxml version="1.10"><resources>
        <format id="f" frameDuration="1/25s" width="1920" height="1080"/>
        <asset id="a" name="Imagen" hasVideo="1" duration="{{duration}}" format="f"><media-rep src="file:///C:/media/a.jpg"/></asset>
        </resources><library><event><project name="Prueba"><sequence format="f" duration="1s"><spine>
        <asset-clip ref="a" offset="0s" start="0s" duration="1s">{{crop}}</asset-clip>
        </spine></sequence></project></event></library></fcpxml>
        """;

    [Fact]
    public void Un_JPG_con_tasa_en_el_formato_se_importa_como_imagen_fija()
    {
        InterchangeResult result = InterchangeFiles.Parse(Xml(), InterchangeFormat.Fcpxml, null, new Project { Id = "p" }, null, new InterchangeOptions(), new SequentialIdGenerator());
        Assert.True(Assert.Single(result.Media).IsStillImage);
    }

    [Fact]
    public void Un_recorte_FCPXML_con_numero_invalido_no_se_sustituye_por_cero() =>
        Assert.Throws<InterchangeException>(() => InterchangeFiles.ReadDraft(Xml("<adjust-crop><trim-rect left=\"abc\"/></adjust-crop>", "1s"), InterchangeFormat.Fcpxml, null, new InterchangeOptions(), new InterchangeReport()));

    [Fact]
    public void La_ruta_Windows_cruda_se_conserva_al_importar_con_carpeta_base() =>
        Assert.Equal(@"C:\media\a.mov", SequenceBuilder.NormalizePath(@"C:\media\a.mov", "/proy"));

    [Fact]
    public void Excluir_audio_en_OTIO_excluye_tambien_el_de_los_compuestos()
    {
        var inner = new Sequence
        {
            Id = "inner",
            VideoTracks = [new Track { Id = "iv", Kind = TrackKind.Video, Clips = [new Clip { Id = "vc", MediaId = "m", SourceOut = Time.FromSeconds(2) }] }],
            AudioTracks = [new Track { Id = "ia", Kind = TrackKind.Audio, Clips = [new Clip { Id = "ac", MediaId = "m", SourceOut = Time.FromSeconds(2) }] }],
        };
        var main = new Sequence { Id = "main", VideoTracks = [new Track { Id = "v", Kind = TrackKind.Video, Clips = [new Clip { Id = "comp", SequenceId = inner.Id, SourceOut = Time.FromSeconds(2) }] }] };
        var project = new Project { Id = "p", Sequences = [inner, main], Media = [new MediaRef { Id = "m", Path = "a.mov", Duration = Time.FromSeconds(10), HasVideo = true, HasAudio = true }] };
        var options = new InterchangeOptions { IncludeAudio = false };
        TimelineDraft projected = OtioFidelity.Project(project, main, options, new InterchangeReport());
        Assert.All(projected.Project.Sequences, s => Assert.Empty(s.AudioTracks));
        string text = Assert.Single(OtioWriter.Write(project, main, null, options)).Text;
        TimelineDraft read = OtioReader.Read(text, null, options, new InterchangeReport());
        Assert.All(read.Project.Sequences, s => Assert.Empty(s.AudioTracks));
        Assert.Single(inner.AudioTracks);
    }
}
