using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Otio;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

/// <summary>Los marcadores, metadata.rodaje y los textos cuentan contra los presupuestos (punto 36 de pendientes.md).</summary>
public sealed class OtioLimitsTests
{
    [Fact]
    public void Markers_count_against_the_object_budget()
    {
        // 1 Timeline + 1 Stack + 1 Track + 2 Clips = 5 objetos, más 3 marcadores = 8
        string otio = """
            {
              "OTIO_SCHEMA": "Timeline.1",
              "name": "Test",
              "tracks": {
                "OTIO_SCHEMA": "Stack.1",
                "children": [
                  {
                    "OTIO_SCHEMA": "Track.1",
                    "kind": "Video",
                    "children": [
                      {
                        "OTIO_SCHEMA": "Clip.1",
                        "source_range": {
                          "start_time": {"value": 0, "rate": 25},
                          "duration": {"value": 25, "rate": 25}
                        },
                        "markers": [
                          {
                            "OTIO_SCHEMA": "Marker.2",
                            "name": "A",
                            "marked_range": {
                              "start_time": {"value": 0, "rate": 25},
                              "duration": {"value": 0, "rate": 25}
                            }
                          }
                        ]
                      },
                      {
                        "OTIO_SCHEMA": "Clip.1",
                        "source_range": {
                          "start_time": {"value": 0, "rate": 25},
                          "duration": {"value": 25, "rate": 25}
                        },
                        "markers": [
                          {
                            "OTIO_SCHEMA": "Marker.2",
                            "name": "B",
                            "marked_range": {
                              "start_time": {"value": 0, "rate": 25},
                              "duration": {"value": 0, "rate": 25}
                            }
                          },
                          {
                            "OTIO_SCHEMA": "Marker.2",
                            "name": "C",
                            "marked_range": {
                              "start_time": {"value": 0, "rate": 25},
                              "duration": {"value": 0, "rate": 25}
                            }
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxObjects = 8 } };
        TimelineDraft draft = OtioReader.Read(otio, null, options, new InterchangeReport());
        Assert.Equal(3, draft.Sequence.Markers.Count);

        options.Limits = options.Limits with { MaxObjects = 7 };
        Exception ex = Assert.Throws<InterchangeException>(() => OtioReader.Read(otio, null, options, new InterchangeReport()));
        Assert.Contains("objetos", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Metadata_rodaje_arrays_count_against_the_object_budget()
    {
        // Crear un OTIO con metadata.rodaje válida que contenga arrays grandes
        var project = new Project { Id = "p", Media = [], Sequences = [] };
        var sequence = new Sequence { Id = "s", Name = "Test", FrameRate = new Rational(25, 1) };
        var track = new Track { Id = "t", Kind = TrackKind.Video, Name = "V1" };
        
        // Añadir 15 clips para que sean 15 objetos en el array de metadata.rodaje
        for (int i = 0; i < 15; i++)
        {
            track.Clips.Add(new Clip
            {
                Id = $"c{i}",
                MediaId = "",
                Start = Time.FromFrames(i * 25, new Rational(25, 1)),
                Duration = Time.FromFrames(25, new Rational(25, 1)),
                SourceIn = Time.Zero,
                SourceOut = Time.FromFrames(25, new Rational(25, 1))
            });
        }
        
        sequence.VideoTracks.Add(track);
        project.Sequences.Add(sequence);

        // Exportar el proyecto a OTIO (incluirá metadata.rodaje)
        IReadOnlyList<InterchangeOutput> outputs = OtioWriter.Write(project, sequence, null, new InterchangeOptions());
        string otioText = outputs[0].Text;

        // La lectura estándar (sin metadata.rodaje) cabe en 30 objetos
        var optionsStandard = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxObjects = 30 } };
        TimelineDraft draftStandard = OtioReader.Read(otioText, null, optionsStandard, new InterchangeReport());
        Assert.NotNull(draftStandard);

        // Con metadata.rodaje completa necesita más objetos por los arrays
        var optionsWithMeta = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxObjects = 100 } };
        TimelineDraft draftWithMeta = OtioReader.Read(otioText, null, optionsWithMeta, new InterchangeReport());
        Assert.Equal(15, draftWithMeta.Sequence.VideoTracks[0].Clips.Count);

        // Con solo 5 objetos debe fallar muy rápido
        var optionsLow = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxObjects = 5 } };
        Exception ex = Assert.Throws<InterchangeException>(() => OtioReader.Read(otioText, null, optionsLow, new InterchangeReport()));
        Assert.Contains("objetos", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_text_fields_are_rejected()
    {
        // Nombre del clip más largo que el límite
        string longName = new('a', 5000);
        string otio = $$"""
            {
              "OTIO_SCHEMA": "Timeline.1",
              "name": "Test",
              "tracks": {
                "OTIO_SCHEMA": "Stack.1",
                "children": [
                  {
                    "OTIO_SCHEMA": "Track.1",
                    "kind": "Video",
                    "children": [
                      {
                        "OTIO_SCHEMA": "Clip.1",
                        "name": "{{longName}}",
                        "source_range": {
                          "start_time": {"value": 0, "rate": 25},
                          "duration": {"value": 25, "rate": 25}
                        }
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxTextLength = 1000 } };
        Exception ex = Assert.Throws<InterchangeException>(() => OtioReader.Read(otio, null, options, new InterchangeReport()));
        Assert.Contains("texto", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1000", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Generator_text_respects_text_budget()
    {
        string longText = new('T', 5000);
        string otio = $$"""
            {
              "OTIO_SCHEMA": "Timeline.1",
              "name": "Test",
              "tracks": {
                "OTIO_SCHEMA": "Stack.1",
                "children": [
                  {
                    "OTIO_SCHEMA": "Track.1",
                    "kind": "Video",
                    "children": [
                      {
                        "OTIO_SCHEMA": "Clip.1",
                        "source_range": {
                          "start_time": {"value": 0, "rate": 25},
                          "duration": {"value": 25, "rate": 25}
                        },
                        "media_reference": {
                          "OTIO_SCHEMA": "GeneratorReference.1",
                          "generator_kind": "Title",
                          "parameters": {
                            "text": "{{longText}}"
                          }
                        }
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxTextLength = 1000 } };
        Exception ex = Assert.Throws<InterchangeException>(() => OtioReader.Read(otio, null, options, new InterchangeReport()));
        Assert.Contains("texto", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1000", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Marker_names_respect_text_budget()
    {
        string longName = new('M', 5000);
        string otio = $$"""
            {
              "OTIO_SCHEMA": "Timeline.1",
              "name": "Test",
              "tracks": {
                "OTIO_SCHEMA": "Stack.1",
                "children": [],
                "markers": [
                  {
                    "OTIO_SCHEMA": "Marker.2",
                    "name": "{{longName}}",
                    "marked_range": {
                      "start_time": {"value": 0, "rate": 25},
                      "duration": {"value": 0, "rate": 25}
                    }
                  }
                ]
              }
            }
            """;

        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxTextLength = 1000 } };
        Exception ex = Assert.Throws<InterchangeException>(() => OtioReader.Read(otio, null, options, new InterchangeReport()));
        Assert.Contains("texto", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1000", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Media_paths_respect_text_budget()
    {
        string longPath = "file:///" + new string('x', 5000) + ".mov";
        string otio = $$"""
            {
              "OTIO_SCHEMA": "Timeline.1",
              "name": "Test",
              "tracks": {
                "OTIO_SCHEMA": "Stack.1",
                "children": [
                  {
                    "OTIO_SCHEMA": "Track.1",
                    "kind": "Video",
                    "children": [
                      {
                        "OTIO_SCHEMA": "Clip.1",
                        "source_range": {
                          "start_time": {"value": 0, "rate": 25},
                          "duration": {"value": 25, "rate": 25}
                        },
                        "media_reference": {
                          "OTIO_SCHEMA": "ExternalReference.1",
                          "target_url": "{{longPath}}"
                        }
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxTextLength = 1000 } };
        Exception ex = Assert.Throws<InterchangeException>(() => OtioReader.Read(otio, null, options, new InterchangeReport()));
        Assert.Contains("texto", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1000", ex.Message, StringComparison.Ordinal);
    }
}
