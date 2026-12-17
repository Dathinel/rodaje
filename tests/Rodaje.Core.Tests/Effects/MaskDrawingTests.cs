using System.Numerics;
using Rodaje.Core.Effects;

namespace Rodaje.Core.Tests.Effects;

public sealed class MaskDrawingTests
{
    [Fact]
    public void Fitting_a_flat_stroke_preserves_image_coordinates_tangents_and_weights()
    {
        MaskVertex[] image =
        [
            new(new Vector2(0.125f, 0.5f), Vector2.Zero, new Vector2(0.5f, 0.25f), 0.125f),
            new(new Vector2(0.875f, 0.5f), new Vector2(-0.25f, 0.125f), Vector2.Zero, 2f),
        ];
        var fit = MaskPath.Fit(image);
        Assert.Equal(0.5, fit.X);
        Assert.Equal(0.5, fit.Y);
        Assert.Equal(0.75, fit.Width);
        Assert.True(fit.Height > 0);
        var scale = new Vector2((float)fit.Width, (float)fit.Height);
        for (int i = 0; i < image.Length; i++)
        {
            MaskVertex v = fit.Vertices[i];
            Assert.InRange(Vector2.Distance(image[i].Point, new Vector2(0.5f) + (v.Point * scale)), 0, 1e-6f);
            Assert.InRange(Vector2.Distance(image[i].In, v.In * scale), 0, 1e-6f);
            Assert.InRange(Vector2.Distance(image[i].Out, v.Out * scale), 0, 1e-6f);
            Assert.Equal(image[i].Weight, v.Weight);
        }

        var empty = MaskPath.Fit([]);
        Assert.Empty(empty.Vertices);
        Assert.Equal(MaskSpec.Default.Width, empty.Width);
        Assert.Equal(MaskSpec.Default.Y, empty.Y);
    }

    [Fact]
    public void A_closed_stroke_discards_the_duplicate_endpoint_but_an_open_stroke_preserves_both_corners()
    {
        Vector2[] square = [Vector2.Zero, Vector2.UnitX, Vector2.One, Vector2.UnitY, Vector2.Zero];
        MaskVertex[] loop = MaskGeometry.SmoothStroke(square, 1920, 1080, true);
        Assert.Equal(square[..4], loop.Select(v => v.Point));
        Assert.All(loop, v => Assert.False(v.IsCorner));
        MaskVertex[] pen = MaskGeometry.SmoothStroke(square, 1920, 1080, false);
        Assert.Equal(square, pen.Select(v => v.Point));
        Assert.True(pen[0].IsCorner);
        Assert.True(pen[^1].IsCorner);
        Assert.False(pen[1].IsCorner);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_long_pen_stroke_fits_the_vertex_budget_and_keeps_the_endpoints(double tolerance)
    {
        Vector2[] zigzag = [.. Enumerable.Range(0, 301).Select(i => new Vector2(i / 300f, i % 2))];
        MaskVertex[] pen = MaskGeometry.SmoothStroke(zigzag, 1200, 720, false, tolerance);
        Assert.InRange(pen.Length, 2, MaskPath.MaxVertices);
        Assert.Equal(zigzag[0], pen[0].Point);
        Assert.Equal(zigzag[^1], pen[^1].Point);
        var path = MaskGeometry.FromStroke(zigzag, tolerance / 1000);
        Assert.InRange(path.Points.Length, 2, MaskGeometry.MaxPathPoints);
        Assert.Equal(new Vector2(-0.5f, -0.5f), path.Points[0]);
        Assert.Equal(new Vector2(0.5f, -0.5f), path.Points[^1]);
    }

    [Fact]
    public void Two_points_make_an_open_stroke_but_not_a_freehand_polygon()
    {
        Assert.Equal(2, MaskGeometry.SmoothStroke([Vector2.Zero, Vector2.One], 0, 0, false).Length);
        Assert.Throws<ArgumentException>(() => MaskGeometry.FromStroke([Vector2.Zero, Vector2.One]));
    }

    [Fact]
    public void Repeated_neighbors_do_not_produce_invalid_tangents_or_split_open_endpoints()
    {
        MaskVertex[] stroke = MaskPath.Smooth([Vector2.Zero, Vector2.One, Vector2.Zero], false);
        Assert.All(stroke, v => Assert.True(v.IsCorner));
        MaskVertex smooth = MaskPath.Toggle(stroke, 1, false);
        Assert.False(smooth.IsCorner);
        Assert.Equal(-smooth.In, smooth.Out);
        Assert.True(float.IsFinite(smooth.Out.X));
        Assert.Equal(stroke, MaskPath.Split(stroke, 2, 0.5f, false));
        Assert.Null(MaskShapeTrack.Parse("0@0,0;1,1|5@0,0"));
    }

    [Fact]
    public void Small_flatten_buffers_preserve_corners_or_report_no_geometry_without_overwriting_output()
    {
        MaskVertex[] ellipse = MaskPath.Ellipse();
        var points = new Vector3[4];
        Assert.Equal(4, MaskPath.Flatten(ellipse, true, 4096, 2160, points, 0.001f));
        Assert.Equal(ellipse.Select(v => new Vector3(v.Point, v.Weight)), points);
        var snapshot = points.ToArray();
        Assert.Equal(0, MaskPath.Flatten(ellipse, true, 4096, 2160, points.AsSpan(0, 3)));
        Assert.Equal(0, MaskPath.Flatten(ellipse, true, 4096, 2160, points.AsSpan(0, 1)));
        Assert.Equal(snapshot, points);
    }

    [Theory]
    [InlineData(MaskShape.Path)]
    [InlineData(MaskShape.Bezier)]
    [InlineData(MaskShape.Stroke)]
    public void Missing_contours_honor_opacity_and_inversion_without_clipping_the_layer(MaskShape shape)
    {
        MaskSpec spec = MaskSpec.Default with { Shape = shape, Opacity = 0.375 };
        Assert.Equal(0.375, MaskGeometry.Factor(spec, 1, 1, 320, 180));
        Assert.Equal(0, MaskGeometry.Factor(spec with { Invert = true }, 1, 1, 320, 180));
    }
}
