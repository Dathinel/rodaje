using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

public sealed class AutosaveRollbackFailureDotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-dot-autosave-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Snapshot_metadata_survives_when_new_save_and_rollback_both_fail()
    {
        var fs = new FailingMove();
        var project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        using (AutosaveSession session = AutosaveSession.Begin(_root, 10, DateTimeOffset.Now, fs))
        {
            session.Write(project, "vieja.rodaje");
            fs.BlockedInfo = Path.Combine(session.Directory, AutosaveSession.InfoFileName + ProjectSerializer.TempSuffix);
            project.Name = "Segunda";
            Assert.Throws<IOException>(() => session.Write(project, "nueva.rodaje"));
        }
        using RecoverableSession recovery = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal("Primera", recovery.LoadNewest().Project.Name);
        Assert.Equal("Primera", recovery.ProjectName);
        Assert.Equal("vieja.rodaje", recovery.ProjectPath);
    }
    private sealed class FailingMove : ProjectSerializer.SaveFileSystem
    {
        public string? BlockedInfo { get; set; }
        public override IReadOnlyList<TimeSpan> RetryDelays => [];
        public override void Move(string source, string destination)
        {
            if (BlockedInfo is not null)
            {
                Directory.CreateDirectory(BlockedInfo);
                throw new IOException("Simulated disk failure during snapshot finalization and metadata rollback.");
            }
            base.Move(source, destination);
        }
    }
}
