using System.Text.Json.Nodes;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

public sealed class RecoveryMetadataCanonicalTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-metadatos-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("01")]
    [InlineData("000001")]
    public void A_noncanonical_key_cannot_replace_the_snapshot_metadata(string alias)
    {
        string original = Path.Combine(_root, "Original.rodaje");
        string directory;
        using (var session = AutosaveSession.Begin(_root))
        {
            session.Write(SerializationSamples.Rich(), original);
            directory = session.Directory;
        }

        string infoPath = Path.Combine(directory, AutosaveSession.InfoFileName);
        var info = JsonNode.Parse(File.ReadAllText(infoPath))!;
        info["snapshots"]![alias] = new JsonObject
        {
            ["projectName"] = "Proyecto ajeno",
            ["projectPath"] = Path.Combine(_root, "Ajeno.rodaje"),
        };
        File.WriteAllText(infoPath, info.ToJsonString());

        using var recovery = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal(original, recovery.ProjectPath);
        recovery.LoadNewest();
        Assert.Equal(original, recovery.ProjectPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Categoria", "SoloWindows")]
    public void Failed_pruning_keeps_metadata_until_all_snapshots_can_be_deleted(bool directoryInstead)
    {
        string directory;
        string snapshot;
        using (var session = AutosaveSession.Begin(_root))
        {
            snapshot = session.Write(SerializationSamples.Rich(), null);
            directory = session.Directory;
        }

        if (directoryInstead)
        {
            File.Delete(snapshot);
            System.IO.Directory.CreateDirectory(snapshot);
        }
        else
        {
            File.SetAttributes(snapshot, FileAttributes.ReadOnly);
        }

        try
        {
            Assert.Equal(0, AutosaveRecovery.Prune(_root, TimeSpan.FromDays(7), DateTimeOffset.UtcNow.AddDays(8)));
            Assert.True(File.Exists(Path.Combine(directory, AutosaveSession.InfoFileName)));
            Assert.True(File.Exists(Path.Combine(directory, AutosaveSession.LockFileName)));
        }
        finally
        {
            if (!directoryInstead) File.SetAttributes(snapshot, FileAttributes.Normal);
        }
    }
}
