using System.Text.Json.Nodes;
using Rodaje.Core.Effects;
using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Otio;
using Rodaje.Core.Model;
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

    /// <summary>Con el bloque entero o clip a clip (la huella general no coincide), lo que pasa del límite se descarta y se dice.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Metadata_rodaje_counts_against_the_object_budget(bool clipByClip)
    {
        Rational rate = Rational.Fps25;
        Clip[] clips = [.. Enumerable.Range(0, 3).Select(i => new Clip
        {
            Id = $"c{i}",
            MediaId = "m",
            Start = Time.FromFrames(i * 25, rate),
            Duration = Time.FromFrames(25, rate),
            SourceIn = Time.Zero,
            SourceOut = Time.FromFrames(25, rate),
            Effects = [.. Enumerable.Range(0, 20).Select(e => new EffectInstance { Id = $"e{i}-{e}", Type = BuiltInEffects.Crop, Parameters = Tracked(rate) })],
        })];
        var sequence = new Sequence { Id = "s", Name = "Test", FrameRate = rate, VideoTracks = [new Track { Id = "t", Kind = TrackKind.Video, Name = "V1", Clips = [.. clips] }] };
        var media = new MediaRef { Id = "m", Path = "C:\\m.mov", HasVideo = true, Duration = Time.FromFrames(25, rate), FrameRate = rate, Width = 1920, Height = 1080 };
        var project = new Project { Id = "p", Media = [media], Sequences = [sequence] };
        JsonNode otio = JsonNode.Parse(OtioWriter.Write(project, sequence, null, new InterchangeOptions())[0].Text)!;
        if (clipByClip)
        {
            otio["metadata"]!["rodaje"]!["huella"] = "otra";
        }

        // Lo estándar son unos pocos objetos y cabe en los dos casos; los 60 efectos, solo en el primero. Sus 1500 keyframes
        // no cuentan: si contaran, un seguimiento largo perdería los ajustes al volver a importarlo.
        foreach ((int limit, int effects) in new[] { (200, 20), (15, 0) })
        {
            var report = new InterchangeReport();
            var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxObjects = limit } };

            TimelineDraft draft = OtioReader.Read(otio.ToJsonString(), null, options, report);

            Assert.True(effects == 0 || report.Issues.All(i => i.Severity != IssueSeverity.Lost), report.ToText(x => x.ToString()));
            Assert.All(draft.Sequence.VideoTracks[0].Clips, c => Assert.Equal(effects, c.Effects.Count));
            Assert.Equal(3, draft.Sequence.VideoTracks[0].Clips.Count);
            Assert.Equal(effects == 0, report.Issues.Any(i => i.Severity == IssueSeverity.Lost));
        }
    }

    private static Dictionary<string, Parameter> Tracked(Rational rate) => new()
    {
        ["left"] = new Parameter { Keyframes = [.. Enumerable.Range(0, 25).Select(f => new Keyframe(Time.FromFrames(f, rate), f / 100.0))] },
    };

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
