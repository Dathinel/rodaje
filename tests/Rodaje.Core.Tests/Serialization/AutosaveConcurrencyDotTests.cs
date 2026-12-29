using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

public sealed class AutosaveConcurrencyDotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-dot-autosave-concurrencia-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Discard_does_not_delete_lock_claimed_by_another_startup()
    {
        Project project = ProjectFactory.CreateDefault("Proyecto", new SequentialIdGenerator());
        using (AutosaveSession session = AutosaveSession.Begin(_root))
        {
            session.Write(project, null);
            // Cierre inesperado: suelta el bloqueo sin cerrar la sesión.
            session.Dispose();
        }

        RecoverableSession first = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        // El primer arranque suelta el lock; el segundo lo reclama antes de que el primero borre el archivo.
        first.Dispose();
        RecoverableSession second = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        string lockPath = Path.Combine(second.Directory, AutosaveSession.LockFileName);
        try
        {
            first.Discard();
            Assert.True(File.Exists(lockPath));
            Assert.Empty(AutosaveRecovery.FindRecoverable(_root));
        }
        finally
        {
            second.Dispose();
        }

        using RecoverableSession third = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
        Assert.Equal(second.Latest.Path, third.Latest.Path);
        third.Discard();
        Assert.Empty(AutosaveRecovery.FindRecoverable(_root));
    }
}
