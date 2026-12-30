using System.Text.Json;
using Rodaje.App.Services.Collab;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Collab;

public sealed class CollabRecoverySendTests
{
    [SalaFact]
    public async Task Una_peticion_de_reenvio_durante_otro_envio_no_se_pierde()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica a = host;
        await using Replica b = guest;
        Project after = a.Live.Clone();
        after.Sequences[0].Markers.Add(new Marker { Id = "separado", Name = "Conservar", Time = Time.FromSeconds(2) });
        Patch patch = PatchDiff.Create(SharedState.Capture(a.Live), SharedState.Capture(after), new ElementVersions(),
            new PatchHeader(Guid.NewGuid().ToString("N"), 0, b.Room.State.MyKey, "Conservar marcador"))!;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var journal = new CollabJournal(a.Room.RoomFolder);
        int sends = 0;
        await a.Ui.Post(() =>
        {
            a.Engine.Dispose();
            Assert.True(journal.Save(new JournalState(0, ProjectWire.ToJson(a.Live), null, [], [new JournalEntry("separated", patch)])));
            a.Attach(a.Live.Clone());
            a.Engine.SendRecoveryForTests = async (data, target, ct) =>
            {
                if (Interlocked.Increment(ref sends) == 1)
                {
                    entered.TrySetResult();
                    await release.Task.WaitAsync(ct); // El primer envío se pierde al cambiar la conexión.
                    return;
                }
                await a.Room.SendDirectAsync(data, target, ct);
                resent.TrySetResult();
            };
            a.Engine.StartAsHost();
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await a.Engine.SendSeparatedAsync(); // Un aviso de reconexión mientras el envío anterior sigue en vuelo.
        }
        finally
        {
            release.TrySetResult();
        }
        await resent.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await CollabHarness.Until(() => b.Engine.Unsettled.Items.Any(i => i.Id == patch.Id), "el reenvío guardado en el autor");
        await CollabHarness.Until(() => journal.Load(() => { })?.Entries.All(e => e.Kind != "separated") == true, "el acuse tras el reenvío");
        Assert.Equal(2, Volatile.Read(ref sends));
    }
}
