using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Tests.Session;

/// <summary>Los diálogos pendientes no pueden descartar ediciones nuevas ni guardar otro proyecto.</summary>
public sealed class HallazgosTanda2Tests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cambiar_proyecto_conserva_las_ediciones_hechas_durante_la_confirmacion(bool abrir, bool descartar) => UiThread.Run(async () =>
    {
        using var temp = new TempDirectory();
        string path = temp.File("Otro.rodaje");
        var answer = new TaskCompletionSource<bool>();
        var discard = new TaskCompletionSource<UnsavedChangesChoice>();
        var dialogs = new FakeDialogs { AskSave = () => discard.Task };
        var session = new EditorSession(new FakePlayback(), new FakeProber(), dialogs, new SequentialIdGenerator());
        ProjectSerializer.Save(session.Project, path);
        Project original = session.Project;
        if (descartar)
        {
            Assert.True(session.Execute(new RenameProjectCommand("Antes")));
        }
        else
        {
            session.BeforeProjectReplaced = () => answer.Task;
        }

        Task<bool> pending = abrir ? session.OpenProjectAsync(path) : session.NewProjectAsync();
        Assert.False(pending.IsCompleted);
        Assert.True(session.Execute(new RenameProjectCommand("Edición durante el aviso")));
        if (descartar)
        {
            discard.SetResult(UnsavedChangesChoice.Discard);
        }
        else
        {
            answer.SetResult(true);
        }

        Assert.False(await pending);
        Assert.Same(original, session.Project);
        Assert.Equal("Edición durante el aviso", session.Project.Name);
        Assert.True(session.IsDirty);
    });

    [Fact]
    public void Guardar_como_no_escribe_otro_proyecto_al_volver_del_selector() => UiThread.Run(async () =>
    {
        using var temp = new TempDirectory();
        string path = temp.File("Destino de A.rodaje");
        var choice = new TaskCompletionSource<string?>();
        var dialogs = new FakeDialogs { PickSave = () => choice.Task };
        var session = new EditorSession(new FakePlayback(), new FakeProber(), dialogs, new SequentialIdGenerator());
        Task<bool> saving = session.SaveAsAsync();
        Assert.False(saving.IsCompleted);
        Assert.True(await session.NewProjectAsync());
        Project current = session.Project;
        choice.SetResult(path);

        Assert.False(await saving);
        Assert.Same(current, session.Project);
        Assert.Null(session.FilePath);
        Assert.False(File.Exists(path));
        Assert.Empty(dialogs.SavedAs);
    });
}
