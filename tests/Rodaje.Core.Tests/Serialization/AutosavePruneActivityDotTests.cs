using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.Core.Tests.Serialization;

public sealed class AutosavePruneActivityDotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rodaje-dot-autosave-poda-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Prune_rechecks_activity_after_claim_when_live_session_writes_a_copy_and_releases_its_lock()
    {
        Project project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        AutosaveSession session = AutosaveSession.Begin(_root);
        try
        {
            session.Write(project, "primera.rodaje");
            DateTimeOffset now = DateTimeOffset.UtcNow;
            Backdate(session.Directory, now.AddDays(-8).UtcDateTime);

            bool interleaved = false;
            int deleted = AutosaveRecovery.Prune(_root, TimeSpan.FromDays(7), now, directory =>
            {
                if (directory != session.Directory || interleaved)
                {
                    return;
                }

                interleaved = true;
                // Otra ventana escribe una copia nueva y termina de forma inesperada: suelta el bloqueo sin cerrar.
                project.Name = "Segunda";
                session.Write(project, "segunda.rodaje");
                session.Dispose();
            });

            if (!interleaved)
            {
                // Si Prune no llegó a leer la actividad porque la sesión sigue viva, el escritor termina después.
                project.Name = "Segunda";
                session.Write(project, "segunda.rodaje");
                session.Dispose();
            }

            Assert.Equal(0, deleted);
            Assert.True(Directory.Exists(session.Directory));
            using RecoverableSession recovered = Assert.Single(AutosaveRecovery.FindRecoverable(_root));
            Assert.Equal(2, recovered.Latest.Number);
            Assert.Equal("Segunda", recovered.LoadNewest().Project.Name);
        }
        finally
        {
            session.Dispose();
        }
    }

    [Fact]
    public void Prune_rechecks_activity_after_claim_when_live_session_updates_metadata_and_releases_its_lock()
    {
        Project project = ProjectFactory.CreateDefault("Primera", new SequentialIdGenerator());
        AutosaveSession session = AutosaveSession.Begin(_root);
        try
        {
            string snapshot = session.Write(project, "primera.rodaje");
            DateTimeOffset now = DateTimeOffset.UtcNow;
            Backdate(session.Directory, now.AddDays(-8).UtcDateTime);

            bool interleaved = false;
            int deleted = AutosaveRecovery.Prune(_root, TimeSpan.FromDays(7), now, directory =>
            {
                if (directory != session.Directory || interleaved)
                {
                    return;
                }

                interleaved = true;
                // Otra ventana marca el proyecto como guardado (actividad reciente) y suelta el bloqueo al caer.
                session.MarkSaved("Guardada", "guardada.rodaje");
                session.Dispose();
            });

            if (!interleaved)
            {
                session.MarkSaved("Guardada", "guardada.rodaje");
                session.Dispose();
            }

            Assert.Equal(0, deleted);
            Assert.True(Directory.Exists(session.Directory));
            Assert.True(File.Exists(snapshot));
            Assert.Empty(AutosaveRecovery.FindRecoverable(_root));
        }
        finally
        {
            session.Dispose();
        }
    }

    private static void Backdate(string directory, DateTime utc)
    {
        foreach (string file in Directory.GetFiles(directory))
        {
            File.SetLastWriteTimeUtc(file, utc);
        }

        Directory.SetLastWriteTimeUtc(directory, utc);
    }
}
