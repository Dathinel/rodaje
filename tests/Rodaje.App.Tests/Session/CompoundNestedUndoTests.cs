using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Session;

/// <summary>
/// Semillas 1006161 y 1016412 del fuzz largo: dentro de un compuesto anidado, deshacer la creación del compuesto de fuera
/// borraba esa secuencia de las migas de pan pero no de la ruta. La de dentro seguía existiendo, así que la sesión no subía,
/// y al volver («Salir del compuesto» o la miga) mostraba una secuencia que ya no estaba: KeyNotFoundException en
/// <see cref="EditorSession.Sequence"/> en la siguiente acción.
/// </summary>
public class CompoundNestedUndoTests
{
    /// <summary>Semilla 2000007. Un salto puede borrar a la vez el compuesto abierto y el medio del visor de origen.</summary>
    [Fact]
    public void SaltarAntesDelCompuestoYDelOrigen_NotificaConUnaSecuenciaValidaYPermiteRehacer() => UiThread.Run(async () =>
    {
        var playback = new FakePlayback();
        var prober = new FakeProber().Video("programa.mp4", 10).Video("origen.mp4", 30);
        var session = new EditorSession(playback, prober, new FakeDialogs(), new SequentialIdGenerator());
        await session.OpenFilesAsync([Path.GetFullPath("programa.mp4")]);
        string root = session.SequenceId;
        string duration = session.DurationText;
        int before = session.History.Count;
        session.SelectAll();
        Assert.True(session.CreateCompoundFromSelection());
        Assert.True(session.EnterCompound(session.MainTrack!.Clips.Single().Id));
        string nested = session.SequenceId;
        var imported = await session.ImportMediaAsync([Path.GetFullPath("origen.mp4")]);
        string media = Assert.Single(imported.MediaIds);
        Assert.True(session.OpenSource(media));
        session.MarkIn();
        Assert.NotEqual(duration, session.DurationText);
        int after = session.History.Count;

        int notifications = 0;
        void SourceChanged(object? sender, EventArgs e)
        {
            notifications++;
            Assert.Equal(root, session.Sequence.Id);
            Assert.Equal(root, Assert.Single(session.SequencePath).Id);
            Assert.Equal(duration, session.DurationText);
            Assert.False(session.IsSourceActive);
            Assert.Null(session.SourceMediaId);
            Assert.Null(session.SourceIn);
        }

        var sequenceChanges = new List<string>();
        void SequenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(session.SequenceId) or nameof(session.SequencePath))
            {
                sequenceChanges.Add(e.PropertyName);
                Assert.Equal(root, session.Sequence.Id);
                Assert.False(session.IsSourceActive);
                Assert.Null(session.SourceMediaId);
            }
        }

        session.PropertyChanged += SequenceChanged;
        session.SourceChanged += SourceChanged;
        Assert.True(session.JumpToHistory(before));
        session.SourceChanged -= SourceChanged;
        session.PropertyChanged -= SequenceChanged;
        Assert.Equal(1, notifications);
        Assert.Equal([nameof(session.SequenceId), nameof(session.SequencePath)], sequenceChanges);
        Assert.Null(session.Project.FindSequence(nested));
        Assert.Null(session.Project.FindMedia(media));
        Assert.Equal(root, playback.Loads[^1].SequenceId);
        Assert.True(session.JumpToHistory(after));
        Assert.NotNull(session.Project.FindSequence(nested));
        Assert.NotNull(session.Project.FindMedia(media));
        Assert.True(session.EnterCompound(session.MainTrack!.Clips.Single().Id));
        Assert.True(session.OpenSource(media));
        Assert.Equal(EditorSession.SourceSequenceId, playback.Loads[^1].SequenceId);
    });

    [Fact]
    public void DeshacerElCompuestoDeFuera_DesdeUnoAnidado_SubeAUnaSecuenciaQueExiste() => UiThread.Run(async () =>
    {
        var playback = new FakePlayback();
        var prober = new FakeProber().Video("a.mp4", 10).Video("b.mp4", 10);
        var session = new EditorSession(playback, prober, new FakeDialogs(), new SequentialIdGenerator());
        await session.OpenFilesAsync([Path.GetFullPath("a.mp4"), Path.GetFullPath("b.mp4")]);
        string root = session.SequenceId;

        session.Select([session.MainTrack!.Clips[0].Id]);
        Assert.True(session.CreateCompoundFromSelection());
        session.SelectAll();
        Assert.True(session.CreateCompoundFromSelection());
        Assert.True(session.EnterCompound(session.MainTrack!.Clips.Single().Id));
        Assert.True(session.EnterCompound(session.MainTrack!.Clips.Single(c => c.IsCompound).Id));

        session.Undo();

        Assert.NotNull(session.Project.FindSequence(session.SequenceId));
        Assert.Equal(root, session.SequenceId);
        Assert.Equal(root, playback.Loads[^1].SequenceId);
        Assert.All(session.SequencePath, s => Assert.NotNull(session.Project.FindSequence(s.Id)));
        Assert.Single(session.SequencePath);
        Assert.False(session.LeaveCompound());
        Assert.Equal(2, session.MainTrack!.Clips.Count);
    });
}
