using System.Numerics;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Crop = Rodaje.Core.Model.BuiltInEffects.CropParameters;
using Curves = Rodaje.Core.Model.BuiltInEffects.CurvesOptions;
using Transform = Rodaje.Core.Model.BuiltInEffects.TransformParameters;

namespace Rodaje.Core.Tests.Effects;

public sealed class VisualAdjustmentDeliveryTests
{
    [Fact]
    public void Animated_crop_uses_source_time_and_invalid_viewport_input_does_not_reset_the_edit()
    {
        var crop = new EffectInstance
        {
            Type = BuiltInEffects.Crop,
            Parameters = new(StringComparer.Ordinal)
            {
                [Crop.Left] = new Parameter
                {
                    Keyframes = [new Keyframe(Time.FromSeconds(2), 0.1), new Keyframe(Time.FromSeconds(4), 0.5)],
                },
                [Crop.Right] = new Parameter { Value = 0.2 },
            },
        };
        CropRect at = CropGeometry.Evaluate(crop, Time.FromSeconds(3));
        Assert.Equal(0.3, at.Left, 8);
        Assert.Equal(0.5, at.Width, 8);
        Assert.Equal(1, at.Height);
        Assert.Equal(at, CropGeometry.FitAspect(at, 9.0 / 16, 1920, 0));
        Assert.Equal(at, CropGeometry.FitAspect(at, double.NaN, 1920, 1080));
        Assert.Equal(at, CropGeometry.Drag(at, CropGrip.Body, double.NaN, 1, null, 1920, 1080));
        Assert.Equal(at, CropGeometry.Drag(at, CropGrip.None, 1, 1, null, 1920, 1080));
        CropRect vertical = CropGeometry.FitAspect(at, 9.0 / 16, 1920, 1080);
        // Cada borde se guarda con cinco decimales. Entre los dos pueden diferir hasta 0,00001 del ancho.
        Assert.Equal(1, vertical.Height);
        Assert.InRange(Math.Abs(vertical.Width * 1920 - 1080 * (9.0 / 16)), 0, 1920 * 0.00001);
    }

    [Fact]
    public void Coincident_tracking_points_fall_back_to_translation_and_collapsed_quads_are_not_inverted()
    {
        var tracked = new Vector2(14, 20);
        Homography moved = Homography.SimilarityFrom(tracked, tracked, new Vector2(40, 18), new Vector2(42, 19));
        Assert.Equal(Homography.Translation(26, -2), moved);
        Assert.Equal((31.5, 8.5), moved.Apply(5.5, 10.5));
        Assert.Equal(Homography.Identity, moved.Inverse()!.Value.After(moved));
        Vector2[] square = [Vector2.Zero, Vector2.UnitX, Vector2.One, Vector2.UnitY];
        Vector2[] collapsed = [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero];
        Assert.Throws<ArgumentException>(() => Homography.FromQuads(square, square.AsSpan(0, 3)));
        Assert.Null(Homography.FromQuads(collapsed, square));
        Assert.Null(Homography.FromQuads(square, collapsed));
        Assert.Null(Homography.Similarity(0, 0, 2, 3).Inverse());
    }

    [Fact]
    public void Hue_settings_survive_save_and_reload_with_an_unbroken_seam_and_distinct_luma_endpoints()
    {
        HueCurve color = HueCurve.From([new(0, 0.25f), new(0.5f, 0.4f), new(1, 0.75f)], periodic: true);
        Assert.Equal([new Vector2(0, 0.75f), new Vector2(0.5f, 0.4f)], color.Points);
        Assert.Equal("0,0.75;0.5,0.4", color.Format());
        var options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Curves.Red] = "0,0;1,1", [Curves.HueHue] = color.Format(),
            [Curves.HueSaturation] = "0.1,0.25", [Curves.LumaSaturation] = "0,0;1,1",
        };
        string key = ToneCurve.Key(options);
        Assert.Equal("|0,0;1,1|||0,0.75;0.5,0.4|0.1,0.25|0,0;1,1", key);
        Assert.True(ToneCurve.HasHueCurves(key));
        var curves = ToneCurve.HueCurves(key);
        Assert.Equal(color.Points, curves.HueHue.Points);
        Assert.Equal(0.25, curves.HueSaturation.Evaluate(0.95));
        float[] table = ToneCurve.HueTable(key);
        Assert.Equal(table[0], table[^3]);
        Assert.Equal(0.25f, table[^2]);
        Assert.Equal(0f, table[2]);
        Assert.Equal(1f, table[^1]);
        Assert.False(ToneCurve.HasHueCurves(null));
        Assert.False(ToneCurve.HasHueCurves("||||0.5,0.5|bad|"));
    }

    [Theory]
    [InlineData("Sin coordenadas")]
    [InlineData("0,0.2;1,")]
    [InlineData("no,0.8")]
    [InlineData("0.45,0.5")]
    public void Malformed_and_neutral_curves_are_serialized_without_a_color_change(string saved)
    {
        HueCurve restored = HueCurve.Parse(saved, periodic: true);
        Assert.True(restored.IsNeutral);
        Assert.Equal(0.5, restored.Evaluate(0.8));
        Assert.Empty(restored.Format());
    }

    [Fact]
    public void Incomplete_or_single_pixel_mattes_do_not_create_degenerate_bezier_paths()
    {
        Assert.Empty(MaskContour.Trace([255, 255, 255], 2, 2, minArea: 1));
        Assert.Empty(MaskContour.Trace([255, 0, 0, 0], 2, 2, minArea: 1));
        Assert.Empty(MaskContour.Trace([255, 255, 0, 0], 2, 2, minArea: 1));
        Assert.Empty(MaskContour.Trace([255, 255, 255, 255], 2, 2, tolerance: 4, minArea: 1));
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.0)]
    public void A_jagged_cutout_is_simplified_to_the_editable_vertex_budget_and_keeps_its_extent(double tolerance)
    {
        const int Width = 640, Height = 28;
        byte[] mask = new byte[Width * Height];
        for (int x = 2; x < Width - 2; x++)
        {
            for (int y = 2 + x % 2; y < Height - 2; y++)
            {
                mask[y * Width + x] = 255;
            }
        }

        MaskVertex[] contour = MaskContour.Trace(mask, Width, Height, tolerance: tolerance);
        Assert.InRange(contour.Length, 4, MaskPath.MaxVertices);
        Assert.True(contour.Min(v => v.Point.X) < 0.02);
        Assert.True(contour.Max(v => v.Point.X) > 0.98);
        Assert.True(contour.Max(v => v.Point.Y) - contour.Min(v => v.Point.Y) > 0.75);
    }

    [Fact]
    public void Legacy_clips_can_be_normalized_even_if_an_earlier_clip_entry_is_missing()
    {
        var x = new Parameter { Value = EffectRegistry.MaxOffset * 2 };
        var effect = new EffectInstance
        {
            Type = BuiltInEffects.Transform, Parameters = new(StringComparer.Ordinal) { [Transform.X] = x },
        };
        var track = new Track { Clips = [null!, new Clip { Effects = [effect] }] };
        var project = new Project { Sequences = [new Sequence { VideoTracks = [track] }] };
        Assert.Equal(1, ParameterLimits.Normalize(project));
        Assert.Equal(EffectRegistry.MaxOffset, x.Value);
        Assert.Equal(0, ParameterLimits.Normalize(project));
    }

    [Fact]
    public void Grain_has_a_separate_frame_time_slot_and_an_unknown_motion_preset_is_rejected()
    {
        EffectDefinition grain = EffectRegistry.Find(BuiltInEffects.Grain)!;
        Assert.True(grain.UsesTime);
        Assert.Equal(5, grain.TimeSlot);
        Assert.All(grain.Parameters, p => Assert.True(p.Slot < grain.TimeSlot));
        Assert.Throws<ArgumentException>(() => MotionPresets.Build("uninstalled", 1920, 1080, 4, MotionBase.Default));
    }
}
