using System.Text;
using Rodaje.Core.Interchange;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

public sealed class InterchangeFileDeliveryTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);

    private static Project Documentary()
    {
        var camera = new MediaRef
        {
            Id = "cam", Path = Path.Combine("Medios", "Entrevista 01.mov"), Name = "Entrevista 01",
            Duration = S(30), HasVideo = true, Width = 1920, Height = 1080, FrameRate = Rational.Fps25,
            HasAudio = true, AudioChannels = 2, SampleRate = 48000,
        };
        var picture = new Clip { Id = "p1", MediaId = "cam", SourceIn = S(2), SourceOut = S(5) };
        var sound = new Clip { Id = "a1", MediaId = "cam", SourceIn = S(1), SourceOut = S(8) };
        var cutaway = new Clip { Id = "p2", MediaId = "cam", SourceIn = S(12), SourceOut = S(14) };
        var main = new Sequence
        {
            Id = "s", Name = "Entrevista", FrameRate = Rational.Fps25,
            VideoTracks =
            [
                new Track { Id = "v1", Name = "Principal", Kind = TrackKind.Video, Clips = [picture] },
                new Track { Id = "v2", Name = "Vacía", Kind = TrackKind.Video },
                new Track { Id = "v3", Name = "Detalle", Kind = TrackKind.Video, Clips = [cutaway] },
            ],
            AudioTracks = [new Track { Id = "a", Name = "Entrevista", Kind = TrackKind.Audio, Clips = [sound] }],
        };
        return new Project { Name = "Rodaje", Id = "p", Sequences = [main], Media = [camera] };
    }

    [Theory]
    [InlineData(InterchangeFormat.Edl, ".edl")]
    [InlineData(InterchangeFormat.Fcpxml, ".fcpxml")]
    [InlineData(InterchangeFormat.Otio, ".otio")]
    public void Delivery_of_only_the_third_camera_matches_preview_and_reopens_in_another_project(InterchangeFormat format, string extension)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("rodaje-entrega-");
        try
        {
            string path = Path.Combine(folder.FullName, "Día 1.versión 2" + extension.ToUpperInvariant());
            Assert.Equal(format, InterchangeFiles.FormatOf(path));
            Assert.Equal(extension, InterchangeFiles.Extension(format));
            Project source = Documentary();
            Sequence main = source.Sequences[0];
            var options = new InterchangeOptions { VideoTracks = [2], IncludeAudio = false, FrameRate = Rational.Fps25 };
            InterchangeReport preview = InterchangeFiles.Preview(source, main, format, options);
            Assert.Empty(folder.EnumerateFiles());
            var delivered = new InterchangeReport();
            Assert.Equal(path, Assert.Single(InterchangeFiles.Write(path, source, main, folder.FullName, format, options, delivered)));
            Assert.Equal(preview.Issues, delivered.Issues);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
            Assert.Equal(Assert.Single(InterchangeFiles.Serialize(source, main, folder.FullName, format, options, new InterchangeReport())).Text,
                new UTF8Encoding(false, true).GetString(bytes));

            var target = new Project { Id = "destination" };
            InterchangeResult imported = InterchangeFiles.Read(path, target, null, options, new SequentialIdGenerator());
            Assert.Empty(target.Sequences);
            Assert.Empty(target.Media);
            Assert.Empty(imported.Sequence.AudioTracks.SelectMany(t => t.Clips));
            Clip clip = Assert.Single(imported.Sequence.VideoTracks.SelectMany(t => t.Clips));
            Assert.Equal(S(12), clip.SourceIn);
            Assert.Equal(S(2), clip.Duration);
            Assert.Equal(Rational.Fps25, imported.Sequence.FrameRate);
            Assert.Equal(3, main.VideoTracks.Count);
            Assert.Single(main.AudioTracks);
            Assert.False(Path.IsPathFullyQualified(source.Media[0].Path));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Edl_omits_empty_tracks_and_keeps_the_original_track_number_in_the_filename()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("rodaje-edl-");
        try
        {
            string path = Path.Combine(folder.FullName, "Corte.edl");
            Project source = Documentary();
            var options = new InterchangeOptions { LongReelNames = true, IncludeAudio = false, FrameRate = Rational.Fps25 };
            IReadOnlyList<string> written = InterchangeFiles.Write(path, source, source.Sequences[0], folder.FullName,
                InterchangeFormat.Edl, options, new InterchangeReport());
            Assert.Equal(["Corte.edl", "Corte_V3.edl"], written.Select(p => Path.GetFileName(p)));
            Assert.False(File.Exists(Path.Combine(folder.FullName, "Corte_V2.edl")));
            var ids = new SequentialIdGenerator();
            var target = new Project { Id = "destination" };
            InterchangeResult first = InterchangeFiles.Read(written[0], target, null, options, ids);
            target.Media.AddRange(first.Media);
            target.Sequences.Add(first.Sequence);
            MediaRef shorter = Assert.Single(first.Media);
            Assert.Equal(S(5), shorter.Duration);
            InterchangeResult second = InterchangeFiles.Read(written[1], target, null, options, ids);
            Assert.Equal(S(2), Assert.Single(first.Sequence.VideoTracks[0].Clips).SourceIn);
            Clip detail = Assert.Single(second.Sequence.VideoTracks[0].Clips);
            Assert.Equal(S(12), detail.SourceIn);
            Assert.Equal(S(14), detail.SourceOut);
            MediaRef longer = Assert.Single(second.Media);
            Assert.Equal(longer.Id, detail.MediaId);
            Assert.Equal(S(14), longer.Duration);
            Assert.Equal(shorter.Path, longer.Path);
            Assert.NotEqual(shorter.Id, longer.Id);
            Assert.Equal(S(5), shorter.Duration);
            Assert.Equal(shorter.Id, first.Sequence.VideoTracks[0].Clips[0].MediaId);
            target.Media.Add(longer);
            target.Sequences.Add(second.Sequence);
            InterchangeResult repeated = InterchangeFiles.Read(written[1], target, null, options, ids);
            Assert.Empty(repeated.Media);
            Clip repeatedDetail = Assert.Single(repeated.Sequence.VideoTracks[0].Clips);
            Assert.Equal(longer.Id, repeatedDetail.MediaId);
            Assert.Equal(detail.SourceOut, repeatedDetail.SourceOut);
            Assert.Equal(S(5), shorter.Duration);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Byte_limit_is_checked_before_decoding_a_multibyte_filename_and_exact_size_is_accepted()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("rodaje-tamaño-");
        try
        {
            string path = Path.Combine(folder.FullName, "Plano.fcpxml");
            const string text = """
                <fcpxml><resources><asset id="a" name="Páramo" hasVideo="1" duration="8s">
                  <media-rep src="Medios/Páramo.mov"/>
                </asset></resources><sequence name="Edición"><spine><asset-clip ref="a" duration="2s"/></spine></sequence></fcpxml>
                """;
            File.WriteAllText(path, text, new UTF8Encoding(false));
            long bytes = new FileInfo(path).Length;
            Assert.True(bytes > text.Length);
            var options = new InterchangeOptions { Limits = InterchangeLimits.Default with { MaxFileBytes = bytes - 1 } };
            var target = new Project { Id = "project" };
            var ids = new SequentialIdGenerator();
            var error = Assert.Throws<InterchangeException>(() => InterchangeFiles.Read(path, target, null, options, ids));
            Assert.Contains("Plano.fcpxml", error.Message, StringComparison.Ordinal);
            Assert.Empty(target.Sequences);
            options.Limits = options.Limits with { MaxFileBytes = bytes };
            InterchangeResult result = InterchangeFiles.Read(path, target, null, options, ids);
            Assert.Equal(Path.Combine(folder.FullName, "Medios", "Páramo.mov"), Assert.Single(result.Media).Path);
            Assert.Equal("Edición", result.Sequence.Name);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Unsupported_extension_is_rejected_without_trying_to_open_a_file()
    {
        const string name = "Corte.fcpxml.bak";
        Assert.Null(InterchangeFiles.FormatOf(name));
        var error = Assert.Throws<InterchangeException>(() =>
            InterchangeFiles.Read(name, new Project(), null, new InterchangeOptions(), new SequentialIdGenerator()));
        Assert.Contains(name, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Merging_reports_groups_repeated_losses_by_severity_but_retains_each_timed_location()
    {
        var import = new InterchangeReport();
        import.Add(new InterchangeIssue(IssueSeverity.Info, IssueKind.Rounding, null, "", null, "Tasa normalizada."));
        var delivery = new InterchangeReport();
        delivery.Add(IssueSeverity.Lost, IssueKind.Title, "Título omitido.", "Fin", "c2", S(7));
        delivery.Add(IssueSeverity.Approximate, IssueKind.Transition, "Fundido.", "Corte", time: S(4));
        delivery.Add(IssueSeverity.Lost, IssueKind.Title, "Título omitido.", "Inicio", "c1", S(1));
        import.AddRange(delivery);
        Assert.Equal(["Perdido (2): Título omitido.", "Aproximado: Fundido.", "Info: Tasa normalizada."], import.Summary());
        Assert.Equal(["Info: Tasa normalizada.", "1  Perdido: «Inicio» Título omitido.",
            "4  Aproximado: «Corte» Fundido.", "7  Perdido: «Fin» Título omitido."],
            import.ToText(t => FormattableString.Invariant($"{t.ToSeconds()}")).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(3, delivery.Issues.Count);
    }
}
