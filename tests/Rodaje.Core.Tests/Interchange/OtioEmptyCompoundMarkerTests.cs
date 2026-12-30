// Proyecto: tests/Rodaje.Core.Tests
// Archivo sugerido: tests/Rodaje.Core.Tests/Interchange/OtioEmptyCompoundMarkerTests.cs
using Rodaje.Core.Interchange;
using Rodaje.Core.Model;

namespace Rodaje.Core.Tests.Interchange;

public sealed class OtioEmptyCompoundMarkerTests
{
    private static string Stack(string marker, string file) => $$$$"""
        {"OTIO_SCHEMA":"Stack.1","name":"Compuesto","source_range":{"OTIO_SCHEMA":"TimeRange.1","start_time":{"OTIO_SCHEMA":"RationalTime.1","value":0,"rate":25},"duration":{"OTIO_SCHEMA":"RationalTime.1","value":25,"rate":25}},
         "metadata":{"rodaje":{"secuencia":"{{{{marker}}}}"}},
         "children":[{"OTIO_SCHEMA":"Track.1","name":"V1","kind":"Video","children":[{"OTIO_SCHEMA":"Clip.2","name":"{{{{file}}}}",
          "source_range":{"OTIO_SCHEMA":"TimeRange.1","start_time":{"OTIO_SCHEMA":"RationalTime.1","value":0,"rate":25},"duration":{"OTIO_SCHEMA":"RationalTime.1","value":25,"rate":25}},
          "active_media_reference_key":"DEFAULT_MEDIA","media_references":{"DEFAULT_MEDIA":{"OTIO_SCHEMA":"ExternalReference.1","name":"{{{{file}}}}","target_url":"file:///C:/medios/{{{{file}}}}"}}}]}]}
        """;

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Dos_compuestos_con_secuencia_vacia_o_en_blanco_conservan_cada_uno_sus_pistas(string marker)
    {
        string otio = $$$$"""
            {"OTIO_SCHEMA":"Timeline.1","name":"t","tracks":{"OTIO_SCHEMA":"Stack.1","name":"tracks","children":[
              {"OTIO_SCHEMA":"Track.1","name":"V1","kind":"Video","children":[
                {{{{Stack(marker, "A.mov")}}}},
                {{{{Stack(marker, "B.mov")}}}}
              ]}]}}
            """;

        InterchangeResult result = InterchangeFiles.Parse(
            otio, InterchangeFormat.Otio, null, new Project { Id = "t" }, null,
            new InterchangeOptions(), new SequentialIdGenerator());

        Dictionary<string, Sequence> sequences = result.Compounds.Append(result.Sequence).ToDictionary(s => s.Id, StringComparer.Ordinal);
        string[] files = [.. result.Sequence.VideoTracks.Single().Clips
            .Select(c => sequences[c.SequenceId!])
            .Select(inner => result.Media.Single(m => m.Id == inner.VideoTracks.Single().Clips.Single().MediaId).Name)];

        Assert.Equal(2, result.Compounds.Count);
        Assert.Equal(["A.mov", "B.mov"], files);
    }
}
