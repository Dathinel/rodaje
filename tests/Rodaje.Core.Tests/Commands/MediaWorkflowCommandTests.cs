using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Transcript;
using Rodaje.Core.Tests.Editing.Trimming;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Commands;

public sealed class MediaWorkflowCommandTests
{
    [Fact]
    public void Consecutive_relinks_remain_independent_and_reverting_an_unapplied_relink_is_safe()
    {
        var f = new TrimFixture().Add("v1", "clip", "m1", 10, 40, 0);
        f.Project.GetMedia("m1").Path = "original.mov";
        var history = new UndoStack(f.Project);
        var first = new RelinkMediaCommand([new MediaRelinkTarget("m1", "copia.mov")]);
        var second = new RelinkMediaCommand([new MediaRelinkTarget("m1", "restaurado.mov")]);

        Assert.Throws<InvalidOperationException>(() => first.Revert(f.Project));
        Assert.Equal("original.mov", f.Project.GetMedia("m1").Path);
        history.Execute(first);
        history.Execute(second);
        Assert.Equal("restaurado.mov", f.Project.GetMedia("m1").Path);
        Assert.True(history.Undo());
        Assert.Equal("copia.mov", f.Project.GetMedia("m1").Path);
        Assert.True(history.Undo());
        Assert.Equal("original.mov", f.Project.GetMedia("m1").Path);
        Assert.True(history.Redo());
        Assert.True(history.Redo());
        Assert.Equal("restaurado.mov", f.Project.GetMedia("m1").Path);
        f.AssertClip("clip", 10, 40, 0);
    }

    [Fact]
    public void Transcript_cleanup_and_removal_have_separate_labels_and_restore_the_correct_text()
    {
        TrimFixture f = new TrimFixture().WithTranscript();
        var history = new UndoStack(f.Project);
        var clear = new SetTranscriptCommand("m2", null);
        Assert.Throws<InvalidOperationException>(() => clear.Revert(f.Project));
        Assert.Equal("w0", f.Project.Transcripts[0].Words[0].Text);

        history.Execute(new EditTranscriptCommand("m2", original =>
        {
            original.Words[0].Text = "Hola";
            return original;
        }, "Corregir saludo"));
        Assert.Equal("Corregir saludo", history.UndoDescription);
        history.Execute(clear);
        Assert.Empty(f.Project.Transcripts);
        Assert.True(history.Undo());
        Assert.Equal("Hola", f.Project.Transcripts[0].Words[0].Text);
        Assert.True(history.Undo());
        Assert.Equal("Corregir saludo", history.RedoDescription);
        Assert.Equal("w0", f.Project.Transcripts[0].Words[0].Text);
        Assert.True(history.Redo());
        Assert.Equal("Hola", f.Project.Transcripts[0].Words[0].Text);
        f.AssertValid();
    }

    [Fact]
    public void Auto_created_audio_track_chooses_a_free_name_and_disappears_when_the_insert_is_undone()
    {
        var f = new TrimFixture().Add("a1", "one", "m1", 0, 50, 0).Add("a2", "two", "m2", 0, 50, 0);
        f.Track("a1").Name = "Audio 3";
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        SequenceEditCommand insert = Edits.InsertMediaWithLinkedAudio("seq", "m2", F(5), F(30), "v1", F(0), PlacementMode.Strict);
        history.Execute(insert);

        Assert.Equal(["Audio 3", "A2", "Audio 4"], f.Sequence.AudioTracks.Select(track => track.Name));
        Assert.Equal(2, insert.CreatedIds.Count);
        Assert.Equal(insert.CreatedIds[1], Assert.Single(f.Sequence.AudioTracks[2].Clips).Id);
        Assert.NotNull(f.Clip(insert.CreatedIds[0]).LinkId);
        Assert.Equal(f.Clip(insert.CreatedIds[0]).LinkId, f.Clip(insert.CreatedIds[1]).LinkId);
        f.AssertValid();
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(insert.CreatedIds[1], Assert.Single(f.Sequence.AudioTracks[2].Clips).Id);
    }

    [Fact]
    public void A_failed_cross_project_paste_cannot_overwrite_material_when_a_source_or_audio_track_is_missing()
    {
        var source = new TrimFixture().Add("v1", "video", "m1", 0, 25, 0, "link").Add("a1", "audio", "m1", 0, 25, 0, "link");
        ClipClipboard copied = ClipClipboard.Capture(source.Sequence, ["video"], project: source.Project)!;
        var target = new TrimFixture().Add("v1", "keep", "m2", 0, 50, 0);
        target.Sequence.AudioTracks.Clear();
        var history = new UndoStack(target.Project);
        string before = ProjectSerializer.Serialize(target.Project);

        Assert.Throws<EditException>(() => history.Execute(Edits.PasteClips("seq", copied, F(10))));
        Assert.Equal(before, ProjectSerializer.Serialize(target.Project));
        ClipClipboard missing = copied.WithMediaRenamed(new Dictionary<string, string> { ["m1"] = "offline" });
        Assert.Throws<EditException>(() => history.Execute(Edits.PasteClips("seq", missing, F(10))));
        Assert.Throws<EditException>(() => history.Execute(Edits.PasteClips("seq", copied, F(-1))));
        Assert.Equal(before, ProjectSerializer.Serialize(target.Project));
        Assert.False(history.CanUndo);
        target.AssertClip("keep", 0, 50, 0);
    }
}
