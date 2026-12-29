using System.Text.Json.Nodes;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

/// <summary>
/// Un fallo al escribir una copia de autoguardado no puede dejar el aviso de recuperación describiendo el proyecto
/// nuevo mientras la única copia completa que se ofrece es la anterior.
/// </summary>
public sealed class AutosaveWriteFailureRecoveryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-autosave-fallo-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Una carpeta temporal sobrante no afecta a otras pruebas.
        }
        catch (UnauthorizedAccessException)
        {
            // Igual.
        }
    }

    [Fact]
    public void Failed_autosave_write_keeps_recovery_metadata_of_the_last_complete_snapshot()
    {
        Project project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        string snapshot;
        using (AutosaveSession session = AutosaveSession.Begin(_root))
        {
            snapshot = session.Write(project, "vieja.rodaje");

            // El siguiente número de copia no se puede ocupar: el guardado falla después de escribir el aviso.
            Directory.CreateDirectory(Path.Combine(session.Directory, "copia-000002.rodaje"));
            project.Name = "Segunda";
            Assert.ThrowsAny<IOException>(() => session.Write(project, "nueva.rodaje"));
        }

        using RecoverableSession recovery = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal("Primera", recovery.ProjectName);
        Assert.Equal("vieja.rodaje", recovery.ProjectPath);
        Assert.Equal(1, recovery.Latest.Number);
        Assert.Equal(snapshot, recovery.Latest.Path);
        (Project recovered, AutosaveSnapshot used) = recovery.LoadNewest();
        Assert.Equal("Primera", recovered.Name);
        Assert.Equal(snapshot, used.Path);
    }

    [Fact]
    public void Legacy_metadata_without_per_snapshot_entries_still_applies_after_fallback()
    {
        Project project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        string damaged;
        string directory;
        using (AutosaveSession session = AutosaveSession.Begin(_root))
        {
            directory = session.Directory;
            session.Write(project, Path.Combine(_root, "vieja", "proyecto.rodaje"));
            project.Name = "Segunda";
            damaged = session.Write(project, Path.Combine(_root, "nueva", "proyecto.rodaje"));
        }

        File.WriteAllText(damaged, "{ corrupto");
        File.WriteAllText(Path.Combine(directory, AutosaveSession.InfoFileName), new JsonObject
        {
            ["projectName"] = "Legado",
            ["projectPath"] = "legado.rodaje",
            ["unsavedChanges"] = true,
        }.ToJsonString());

        using RecoverableSession recovery = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal(("Legado", (string?)"legado.rodaje"), (recovery.ProjectName, recovery.ProjectPath));
        (Project recovered, AutosaveSnapshot used) = recovery.LoadNewest();
        Assert.Equal(1, used.Number);
        Assert.Equal("Primera", recovered.Name);
        Assert.Equal(("Legado", (string?)"legado.rodaje"), (recovery.ProjectName, recovery.ProjectPath));
    }

    [Fact]
    public void Failed_load_keeps_the_metadata_offered_by_find_recoverable()
    {
        Project project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        string first;
        string damaged;
        using (AutosaveSession session = AutosaveSession.Begin(_root))
        {
            first = session.Write(project, "vieja.rodaje");
            project.Name = "Segunda";
            damaged = session.Write(project, "nueva.rodaje");
        }

        File.WriteAllText(first, "{ corrupto");
        File.WriteAllText(damaged, "{ corrupto");
        using RecoverableSession recovery = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal(("Segunda", (string?)"nueva.rodaje"), (recovery.ProjectName, recovery.ProjectPath));
        Assert.Throws<ProjectFormatException>(() => recovery.LoadNewest());
        Assert.Equal(("Segunda", (string?)"nueva.rodaje"), (recovery.ProjectName, recovery.ProjectPath));
    }
}
