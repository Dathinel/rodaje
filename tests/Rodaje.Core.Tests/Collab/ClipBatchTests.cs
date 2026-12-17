using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;

namespace Rodaje.Core.Tests.Collab;

public sealed class ClipBatchTests
{
    private static Patch Diff(Project before, Project after) =>
        PatchDiff.Create(SharedState.Capture(before), SharedState.Capture(after), new ElementVersions(),
            new PatchHeader("p", 0, "ana", "Mover en grupo"))!;

    [Fact]
    public void Group_move_and_delete_preserve_time_order_and_untouched_clips()
    {
        Project original = ModelSamples.ValidProject();
        Clip untouched = original.Sequences[0].GetClip("c1").Clip;
        Project changed = original.Clone();
        Sequence sequence = changed.Sequences[0];
        (Track v1, Clip first) = sequence.GetClip("c2");
        (Track v2, Clip second) = sequence.GetClip("c3");
        v1.Clips.Remove(first);
        v2.Clips.Remove(second);
        second.Start = ModelSamples.Sec(30);
        v1.Clips.Add(second);
        v2.Clips.Add(first);
        // Los identificadores llegan en orden alfabético, independiente del orden temporal.
        v2.Clips.Insert(0, ModelSamples.MakeClip("z", "m1", 0, 0, 5));
        v2.Clips.Add(ModelSamples.MakeClip("a", "m1", 20, 0, 5));

        Patch patch = Diff(original, changed);
        Assert.Equal(["pista:v1", "pista:v2"], PatchReservations.Required(patch, original));
        Assert.True(PatchApply.TryApply(original, new ElementVersions(), patch).IsAccepted);
        Assert.Equal(SharedState.Capture(changed).Hash, SharedState.Capture(original).Hash);
        Assert.Same(untouched, original.Sequences[0].GetClip("c1").Clip);
        Assert.Equal(["z", "c2", "a"], original.Sequences[0].VideoTracks[1].Clips.Select(c => c.Id));

        v2.Clips.Clear();
        v1.Clips.Remove(second);
        Assert.True(PatchApply.TryApply(original, new ElementVersions(), Diff(original, changed)).IsAccepted);
        Assert.Empty(original.Sequences[0].VideoTracks[1].Clips);
        Assert.Same(untouched, Assert.Single(original.Sequences[0].VideoTracks[0].Clips));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Invalid_group_is_atomic_even_if_the_first_operation_was_valid(bool delete)
    {
        Project project = ModelSamples.ValidProject();
        string before = SharedState.Capture(project).Hash;
        Project changed = project.Clone();
        foreach (string id in new[] { "c2", "c3" })
        {
            (Track track, Clip clip) = changed.Sequences[0].GetClip(id);
            if (delete) track.Clips.Remove(clip);
            else clip.Enabled = false;
        }
        Patch patch = Diff(project, changed);
        PatchOp bad = delete ? patch.Ops[1] with { Id = "zz-ausente" } : patch.Ops[1] with { Parent = "ausente" };
        patch = patch with { Ops = [patch.Ops[0], bad] };
        ElementVersions versions = new();
        PatchResult result = PatchApply.TryApply(project, versions, patch);
        Assert.Equal(delete ? PatchRejectionReason.VersionConflict : PatchRejectionReason.UnknownParent, result.Rejection?.Reason);
        Assert.Equal(before, SharedState.Capture(project).Hash);
        Assert.Equal(0, versions.Count);
    }
}
