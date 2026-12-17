using System.Text.Json;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Model.ModelSamples;

namespace Rodaje.Core.Tests.Model;

public sealed class EditorialValidationTests
{
    [Theory]
    [InlineData(null, "Revisar el corte")]
    [InlineData("  ", "Revisar el corte")]
    [InlineData("Ana\nRuiz", "Revisar el corte")]
    [InlineData("Ana", null)]
    [InlineData("Ana", " ")]
    public void A_resolved_review_requires_an_author_and_text(string? author, string? note)
    {
        Project project = ValidProject();
        var marker = new Marker { Id = "revision", Time = Sec(3), Name = "Revisión", Note = note, ReviewAuthor = author, ReviewResolved = true };
        project.Sequences[0].Markers.Add(marker);
        Assert.Contains("autor válido", Assert.Single(ModelValidator.Validate(project)), StringComparison.Ordinal);

        marker.Note = "Revisar el corte";
        marker.ReviewAuthor = new string('a', Marker.MaxAuthorLength);
        Assert.Empty(ModelValidator.Validate(project));
        marker.ReviewAuthor += "b";
        Assert.Contains("autor válido", Assert.Single(ModelValidator.Validate(project)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, false, 1)]
    [InlineData(false, false, false, 0)]
    [InlineData(true, true, false, 0)]
    [InlineData(true, false, true, 0)]
    public void A_still_image_has_no_audio_timing_or_frame_rate(bool video, bool audio, bool rate, int seconds)
    {
        Project project = ValidProject();
        var image = new MediaRef { Id = "foto", Name = "Portada", Path = "portada.png", IsStillImage = true, HasVideo = true };
        project.Media.Add(image);
        Assert.Empty(ModelValidator.Validate(project));
        image.HasVideo = video;
        image.HasAudio = audio;
        image.Duration = Sec(seconds);
        image.FrameRate = rate ? Rational.Fps30 : null;
        Assert.Contains(ModelValidator.Validate(project), m => m.Contains("imagen fija «foto»", StringComparison.Ordinal));
    }

    [Fact]
    public void Transitions_need_a_matching_track_and_reproducible_easing()
    {
        Project project = ValidProject();
        Track track = project.Sequences[0].VideoTracks[0];
        track.Clips[1].Start = Sec(10);
        var fade = new TransitionInstance { Id = "fundido", Type = BuiltInTransitions.Crossfade, From = "c1", To = "c2", Duration = Sec(1) };
        track.Transitions.Add(fade);
        Assert.Empty(ModelValidator.Validate(project));
        Assert.Equal(0, fade.Eased(-0.5));
        Assert.Equal(0.25, fade.Eased(0.25));
        Assert.Equal(1, fade.Eased(1.5));

        fade.Type = BuiltInTransitions.AudioPower;
        fade.Alignment = (TransitionAlignment)99;
        fade.Curve = (Interpolation)99;
        fade.Ease = new BezierEase(-1, 0, 1, 1);
        var errors = ModelValidator.Validate(project);
        Assert.Contains(errors, m => m.Contains("alineación desconocida", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("curva desconocida", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("curva Bézier", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("es de audio y la pista no", StringComparison.Ordinal));
    }

    [Fact]
    public void Template_accepts_scalar_fields_and_font_settings_and_reports_bad_layers_individually()
    {
        Project project = ValidProject();
        Clip clip = MakeTemplate("titulo", 40, 5);
        project.Sequences[0].VideoTracks[1].Clips.Add(clip);
        GeneratorTemplate template = clip.Generator!.Template!;
        using JsonDocument fields = JsonDocument.Parse(
            """{"size":60.5,"bold":true,"shadow":false,"font":{"weight":400,"family":"Inter","fallback":["Arial"]}}""");
        foreach (JsonProperty field in fields.RootElement.EnumerateObject())
        {
            template.Values[field.Name] = field.Value;
        }

        Assert.Empty(ModelValidator.Validate(project));
        template.Values["nested"] = fields.RootElement;
        template.Name = "Inválido\n";
        template.Layers[0].Style = null!;
        template.Layers[1].X = double.NaN;
        template.Layers.Add(null!);
        var errors = ModelValidator.Validate(project);
        Assert.Contains(errors, m => m.Contains("valor no válido", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("nombre no válido", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("no tiene estilo", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("posición fuera", StringComparison.Ordinal));
        Assert.Contains(errors, m => m.Contains("está vacía", StringComparison.Ordinal));
    }

    [Fact]
    public void Short_titles_share_time_only_with_enabled_animations()
    {
        var generator = new ClipGenerator();
        Assert.Equal(Time.Zero, TitleMotion.InDuration(generator, Sec(1)));
        generator.Style = FullStyle();
        Assert.Equal(Sec(0.4), TitleMotion.InDuration(generator, Sec(1)));
        Assert.Equal(Sec(0.2), TitleMotion.InDuration(generator, Sec(0.35)));
        generator.Edges.Out = false;
        Assert.Equal(Sec(0.35), TitleMotion.InDuration(generator, Sec(0.35)));
        generator.Edges.In = false;
        Assert.Equal(Time.Zero, TitleMotion.InDuration(generator, Sec(1)));
    }

    [Fact]
    public void Clipboard_anchor_respects_spacing_and_handles_and_rejects_stale_selections()
    {
        var firstKey = new Keyframe(Sec(2), 10, Interpolation.Bezier) { SpatialOut = 3, Ease = new BezierEase(0, 0, 1, 1) };
        var to = new Keyframe(Sec(5), 40) { SpatialIn = -8 };
        var position = new Parameter { Keyframes = [firstKey, to] };
        Assert.Throws<ArgumentException>("selectedTimes", () => KeyframeClipboard.Copy(position, []));
        Assert.Throws<ArgumentException>("selectedTimes", () => KeyframeClipboard.Copy(position, [Sec(2), Sec(3)]));

        KeyframeClipboard clipboard = KeyframeClipboard.Copy(position, [Sec(5), Sec(2), Sec(5)]);
        position.Keyframes.Clear();
        Assert.Collection(clipboard.Keys,
            k => Assert.Equal(firstKey with { Time = Time.Zero }, k),
            k => Assert.Equal(to with { Time = Sec(3) }, k));
        Assert.Collection(clipboard.PasteAt(Sec(10)),
            k => Assert.Equal(firstKey with { Time = Sec(10) }, k),
            k => Assert.Equal(to with { Time = Sec(13) }, k));
    }

    [Fact]
    public void Overshoot_depends_on_the_active_segment_and_tangents_must_be_finite()
    {
        Project project = ValidProject();
        Parameter opacity = project.Sequences[0].VideoTracks[0].Clips[0].Effects[0].Parameters["opacity"];
        Keyframe firstKey = opacity.Keyframes[0];
        Keyframe to = opacity.Keyframes[1];
        Assert.False(KeyframeMath.MayOvershoot(firstKey with { SpatialIn = 4 }, to with { SpatialOut = 2 }));
        Assert.True(KeyframeMath.MayOvershoot(firstKey with { Interpolation = Interpolation.Elastic }, to));
        Assert.True(KeyframeMath.MayOvershoot(firstKey with { Interpolation = Interpolation.Bezier, Ease = new BezierEase(0, 0, 1, 2) }, to));
        Assert.True(KeyframeMath.MayOvershoot(firstKey with { SpatialOut = 4 }, to));
        Assert.True(KeyframeMath.MayOvershoot(firstKey, to with { SpatialIn = 2 }));
        opacity.Keyframes[0] = firstKey with { SpatialOut = double.PositiveInfinity };
        opacity.Keyframes[1] = to with { SpatialIn = double.NaN };
        Assert.Equal(2, ModelValidator.Validate(project).Count(m => m.Contains("tangente de trayectoria", StringComparison.Ordinal)));
    }

    [Fact]
    public void Zero_length_paths_and_flat_endpoint_handles_have_finite_positions()
    {
        var x = new Parameter { Keyframes = [new Keyframe(Sec(0), 0), new Keyframe(Sec(1), 10)] };
        Assert.False(MotionPath.TryEvaluate(x, x, Sec(0), out _, out _));
        Assert.False(MotionPath.TryEvaluate(x, x, Sec(1), out _, out _));
        Assert.Equal((4d, 5d), MotionPath.Along(4, 5, 4, 5, 4, 5, 4, 5, 0.6));
        Assert.Equal(-2, MotionPath.Along(0, 0, 0, 0, 10, 0, 10, 0, -0.2).X, 8);
        Assert.Equal(12, MotionPath.Along(0, 0, 0, 0, 10, 0, 10, 0, 1.2).X, 8);
    }
}
