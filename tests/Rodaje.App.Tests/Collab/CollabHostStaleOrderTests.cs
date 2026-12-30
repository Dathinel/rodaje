using System.Reflection;
using System.Text.Json;
using Dathinel.Sala;
using Rodaje.App.Services;
using Rodaje.App.Services.Collab;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Collab;

public sealed class CollabHostStaleOrderTests
{
    private static EditorSession Session() => new(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());

    [SalaFact]
    public void Una_orden_en_curso_al_cerrar_no_contamina_el_proyecto_de_la_sala_siguiente() => UiThread.Run(async () =>
    {
        using var folder = new TempDirectory();
        SynchronizationContext ui = SynchronizationContext.Current!;
        using var host = new CollabHost(folder.Path, a => ui.Post(_ => a(), null), "1.0.4", CollabHarness.RedPath, red: () => Red.SinRele);
        try
        {
            EditorSession first = Session();
            host.BindSession(first);
            await host.Room.HostAsync("Ana", folder.File("sala-1"));
            Assert.True(host.StartEditing(null));
            Project changed = first.Project.Clone();
            changed.Sequences[0].Name = "Orden de la sala anterior";
            Patch patch = PatchDiff.Create(SharedState.Capture(first.Project), SharedState.Capture(changed), new ElementVersions(),
                new PatchHeader(Guid.NewGuid().ToString("N"), 0, host.Room.State.MyKey, "Renombrar"))!;
            using JsonDocument doc = JsonDocument.Parse(PatchWire.ToJson(patch));
            var ordered = new Ordenado(0, 1, Guid.NewGuid(), host.Room.State.MyKey, doc.RootElement.Clone());
            object sala = typeof(RoomService).GetField("_sala", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host.Room)!;
            var handler = (ICollabPayloadHandler)typeof(CollabHost).GetField("_switch", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            MethodInfo onSala = typeof(RoomService).GetMethod("OnSala", BindingFlags.Instance | BindingFlags.NonPublic)!;
            using var release = new ManualResetEventSlim();
            TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            host.Room.StateChanged += state => { if (state.Phase == RoomPhase.Closed) closed.TrySetResult(); };
            bool delivered = false;
            await Task.Run(async () =>
            {
                Task delivery = Task.Run(() => onSala.Invoke(host.Room, [sala, (Action)(() =>
                {
                    entered.TrySetResult();
                    if (!release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("No se soltó la orden retenida.");
                    handler.Apply(ordered);
                    delivered = true;
                })]));
                Task? closing = null;
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    RoomState readable = await Task.Run(() => host.Room.State).WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Equal(RoomPhase.Hosting, readable.Phase);
                    closing = Task.Run(() => host.Room.LeaveAsync());
                    await Task.WhenAny(closed.Task, Task.Delay(2000));
                }
                finally
                {
                    release.Set();
                    await delivery;
                    if (closing is not null) await closing;
                }
            });
            Assert.True(delivered, "La orden retenida debe entregarse, sin agotar su espera.");

            EditorSession next = Session();
            string original = next.Sequence.Name;
            host.BindSession(next);
            await host.Room.HostAsync("Ana", folder.File("sala-2"));
            Assert.True(host.StartEditing(null));
            await Task.Delay(100);

            Assert.Equal(original, next.Sequence.Name);
            Assert.False(next.IsDirty);
        }
        finally { await host.Room.DisposeAsync(); }
    });
}
