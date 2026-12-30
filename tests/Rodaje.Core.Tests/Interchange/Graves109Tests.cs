using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Fcpxml;
using Rodaje.Core.Interchange.Xml;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

public sealed class Graves109Tests
{
    [Fact]
    public void Rejected_edl_event_does_not_rename_the_previous_media()
    {
        const string edl = "001 A V C 00:00:00:00 00:00:01:00 01:00:00:00 01:00:01:00\n* FROM CLIP NAME: Uno\n* SOURCE FILE: uno.mov\n002 B V C 00:00:02:00 00:00:01:00 01:00:01:00 01:00:02:00\n* FROM CLIP NAME: Dos\n* SOURCE FILE: dos.mov\n";
        TimelineDraft draft = InterchangeFiles.ReadDraft(edl, InterchangeFormat.Edl, null, new InterchangeOptions(), new InterchangeReport());
        MediaRef media = Assert.Single(draft.Project.Media);
        Assert.Equal("Uno", media.Name);
        Assert.Equal("uno.mov", Path.GetFileName(media.Path));
    }

    [Fact]
    public void Incomplete_edl_events_have_a_bounded_report()
    {
        var report = new InterchangeReport();
        InterchangeFiles.ReadDraft(string.Concat(Enumerable.Repeat("001 A V C\n", 5000)), InterchangeFormat.Edl, null, new InterchangeOptions(), report);
        Assert.InRange(report.Issues.Count, 1, 101);
    }

    [Theory]
    [InlineData(false, 21, -0.1)]
    [InlineData(true, -1, -0.1)]
    [InlineData(false, 10, 1)]
    [InlineData(true, 10, 1)]
    public void First_time_map_leg_extrapolates_in_both_directions(bool forward, double source, double elapsed)
    {
        string points = forward ? "<timept time=\"0s\" value=\"0s\"/><timept time=\"1s\" value=\"10s\"/><timept time=\"5s\" value=\"20s\"/>"
            : "<timept time=\"0s\" value=\"20s\"/><timept time=\"1s\" value=\"10s\"/><timept time=\"5s\" value=\"0s\"/>";
        var clip = XmlLite.Parse("<asset-clip><timeMap>" + points + "</timeMap></asset-clip>", InterchangeLimits.Default);
        Assert.Equal(Time.FromSeconds(elapsed), FcpxmlTime.ParentElapsed(clip, Time.FromSeconds(source)));
    }

    [Fact]
    public void Project_in_second_event_wins_over_resource_sequence()
    {
        string xml = Xml("<asset-clip ref=\"a\" duration=\"10s\"/>", "<event name=\"Vacío\"/>",
            "<media id=\"comp\"><sequence format=\"f\" duration=\"5s\"><spine><asset-clip ref=\"a\" duration=\"5s\"/></spine></sequence></media>");
        Assert.Equal(Time.FromSeconds(10), Assert.Single(Assert.Single(Parse(xml).Sequence.VideoTracks).Clips).Duration);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void Only_primary_clips_advance_the_storyline_cursor(int lane)
    {
        string xml = Xml($"<asset-clip ref=\"a\" duration=\"10s\"/><asset-clip ref=\"a\" lane=\"{lane}\" offset=\"5s\" duration=\"1s\"/><asset-clip ref=\"a\" duration=\"2s\"/>");
        Clip last = Parse(xml).Sequence.VideoTracks.SelectMany(t => t.Clips).Single(c => c.Duration == Time.FromSeconds(2));
        Assert.Equal(Time.FromSeconds(lane == 0 ? 6 : 10), last.Start);
    }

    private static string Xml(string spine, string events = "", string resources = "") => $$"""
        <fcpxml version="1.10"><resources><format id="f" frameDuration="1/25s" width="1920" height="1080"/>
        <asset id="a" name="Plano" start="0s" duration="200s" hasVideo="1" format="f"><media-rep kind="original-media" src="file:///C:/Medios/Plano.mov"/></asset>
        {{resources}}</resources><library>{{events}}<event><project name="Real"><sequence format="f" duration="20s"><spine>{{spine}}</spine></sequence></project></event></library></fcpxml>
        """;

    private static InterchangeResult Parse(string xml) => InterchangeFiles.Parse(xml, InterchangeFormat.Fcpxml, null,
        new Project { Id = "target" }, null, new InterchangeOptions(), new SequentialIdGenerator());
}
