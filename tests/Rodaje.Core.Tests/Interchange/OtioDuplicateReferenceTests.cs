using Rodaje.Core.Interchange;
using Rodaje.Core.Model;
using Rational = Rodaje.Core.Timing.Rational;
using Time = Rodaje.Core.Timing.Time;

namespace Rodaje.Core.Tests.Interchange;

public sealed class OtioDuplicateReferenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Las_referencias_completan_el_medio_sin_depender_del_orden(bool rangeFirst)
    {
        const string json = """
            {
              "OTIO_SCHEMA": "Timeline.1",
              "name": "Dos referencias al mismo archivo",
              "global_start_time": { "OTIO_SCHEMA": "RationalTime.1", "value": 0, "rate": 25 },
              "tracks": {
                "OTIO_SCHEMA": "Stack.1",
                "children": [
                  {
                    "OTIO_SCHEMA": "Track.1",
                    "name": "V1",
                    "kind": "Video",
                    "children": [
                      {
                        "OTIO_SCHEMA": "Clip.2",
                        "name": "sin rango",
                        "source_range": {
                          "OTIO_SCHEMA": "TimeRange.1",
                          "start_time": { "OTIO_SCHEMA": "RationalTime.1", "value": 0, "rate": 24 },
                          "duration": { "OTIO_SCHEMA": "RationalTime.1", "value": 50, "rate": 24 }
                        },
                        "active_media_reference_key": "DEFAULT_MEDIA",
                        "media_references": {
                          "DEFAULT_MEDIA": {
                            "OTIO_SCHEMA": "ExternalReference.1",
                            "name": "A.mov",
                            "target_url": "file:///C:/medios/a.mov"
                          }
                        }
                      },
                      {
                        "OTIO_SCHEMA": "Clip.2",
                        "name": "con rango",
                        "source_range": {
                          "OTIO_SCHEMA": "TimeRange.1",
                          "start_time": { "OTIO_SCHEMA": "RationalTime.1", "value": 86450, "rate": 24 },
                          "duration": { "OTIO_SCHEMA": "RationalTime.1", "value": 50, "rate": 24 }
                        },
                        "active_media_reference_key": "DEFAULT_MEDIA",
                        "media_references": {
                          "DEFAULT_MEDIA": {
                            "OTIO_SCHEMA": "ExternalReference.1",
                            "name": "A.mov",
                            "target_url": "file:///C:/medios/a.mov",
                            "available_range": {
                              "OTIO_SCHEMA": "TimeRange.1",
                              "start_time": { "OTIO_SCHEMA": "RationalTime.1", "value": 86400, "rate": 24 },
                              "duration": { "OTIO_SCHEMA": "RationalTime.1", "value": 240, "rate": 24 }
                            }
                          }
                        }
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var timeline = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        if (rangeFirst)
        {
            var clips = timeline["tracks"]!["children"]![0]!["children"]!.AsArray();
            var first = clips[0]!.DeepClone();
            clips[0] = clips[1]!.DeepClone();
            clips[1] = first;
        }

        InterchangeResult result = InterchangeFiles.Parse(
            timeline.ToJsonString(), InterchangeFormat.Otio, null, new Project { Id = "t" }, null,
            new InterchangeOptions(), new SequentialIdGenerator());

        MediaRef media = Assert.Single(result.Media);
        Assert.Equal(Time.FromFrames(240, new Rational(24, 1)), media.Duration);
        Assert.Equal(new Rational(24, 1), media.FrameRate);
        Assert.Equal("01:00:00:00", media.Timecode);
    }
}
