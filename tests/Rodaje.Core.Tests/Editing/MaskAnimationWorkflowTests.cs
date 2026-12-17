using System.Numerics;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Editing.Trimming;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;
using O = Rodaje.Core.Model.BuiltInEffects.MaskOptions;
using T = Rodaje.Core.Model.BuiltInEffects.TransformParameters;

namespace Rodaje.Core.Tests.Editing;

public sealed class MaskAnimationWorkflowTests
{
    private static TrimFixture Fixture() => new TrimFixture().Add("v1", "v", "m2", 0, 200, 0);

    [Fact]
    public void Duplicating_an_animated_mask_preserves_the_original_when_freezing_the_copy()
    {
        TrimFixture f = Fixture();
        var undo = new UndoStack(f.Project);
        MaskVertex[] initial = MaskPath.Rectangle();
        undo.Execute(Edits.AddVertexMask("seq", "v", MaskShape.Bezier, 0.5, 0.5, 0.5, 0.5, initial));
        string id = f.Clip("v").Effects[0].Id;
        undo.Execute(Edits.SetMaskShapeKey("seq", "v", id, F(0)));
        MaskVertex[] end = [.. initial.Select(v => v with { Point = v.Point * 0.5f })];
        undo.Execute(Edits.SetMaskVertices("seq", "v", id, end, F(100)));
        undo.Execute(Edits.DuplicateMask("seq", "v", id));
        EffectInstance Original() => f.Clip("v").Effects[0];
        EffectInstance Copy() => f.Clip("v").Effects[1];
        string copyId = Copy().Id;
        Assert.NotEqual(id, copyId);
        Assert.Equal(Original().Options[O.Name] + " (copia)", Copy().Options[O.Name]);
        Assert.NotSame(Original().Parameters, Copy().Parameters);
        Assert.Equal(MaskGeometry.ShapeText(Original()), MaskGeometry.ShapeText(Copy()));
        MaskVertex[] middle = MaskGeometry.Vertices(Original(), F(50));
        undo.Execute(Edits.ClearMaskShapeKeys("seq", "v", copyId, F(50)));
        Assert.False(MaskGeometry.IsShapeAnimated(Copy()));
        Assert.True(MaskGeometry.IsShapeAnimated(Original()));
        Assert.Equal(middle, MaskGeometry.Vertices(Copy(), F(0)));
        Assert.Equal(middle, MaskGeometry.Vertices(Copy(), F(100)));
        Assert.Equal(end, MaskGeometry.Vertices(Original(), F(100)));
        Assert.Empty(ModelValidator.Validate(f.Project));
        undo.Undo();
        Assert.True(MaskGeometry.IsShapeAnimated(Copy()));
        undo.Undo();
        Assert.Equal(id, Assert.Single(f.Clip("v").Effects).Id);
    }

    [Fact]
    public void Invalid_mask_operations_do_not_add_effects_or_damage_the_existing_shape()
    {
        TrimFixture f = Fixture();
        var undo = new UndoStack(f.Project);
        foreach (MaskShape shape in new[] { MaskShape.Image, MaskShape.Bezier, MaskShape.Stroke, MaskShape.Path })
        {
            Assert.Throws<EditException>(() => undo.Execute(Edits.AddMask("seq", "v", shape)));
        }

        Assert.Throws<EditException>(() => undo.Execute(Edits.AddVertexMask("seq", "v", MaskShape.Rectangle, 0.5, 0.5, 0.5, 0.5, MaskPath.Rectangle())));
        Assert.Empty(f.Clip("v").Effects);
        undo.Execute(Edits.AddMask("seq", "v", MaskShape.Rectangle));
        string id = f.Clip("v").Effects[0].Id;
        Assert.Throws<EditException>(() => undo.Execute(Edits.SetMaskVertices("seq", "v", id, MaskPath.Rectangle(), F(2))));
        Assert.Throws<EditException>(() => undo.Execute(Edits.SetMaskShapeKey("seq", "v", id, F(10))));
        Assert.Throws<EditException>(() => undo.Execute(Edits.RemoveMaskShapeKey("seq", "v", id, F(10))));
        Assert.Null(MaskGeometry.ShapeText(Assert.Single(f.Clip("v").Effects)));
        Assert.Empty(ModelValidator.Validate(f.Project));
    }

    [Fact]
    public void Converting_a_freehand_path_keeps_its_corners_and_rejects_a_second_conversion()
    {
        TrimFixture f = Fixture();
        var undo = new UndoStack(f.Project);
        Vector2[] triangle = [new(-0.5f, 0), new(0, 0.5f), new(0.5f, 0)];
        undo.Execute(Edits.AddMask("seq", "v", MaskShape.Path, 0.4, 0.6, 0.25, 0.5, triangle));
        EffectInstance Mask() => f.Clip("v").Effects[0];
        string id = Mask().Id;
        Assert.Equal(MaskGeometry.FormatPath(triangle), MaskGeometry.ShapeText(Mask()));
        undo.Execute(Edits.ConvertMaskToBezier("seq", "v", id, F(20), 1));
        MaskVertex[] vertices = MaskGeometry.Vertices(Mask(), F(20));
        Assert.Equal(triangle, vertices.Select(v => v.Point));
        Assert.All(vertices, v => Assert.True(v.IsCorner));
        Assert.Equal(MaskShape.Bezier, MaskGeometry.Evaluate(Mask(), F(20)).Shape);
        Assert.Throws<EditException>(() => undo.Execute(Edits.ConvertMaskToBezier("seq", "v", id, F(20), 1)));
        undo.Undo();
        Assert.Equal(MaskShape.Path, MaskGeometry.Evaluate(Mask(), F(20)).Shape);
    }

    [Fact]
    public void Tracking_keeps_a_bend_and_a_change_of_vertex_count_even_when_box_positions_are_linear()
    {
        TrimFixture f = Fixture();
        var undo = new UndoStack(f.Project);
        MaskVertex[] square = MaskPath.Rectangle();
        MaskVertex[] bent = [.. square];
        bent[0] = bent[0] with { Out = new Vector2(0.25f, 0) };
        MaskVertex[] triangle = square[..3];
        undo.Execute(Edits.AddVertexMask("seq", "v", MaskShape.Bezier, 0.5, 0.5, 0.5, 0.5, square));
        EffectInstance Mask() => f.Clip("v").Effects[0];
        string id = Mask().Id;
        undo.Execute(Edits.ApplyMaskTrack("seq", "v", id, [], MaskTrackParts.Shape));
        Assert.False(MaskGeometry.IsShapeAnimated(Mask()));
        MaskTrackKey Key(int index, MaskVertex[] shape) => new(F(index), 0.5, 0.5, 0.5, 0.5, 0, shape);
        undo.Execute(Edits.ApplyMaskTrack("seq", "v", id,
            [Key(40, square), Key(0, square), Key(10, bent), Key(20, square), Key(30, triangle)], MaskTrackParts.Shape));
        Assert.Equal(bent, MaskGeometry.Vertices(Mask(), F(10)));
        Assert.Equal(triangle, MaskGeometry.Vertices(Mask(), F(30)));
        Assert.Equal(square, MaskGeometry.Vertices(Mask(), F(40)));
        Assert.Empty(ModelValidator.Validate(f.Project));
    }

    [Theory]
    [InlineData(MaskShape.Bezier)]
    [InlineData(MaskShape.Stroke)]
    public void A_change_in_feather_or_pen_weight_survives_reduction_of_tracking_keys(MaskShape shape)
    {
        TrimFixture f = Fixture();
        var undo = new UndoStack(f.Project);
        MaskVertex[] vertices = MaskPath.Rectangle();
        undo.Execute(Edits.AddVertexMask("seq", "v", shape, 0.5, 0.5, 0.5, 0.5, vertices));
        EffectInstance Mask() => f.Clip("v").Effects[0];
        MaskTrackKey Key(int index, float weight)
        {
            MaskVertex[] frame = [.. vertices];
            frame[0] = frame[0] with { Weight = weight };
            return new MaskTrackKey(F(index), 0.5, 0.5, 0.5, 0.5, 0, frame);
        }

        undo.Execute(Edits.ApplyMaskTrack("seq", "v", Mask().Id,
            [Key(0, 1), Key(10, 1.5f), Key(20, 2), Key(40, 1)], MaskTrackParts.Shape));
        var track = Assert.IsType<MaskShapeTrack>(MaskShapeTrack.Parse(MaskGeometry.ShapeText(Mask())));
        Assert.Equal([F(0), F(20), F(40)], track.Keys().Select(k => k.Time));
        Assert.Equal(2f, track.Evaluate(F(20))[0].Weight);
        Assert.Equal(1.5f, track.Evaluate(F(30))[0].Weight, 5);
        Assert.Equal(1f, track.Evaluate(F(20))[1].Weight);
        Assert.Empty(ModelValidator.Validate(f.Project));
        undo.Undo();
        Assert.False(MaskGeometry.IsShapeAnimated(Mask()));
    }

    [Fact]
    public void A_single_usable_reframing_key_sets_a_static_pose_and_an_empty_set_resets_it()
    {
        TrimFixture f = Fixture();
        var undo = new UndoStack(f.Project);
        undo.Execute(Edits.SetTransformKeys("seq", "v", [new(F(200), 100, 100, 2), new(F(50), 12, -6, 1.5)]));
        EffectInstance Transform() => Assert.Single(f.Clip("v").Effects);
        Assert.Equal(12, Transform().Parameters[T.X].Value);
        Assert.Equal(-6, Transform().Parameters[T.Y].Value);
        Assert.Equal(1.5, Transform().Parameters[T.Scale].Value);
        Assert.Empty(Transform().Parameters[T.X].Keyframes);
        undo.Execute(Edits.SetTransformKeys("seq", "v", []));
        Assert.Equal(0, Transform().Parameters[T.X].Value);
        Assert.Equal(1, Transform().Parameters[T.Scale].Value);
        undo.Undo();
        Assert.Equal(1.5, Transform().Parameters[T.Scale].Value);
        Assert.Empty(ModelValidator.Validate(f.Project));
    }
}
