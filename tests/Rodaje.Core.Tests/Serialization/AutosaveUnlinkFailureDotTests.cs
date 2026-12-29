using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

public sealed class AutosaveUnlinkFailureDotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-dot-autosave-unlink-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Discard_keeps_lock_and_history_when_first_unlink_fails_and_another_startup_claims()
    {
        Project project = ProjectFactory.CreateDefault("Proyecto", new SequentialIdGenerator());
        string snapshot;
        using (AutosaveSession crashed = AutosaveSession.Begin(_root))
        {
            snapshot = crashed.Write(project, "proyecto.rodaje");
        }

        RecoverableSession first = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        string lockPath = Path.Combine(first.Directory, AutosaveSession.LockFileName);
        var claimed = new List<RecoverableSession>();
        int deleteAttempts = 0;
        try
        {
            first.DiscardWithHooks(
                path =>
                {
                    Assert.Equal(lockPath, path);
                    if (++deleteAttempts == 1)
                    {
                        return false;
                    }

                    return TryDeleteFile(path);
                },
                () => claimed.Add(Assert.Single(AutosaveRecovery.FindRecoverable(_root))));

            RecoverableSession second = Assert.Single(claimed);
            Assert.True(File.Exists(lockPath));
            Assert.True(File.Exists(snapshot));
            Assert.Empty(AutosaveRecovery.FindRecoverable(_root));
            Assert.Equal(project.Name, second.LoadNewest().Project.Name);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(1, deleteAttempts);
            }
        }
        finally
        {
            foreach (RecoverableSession session in claimed)
            {
                session.Dispose();
            }
        }

        using RecoverableSession third = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal(snapshot, third.Latest.Path);
        Assert.Equal(project.Name, third.LoadNewest().Project.Name);
    }

    [Fact]
    public void Complete_keeps_lock_and_history_when_first_unlink_fails_and_another_startup_claims()
    {
        Project project = ProjectFactory.CreateDefault("Proyecto", new SequentialIdGenerator());
        AutosaveSession session = AutosaveSession.Begin(_root);
        string snapshot = session.Write(project, "proyecto.rodaje");
        string lockPath = Path.Combine(session.Directory, AutosaveSession.LockFileName);
        var claimed = new List<RecoverableSession>();
        int deleteAttempts = 0;
        try
        {
            session.CompleteWithHooks(
                path =>
                {
                    Assert.Equal(lockPath, path);
                    if (++deleteAttempts == 1)
                    {
                        return false;
                    }

                    return TryDeleteFile(path);
                },
                () => claimed.Add(Assert.Single(AutosaveRecovery.FindRecoverable(_root))));

            RecoverableSession second = Assert.Single(claimed);
            Assert.True(Directory.Exists(session.Directory));
            Assert.True(File.Exists(lockPath));
            Assert.True(File.Exists(snapshot));
            Assert.Empty(AutosaveRecovery.FindRecoverable(_root));
            Assert.Equal(project.Name, second.LoadNewest().Project.Name);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(1, deleteAttempts);
            }
        }
        finally
        {
            session.Dispose();
            foreach (RecoverableSession recovered in claimed)
            {
                recovered.Dispose();
            }
        }

        using RecoverableSession third = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal(snapshot, third.Latest.Path);
        Assert.Equal(project.Name, third.LoadNewest().Project.Name);
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
