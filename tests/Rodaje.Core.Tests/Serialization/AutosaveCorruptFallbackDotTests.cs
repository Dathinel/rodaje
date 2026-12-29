using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

public sealed class AutosaveCorruptFallbackDotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-dot-autosave-fallback-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Fallback_to_older_readable_snapshot_preserves_its_path_after_loading()
    {
        var project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        string damaged;
        using (AutosaveSession session = AutosaveSession.Begin(_root))
        {
            session.Write(project, Path.Combine(_root, "vieja", "proyecto.rodaje"));
            project.Name = "Segunda";
            damaged = session.Write(project, Path.Combine(_root, "nueva", "proyecto.rodaje"));
        }
        File.WriteAllText(damaged, "{ corrupto");
        using RecoverableSession recovery = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        (Project recovered, AutosaveSnapshot used) = recovery.LoadNewest();
        Assert.Equal(1, used.Number);
        Assert.Equal("Primera", recovered.Name);
        Assert.Equal("Primera", recovery.ProjectName);
        Assert.Equal(Path.Combine(_root, "vieja", "proyecto.rodaje"), recovery.ProjectPath);
    }
}
