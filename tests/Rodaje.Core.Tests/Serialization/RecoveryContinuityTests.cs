using System.Text;
using System.Text.Json.Nodes;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Serialization;

/// <summary>Situaciones que interrumpen un guardado real o dejan el historial bloqueado tras recuperar.</summary>
public sealed class RecoveryContinuityTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("rodaje-recuperación-");

    public void Dispose() => _root.Delete(recursive: true);

    private string LeavePending(Project project)
    {
        using var session = AutosaveSession.Begin(_root.FullName);
        return session.Write(project, Path.Combine(_root.FullName, "Corte.rodaje"));
    }

    private RecoverableSession Claim() => Assert.Single(AutosaveRecovery.FindRecoverable(_root.FullName));

    [Fact]
    public void Crash_after_marking_recovered_does_not_repeat_the_prompt_or_erase_history()
    {
        Project project = SerializationSamples.Rich();
        string snapshot = LeavePending(project);
        byte[] expected = File.ReadAllBytes(snapshot);
        using (var recovery = Claim())
        {
            SerializationSamples.AssertDeepEqual(project, recovery.LoadNewest().Project);
            AutosaveSession.MarkRecovered(recovery.Directory, recovery.ProjectName, recovery.ProjectPath);
            // Simular una salida entre la confirmación y el borrado del bloqueo por Discard.
        }

        Assert.Empty(AutosaveRecovery.FindRecoverable(_root.FullName));
        Assert.Equal(expected, File.ReadAllBytes(snapshot));
        Assert.Equal(0, AutosaveRecovery.Prune(_root.FullName, TimeSpan.FromDays(7), DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(1, AutosaveRecovery.Prune(_root.FullName, TimeSpan.FromDays(7), DateTimeOffset.UtcNow.AddDays(8)));
        Assert.False(File.Exists(snapshot));
    }

    [Fact]
    public void A_failed_confirmation_leaves_the_pending_recovery_available_to_the_next_window()
    {
        Project project = SerializationSamples.Rich();
        string path = LeavePending(project);
        using (var recovery = Claim())
        {
            string metadata = Path.Combine(recovery.Directory, AutosaveSession.InfoFileName);
            byte[] original = File.ReadAllBytes(metadata);
            string blocked = metadata + ProjectSerializer.TempSuffix;
            Directory.CreateDirectory(blocked);
            Exception? failure = Record.Exception(() => AutosaveSession.MarkRecovered(recovery.Directory, "Otra edición", null));
            Assert.True(failure is IOException or UnauthorizedAccessException);
            Assert.Equal(original, File.ReadAllBytes(metadata));
            Directory.Delete(blocked);
        }

        using var reopened = Claim();
        Assert.Equal(project.Name, reopened.ProjectName);
        Assert.Equal(path, reopened.Latest.Path);
        SerializationSamples.AssertDeepEqual(project, reopened.LoadNewest().Project);
        reopened.Discard();
        Assert.Empty(AutosaveRecovery.FindRecoverable(_root.FullName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closing_while_a_snapshot_is_unavailable_keeps_the_file_and_retries_cleanup_later(bool readOnly)
    {
        using var session = AutosaveSession.Begin(_root.FullName);
        string path = session.Write(SerializationSamples.Rich(), null);
        byte[] bytes = File.ReadAllBytes(path);
        if (readOnly)
        {
            File.SetAttributes(path, FileAttributes.ReadOnly);
        }

        try
        {
            // En Windows la primera variante impide borrar por permisos y la segunda por uso compartido.
            using FileStream? reader = readOnly ? null : File.OpenRead(path);
            session.Complete();
            session.Complete();
            Assert.Empty(AutosaveRecovery.FindRecoverable(_root.FullName));
            Assert.Throws<ObjectDisposedException>(() => session.MarkSaved("Otro", null));
            Assert.Equal(0, AutosaveRecovery.Prune(_root.FullName, TimeSpan.Zero, DateTimeOffset.UtcNow.AddHours(2)));
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(bytes, File.ReadAllBytes(path));
            }
        }
        finally
        {
            if (readOnly && File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        int remaining = Directory.Exists(session.Directory) ? 1 : 0;
        Assert.Equal(remaining, AutosaveRecovery.Prune(_root.FullName, TimeSpan.Zero, DateTimeOffset.UtcNow.AddHours(2)));
        Assert.False(Directory.Exists(session.Directory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_temporarily_read_only_or_busy_snapshot_does_not_block_rotation_or_recovery(bool readOnly)
    {
        var project = SerializationSamples.Rich();
        using (var session = AutosaveSession.Begin(_root.FullName, maxVersions: 1))
        {
            string first = session.Write(project, null);
            try
            {
                if (readOnly)
                {
                    File.SetAttributes(first, FileAttributes.ReadOnly);
                }

                using FileStream? reader = readOnly ? null : File.OpenRead(first);
                project.Name = "Segunda versión";
                string second = session.Write(project, null);
                Assert.Equal(second, session.Snapshots[0].Path);
                if (OperatingSystem.IsWindows())
                {
                    Assert.True(File.Exists(first));
                }
            }
            finally
            {
                if (readOnly && File.Exists(first))
                {
                    File.SetAttributes(first, FileAttributes.Normal);
                }
            }

            project.Name = "Tercera versión";
            string third = session.Write(project, null);
            Assert.Equal(third, Assert.Single(session.Snapshots).Path);
            Assert.False(File.Exists(first));
        }

        using var recovery = Claim();
        Assert.Equal("Tercera versión", recovery.LoadNewest().Project.Name);
        Assert.Equal(3, recovery.Latest.Number);
    }

    [Fact]
    public void An_unwritable_session_lock_does_not_prevent_recovering_another_project()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var project = SerializationSamples.Rich();
        string first = LeavePending(project);
        string lockPath = Path.Combine(Path.GetDirectoryName(first)!, AutosaveSession.LockFileName);
        project.Name = "Segundo proyecto";
        string second = LeavePending(project);
        File.SetAttributes(lockPath, FileAttributes.ReadOnly);
        try
        {
            using var available = Claim();
            Assert.Equal(second, available.Latest.Path);
            available.Discard();
        }
        finally
        {
            File.SetAttributes(lockPath, FileAttributes.Normal);
        }

        using var retry = Claim();
        Assert.Equal(first, retry.Latest.Path);
        AutosaveSession.MarkRecovered(retry.Directory, retry.ProjectName, retry.ProjectPath);
        retry.Dispose();
        using (File.OpenRead(lockPath))
        {
            retry.Discard();
            Assert.True(File.Exists(lockPath));
        }

        File.SetAttributes(lockPath, FileAttributes.ReadOnly);
        try
        {
            retry.Discard();
            Assert.True(File.Exists(lockPath));
        }
        finally
        {
            File.SetAttributes(lockPath, FileAttributes.Normal);
        }

        Assert.Empty(AutosaveRecovery.FindRecoverable(_root.FullName));
    }

    [Fact]
    public void Damaged_latin1_labels_are_recovered_but_real_unicode_and_unconvertible_names_stay_intact()
    {
        var project = SerializationSamples.Rich();
        project.Name = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("Edición en Bogotá"));
        project.Media[0].Name = "CÂMERA SÃO PAULO";
        project.Sequences[0].Name = "SÃO PAULO 🎬";
        project.Media[0].Path = "Café/entrevista.mp4";
        var reopened = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(project));
        Assert.Equal("Edición en Bogotá", reopened.Name);
        Assert.Equal(project.Media[0].Name, reopened.Media[0].Name);
        Assert.Equal(project.Sequences[0].Name, reopened.Sequences[0].Name);
        Assert.Equal(project.Media[0].Path, reopened.Media[0].Path);
    }

    [Fact]
    public void A_non_list_transcript_cannot_replace_the_last_valid_project()
    {
        var project = SerializationSamples.Rich();
        string path = Path.Combine(_root.FullName, "Corte.rodaje");
        ProjectSerializer.Save(project, path);
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["schemaVersion"] = 16;
        root["transcripts"] = JsonNode.Parse("""[{"id":"t","mediaId":"media-video","words":{"t":"Hola"}}]""");
        var error = Assert.Throws<ProjectFormatException>(() => ProjectSerializer.Deserialize(root.ToJsonString()));
        Assert.IsType<System.Text.Json.JsonException>(error.InnerException);
        SerializationSamples.AssertDeepEqual(project, ProjectSerializer.Load(path));
    }

    [Theory]
    [InlineData(SubtitleFormat.WebVtt, ".vtt")]
    [InlineData(SubtitleFormat.Srt, ".srt")]
    public void Sidecars_have_portable_names_and_empty_cues_do_not_leave_a_hole_in_numbering(SubtitleFormat format, string extension)
    {
        string file = SubtitleFiles.SuggestedFileName("Corte/2", "Español", format);
        Assert.Equal("Corte_2 - Español" + extension, file);
        Assert.Equal("Español" + extension, SubtitleFiles.SuggestedFileName(" ", "Español", format));
        string path = Path.Combine(_root.FullName, file);
        SubtitleFiles.Write(path,
        [
            new SubtitleCue(Time.Zero, Time.FromSeconds(1), " \r\n \t"),
            new SubtitleCue(Time.FromSeconds(2), Time.FromSeconds(2) + Time.FromTicks(1), "Hola & adiós"),
        ]);
        var reopened = SubtitleFiles.Read(path);
        var only = Assert.Single(reopened.Cues);
        Assert.Equal(0, reopened.Skipped);
        Assert.Equal(("Hola & adiós", Time.FromSeconds(2), Time.FromSeconds(2.001)), (only.Text, only.Start, only.End));
        if (format == SubtitleFormat.Srt)
        {
            Assert.StartsWith("1\r\n", File.ReadAllText(path), StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("Hola &amp; adiós", File.ReadAllText(path), StringComparison.Ordinal);
        }
    }
}
