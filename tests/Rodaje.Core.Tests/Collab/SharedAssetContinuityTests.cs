using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;

namespace Rodaje.Core.Tests.Collab;

/// <summary>Reconexión de medios, referencias de color y límites del historial de cada sala.</summary>
public sealed class SharedAssetContinuityTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"toma.mp4\"")]
    public void A_non_object_cannot_be_restored_as_an_empty_media_reference(string content)
    {
        MediaRef? media = ElementCodec.DecodeMedia(content, null, out string? error);
        Assert.Null(media);
        Assert.NotNull(error);
        Assert.Contains("objeto JSON", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_media_fingerprint_cannot_be_published_after_an_interrupted_read()
    {
        using var download = new PartialDownload();
        Assert.False(ContentKey.IsValid(null));
        Assert.Throws<EndOfStreamException>(() => ContentKey.Compute(download));
        Assert.True(download.CanRead);

        // Ahora el tamaño anunciado coincide con los bytes disponibles. Se puede reintentar desde el principio.
        download.Complete = true;
        string hash = Convert.ToHexString(SHA256.HashData(download.ToArray()));
        Assert.Equal("3:" + hash, ContentKey.Compute(download));
    }

    private sealed class PartialDownload : MemoryStream
    {
        public PartialDownload() : base([1, 2, 3]) { }

        public bool Complete { get; set; }

        public override long Length => Complete ? base.Length : base.Length + 1;
    }

    private sealed class LocalColorFile(string reference) : IBlobMap
    {
        public static readonly string Hash = new('B', 64);

        public int Lookups { get; private set; }

        public string? Sha256Of(string fileReference) => fileReference == reference ? Hash : null;

        public string? FileReferenceFor(string sha256)
        {
            Lookups++;
            return sha256 == Hash ? reference : null;
        }
    }

    private static string SharedColorClip()
    {
        const string local = "file:C:/montaje/color.cube";
        Clip clip = ModelSamples.MakeClip("c1", "m1", 0, 0, 10);
        clip.Effects.Add(new EffectInstance
        {
            Id = "color", Type = BuiltInEffects.Color,
            Options = { [BuiltInEffects.ColorOptions.Lut] = local },
        });
        return ElementCodec.EncodeClip(clip, new LocalColorFile(local));
    }

    [Theory]
    [InlineData("file:C:/montaje/color.cube", "file:")]
    [InlineData("blob:1234", "SHA-256")]
    public void Unusable_color_references_are_rejected_before_any_local_lookup(string reference, string reason)
    {
        var receiver = new LocalColorFile("file:D:/cache/color.cube");
        var clip = JsonNode.Parse(SharedColorClip())!.AsObject();
        clip["effects"]![0]!["options"]![BuiltInEffects.ColorOptions.Lut] = reference;
        string content = clip.ToJsonString();

        // La defensa del lector también se aplica al cargar un elemento almacenado sin la envoltura del parche.
        Assert.Null(ElementCodec.DecodeClip(content, receiver, out string? error));
        Assert.NotNull(error);
        Assert.StartsWith("!", error, StringComparison.Ordinal);
        Assert.Contains(reason, error, StringComparison.Ordinal);
        Assert.Equal(0, receiver.Lookups);

        var op = new PatchOp(ElementKind.Clip, "c1", "v1", 0, content);
        var patch = new Patch("p1", 0, "k:a", "Color", [op], [], []);
        PatchParseResult parsed = PatchWire.TryParse(PatchWire.ToJson(patch));
        Assert.Null(parsed.Patch);
        PatchRejection rejection = Assert.IsType<PatchRejection>(parsed.Rejection);
        Assert.Equal(PatchRejectionReason.Hostile, rejection.Reason);
        Assert.Equal(op.Key, rejection.Element);
    }

    [Fact]
    public void The_room_text_limit_also_applies_to_nested_effect_option_names()
    {
        var clip = JsonNode.Parse(SharedColorClip())!.AsObject();
        var limits = WireLimits.Default with { MaxStringLength = 128 };
        clip["effects"]![0]!["options"]![new string('x', limits.MaxStringLength + 1)] = "cine";
        var op = new PatchOp(ElementKind.Clip, "c1", "v1", 0, clip.ToJsonString());
        string json = PatchWire.ToJson(new Patch("p1", 0, "k:a", "Color", [op], [], []));
        Assert.True(PatchWire.TryParse(json).IsValid);
        PatchRejection rejection = Assert.IsType<PatchRejection>(PatchWire.TryParse(json, limits).Rejection);
        Assert.Equal(PatchRejectionReason.Malformed, rejection.Reason);
        Assert.Equal(op.Key, rejection.Element);
        Assert.Contains("nombre del contenido", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_repeated_media_order_exceeding_the_entry_budget_is_rejected_before_resolving_ids()
    {
        var order = new PatchOrder(PatchContainers.Media, Enumerable.Repeat("m", 200_001).ToArray());
        string json = PatchWire.ToJson(new Patch("p1", 0, "k:a", "Ordenar", [], [order], []));
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(json) < WireLimits.Default.MaxPatchBytes);
        PatchParseResult parsed = PatchWire.TryParse(json);
        Assert.Null(parsed.Patch);
        PatchRejection rejection = Assert.IsType<PatchRejection>(parsed.Rejection);
        Assert.Equal(PatchRejectionReason.TooLarge, rejection.Reason);
        Assert.Contains("lista ordenada", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unavailable_lut_can_be_resolved_on_reconnection_without_replacing_the_shared_reference()
    {
        string content = SharedColorClip();
        Assert.DoesNotContain("montaje", content, StringComparison.Ordinal);
        Assert.Contains("blob:" + LocalColorFile.Hash, content, StringComparison.Ordinal);
        Clip offline = Assert.IsType<Clip>(ElementCodec.DecodeClip(content, null, out string? unavailable));
        Assert.Null(unavailable);
        Assert.Empty(Assert.Single(offline.Effects).Options[BuiltInEffects.ColorOptions.Lut]);

        const string local = "file:D:/cache/color.cube";
        var receiver = new LocalColorFile(local);
        Clip restored = Assert.IsType<Clip>(ElementCodec.DecodeClip(content, receiver, out string? error));
        Assert.Null(error);
        Assert.Equal(local, Assert.Single(restored.Effects).Options[BuiltInEffects.ColorOptions.Lut]);
        Assert.Equal(1, receiver.Lookups);
        Assert.Equal(content, ElementCodec.EncodeClip(restored, receiver));
        Assert.Empty(Assert.Single(offline.Effects).Options[BuiltInEffects.ColorOptions.Lut]);
    }

    [Fact]
    public void Leaving_the_room_forgets_both_directions_of_history_even_when_the_project_is_reopened()
    {
        Project project = ModelSamples.ValidProject();
        var versions = new ElementVersions();
        var history = new CollabHistory();
        SharedState initial = SharedState.Capture(project);
        project.Media[0].Name = "Entrevista";
        SharedState renamed = SharedState.Capture(project);
        history.Record(initial, renamed, "Renombrar");
        project.Media[0].Name = "Entrevista · toma dos";
        SharedState revised = SharedState.Capture(project);
        history.Record(renamed, revised, "Precisar toma");

        const string relinked = "D:/material/entrevista.mp4";
        project.Media[0].Path = relinked;
        var header = new PatchHeader("u1", 0, "k:a", "Deshacer");
        HistoryPlan undo = Assert.IsType<HistoryPlan>(history.PlanUndo(SharedState.Capture(project), versions, header).Plan);
        Assert.True(PatchApply.TryApply(project, versions, undo.Patch).IsAccepted);
        history.CommitUndo();
        Assert.Equal("Entrevista", project.Media[0].Name);
        Assert.Equal(relinked, project.Media[0].Path);
        Assert.Equal("Renombrar", history.UndoDescription);
        Assert.Equal("Precisar toma", history.RedoDescription);

        history.Clear();
        SharedState reopened = SharedState.Capture(project.Clone());
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
        Assert.Null(history.UndoDescription);
        Assert.Null(history.RedoDescription);
        Assert.Equal(HistoryFailure.Nothing, history.PlanUndo(reopened, versions, header).Failure);
        Assert.Equal(HistoryFailure.Nothing, history.PlanRedo(reopened, versions, header).Failure);
        Assert.Equal(renamed.Hash, reopened.Hash);
        Assert.Equal(1, versions.Get(ElementKind.Media, "m1"));
    }
}
