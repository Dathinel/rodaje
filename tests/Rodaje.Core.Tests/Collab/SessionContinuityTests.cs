using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Collab;

/// <summary>Reanudación de Sala, bajas parciales y transporte de ajustes de un equipo a otro.</summary>
public sealed class SessionContinuityTests
{
    private static Project ProjectWithInterviews()
    {
        var project = new Project { Id = "p", Name = "Entrevistas" };
        foreach (string id in new[] { "a", "b" })
        {
            project.Media.Add(new MediaRef
            {
                Id = id, Name = id, Path = id + ".wav", Duration = Time.FromSeconds(2),
                HasAudio = true, SampleRate = 48_000, AudioChannels = 2,
            });
            project.Transcripts.Add(new MediaTranscript
            {
                Id = "t" + id, MediaId = id, Language = "es", Model = "local", MediaDuration = Time.FromSeconds(2),
                Created = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc),
                Words = [new SpokenWord { Start = Time.Zero, End = Time.FromSeconds(1), Text = id }],
            });
        }

        project.Sequences.Add(new Sequence
        {
            Id = "principal", Name = "Entrega", VideoTracks = [new Track { Kind = TrackKind.Video, Id = "v1" }],
        });
        project.Sequences.Add(new Sequence
        {
            Id = "corte", Name = "Revisión", VideoTracks = [new Track { Kind = TrackKind.Video, Id = "v2" }],
            Markers = [new Marker { Id = "m", Name = "Entrada", Time = Time.Zero, Note = "Quitar pausa", ReviewAuthor = "Inés" }],
            Regions = [new Region { Id = "r", Name = "Voz", End = Time.FromSeconds(1) }],
        });
        Assert.Empty(ModelValidator.Validate(project));
        return project;
    }

    private static Patch Changes(params PatchOp[] ops) => new("p1", 0, "k:a", "Revisar", ops, [], []);

    private static PatchOp Update(Project project, ElementKind kind, string id)
    {
        var state = SharedState.Capture(project).Elements[new ElementKey(kind, id)];
        return new PatchOp(kind, id, state.Parent, 0, state.Content);
    }

    private static void RejectWithoutChanges(Project project, ElementVersions versions, Patch patch, PatchRejectionReason reason)
    {
        string before = ProjectSerializer.Serialize(project);
        string version = versions.ToJson();
        var result = PatchApply.TryApply(project, versions, patch);
        Assert.False(result.IsAccepted);
        Assert.Equal(reason, result.Rejection!.Reason);
        Assert.Equal(before, ProjectSerializer.Serialize(project));
        Assert.Equal(version, versions.ToJson());
    }

    [Fact]
    public void A_new_guest_keeps_the_order_versions_and_rejects_a_stale_list_atomically()
    {
        var project = ProjectWithInterviews();
        var versions = new ElementVersions();
        var reorder = Changes() with
        {
            Orders = [new PatchOrder(PatchContainers.Transcripts, ["b", "a"]), new PatchOrder(PatchContainers.Media, ["b", "a"])],
        };
        Assert.False(reorder.IsEmpty);
        Assert.True(PatchApply.TryApply(project, versions, reorder).IsAccepted);
        Assert.Equal(["b", "a"], project.Transcripts.Select(t => t.MediaId));
        Assert.Equal(["b", "a"], project.Media.Select(m => m.Id));
        string snapshot = versions.ToJson();
        var guest = Assert.IsType<ElementVersions>(ElementVersions.TryParse(snapshot));
        var copy = guest.Clone();
        Assert.Equal(snapshot, copy.ToJson());
        Assert.Equal(1, copy.GetOrder(PatchContainers.Transcripts));

        var stale = Changes(new PatchOp(ElementKind.Marker, "m", "corte", 0, null)) with
        {
            Orders = [new PatchOrder(PatchContainers.Transcripts, ["a", "b"])],
        };
        RejectWithoutChanges(project, copy, stale, PatchRejectionReason.VersionConflict);
        var current = stale with { Orders = [stale.Orders[0] with { BaseVersion = 1 }] };
        var parsed = PatchWire.TryParse(PatchWire.ToJson(current));
        Assert.True(parsed.IsValid);
        Assert.True(PatchApply.TryApply(project, copy, parsed.Patch!).IsAccepted);
        Assert.Empty(project.GetSequence("corte").Markers);
        Assert.Equal(["a", "b"], project.Transcripts.Select(t => t.MediaId));
        Assert.Equal(["b", "a"], project.Media.Select(m => m.Id));
        Assert.Equal(2, copy.GetOrder(PatchContainers.Transcripts));
        Assert.Equal(1, copy.Get(ElementKind.Marker, "m"));
        Assert.Equal(snapshot, guest.ToJson());
        Assert.Equal(snapshot, versions.ToJson());
    }

    [Fact]
    public void Empty_versions_are_discarded_and_an_order_without_a_container_is_invalid()
    {
        Assert.Null(ElementVersions.TryParse("""{"order:":7}"""));
        Assert.Null(ElementVersions.TryParse("""{"order:media":-1}"""));
        var versions = Assert.IsType<ElementVersions>(ElementVersions.TryParse("""{"order:media":0,"order:vtracks:s":2,"marker:m":3}"""));
        Assert.Equal(2, versions.GetOrder(PatchContainers.VideoTracks("s")));
        Assert.Equal(3, versions.Get(ElementKind.Marker, "m"));
        Assert.DoesNotContain("order:media", versions.ToJson(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ElementKind.Marker, "m")]
    [InlineData(ElementKind.Region, "r")]
    [InlineData(ElementKind.Track, "v2")]
    public void An_unseen_child_blocks_removing_a_sequence_including_otherwise_valid_deletions(ElementKind kind, string id)
    {
        var project = ProjectWithInterviews();
        var versions = new ElementVersions();
        var delete = Changes(
            new PatchOp(ElementKind.Sequence, "corte", null, 0, null),
            new PatchOp(ElementKind.Media, "a", null, 0, null),
            new PatchOp(ElementKind.Transcript, "a", null, 0, null),
            new PatchOp(ElementKind.Marker, "m", "corte", 0, null),
            new PatchOp(ElementKind.Region, "r", "corte", 0, null),
            new PatchOp(ElementKind.Track, "v2", "corte", 0, null));
        var partial = delete with { Ops = [.. delete.Ops.Where(op => op.Kind != kind || op.Id != id)] };
        RejectWithoutChanges(project, versions, partial, PatchRejectionReason.VersionConflict);
        Assert.True(PatchApply.TryApply(project, versions, delete).IsAccepted);
        Assert.Equal("principal", Assert.Single(project.Sequences).Id);
        Assert.Equal("b", Assert.Single(project.Media).Id);
        Assert.Equal("b", Assert.Single(project.Transcripts).MediaId);
        Assert.All(delete.Ops, op => Assert.Equal(1, versions.Get(op.Key)));
        Assert.Empty(PatchWire.BlobHashes(delete));
        Assert.Empty(ModelValidator.Validate(project));
    }

    [Theory]
    [InlineData(ElementKind.Marker, "m")]
    [InlineData(ElementKind.Region, "r")]
    [InlineData(ElementKind.Track, "v2")]
    public void A_patch_cannot_claim_a_child_from_another_sequence_or_relabel_its_identity(ElementKind kind, string id)
    {
        var project = ProjectWithInterviews();
        var versions = new ElementVersions();
        var op = Update(project, kind, id);
        RejectWithoutChanges(project, versions, Changes(op with { Parent = "principal" }), PatchRejectionReason.Invalid);
        RejectWithoutChanges(project, versions, Changes(op with { Id = "diferente" }), PatchRejectionReason.Malformed);
        RejectWithoutChanges(project, versions, Changes(op with { Parent = "desaparecida" }), PatchRejectionReason.UnknownParent);
    }

    [Fact]
    public void Malformed_in_memory_patches_never_mutate_the_host_or_its_versions()
    {
        var project = ProjectWithInterviews();
        var versions = new ElementVersions();
        Patch valid = Changes(Update(project, ElementKind.Marker, "m"));
        RejectWithoutChanges(project, versions, valid with { Orders = null! }, PatchRejectionReason.Malformed);
        RejectWithoutChanges(project, versions, valid with { Ops = [valid.Ops[0] with { Content = "{" }] }, PatchRejectionReason.Malformed);
        RejectWithoutChanges(project, versions, valid with { Blobs = [new PatchBlob(new string('A', 64), -1)] }, PatchRejectionReason.Malformed);
    }

    [Fact]
    public void A_patch_needing_a_lut_resolves_only_the_receivers_local_copy()
    {
        Project host = SharedStateTests.Rich();
        Project sender = host.Clone();
        Clip clip = sender.Sequences[0].GetClip("clip-c").Clip;
        clip.Effects.Add(new EffectInstance
        {
            Id = "fx-copia", Type = BuiltInEffects.Color, Options = { [BuiltInEffects.ColorOptions.Lut] = "file:C:/emisor/cine.cube" },
        });
        var map = new LocalLut();
        var versions = new ElementVersions();
        var difference = PatchDiff.Create(SharedState.Capture(host, map), SharedState.Capture(sender, map), versions,
            new PatchHeader("p1", 0, "k:a", "Color"))!;
        var outgoing = difference with { Blobs = [new PatchBlob(LocalLut.Hash, 8216)] };
        string json = PatchWire.ToJson(outgoing);
        Assert.DoesNotContain("emisor", json, StringComparison.Ordinal);
        Patch incoming = Assert.IsType<Patch>(PatchWire.TryParse(json).Patch);
        Assert.Equal(outgoing.Blobs, incoming.Blobs);
        Assert.Equal(LocalLut.Hash, Assert.Single(PatchWire.BlobHashes(incoming)));
        Assert.True(PatchApply.TryApply(host, versions, incoming, new PatchApplyOptions { Blobs = map }).IsAccepted);
        var applied = host.Sequences[0].GetClip("clip-c").Clip.Effects.Single(fx => fx.Id == "fx-copia");
        Assert.Equal("file:D:/receptor/cine.cube", applied.Options[BuiltInEffects.ColorOptions.Lut]);
        Assert.Equal(SharedState.Capture(sender, map).Hash, SharedState.Capture(host, map).Hash);
        Assert.Equal(1, versions.Get(ElementKind.Clip, "clip-c"));
    }

    private sealed class LocalLut : IBlobMap
    {
        public static readonly string Hash = new('A', 64);

        public string? Sha256Of(string fileReference) => fileReference.EndsWith("/cine.cube", StringComparison.Ordinal) ? Hash : null;

        public string? FileReferenceFor(string sha256) => sha256 == Hash ? "file:D:/receptor/cine.cube" : null;
    }
}
