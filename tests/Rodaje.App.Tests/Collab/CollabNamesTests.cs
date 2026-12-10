using System.Security.Cryptography;
using Dathinel.Sala;
using Rodaje.App.Services.Collab;

namespace Rodaje.App.Tests.Collab;

/// <summary>Dos claves con el mismo nombre: la sala lo avisa y las aprobaciones enseñan las cuatro palabras.</summary>
public sealed class CollabNamesTests
{
    private static readonly string K1 = new('1', 64), K2 = new('2', 64);

    private static RoomMember Member(string key, string alias, string phrase) => new(key, alias, Rol.Editar, false, false, phrase, 0);

    [Fact]
    public void Un_alias_que_ya_lleva_otra_clave_esta_cogido_y_el_de_la_misma_clave_no()
    {
        RoomMember[] members = [Member(K1, "Ana", "uno-dos-tres-cuatro")];

        Assert.True(CollabNames.AliasTaken("Ana", K2, members));
        Assert.True(CollabNames.AliasTaken("ANA", K2, members));
        Assert.False(CollabNames.AliasTaken("Ana", K1, members));
        Assert.False(CollabNames.AliasTaken("Luis", K2, members));
    }

    [Fact]
    public void Las_aprobaciones_llevan_las_cuatro_palabras_solo_si_el_alias_esta_repetido()
    {
        RoomMember ana = Member(K1, "Ana", "uno-dos-tres-cuatro"), otra = Member(K2, "ana", "sol-mar-rio-pan"), luis = Member(K2, "Luis", "sol-mar-rio-pan");

        Assert.Equal("Ana", CollabNames.Label(ana, [ana, luis]));
        string repeated = CollabNames.Label(otra, [ana, otra]);
        Assert.Equal("ana (sol-mar-rio-pan)", repeated);
        Assert.Contains("sol-mar-rio-pan", new OriginalAsk(K2, repeated, "boda.mp4", 100).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("uno-dos", new OriginalAsk(K1, CollabNames.Label(ana, [ana, luis]), "boda.mp4", 100).Text, StringComparison.Ordinal);
    }

    private sealed class OneFile(string path) : IOriginalSource
    {
        public Task<OriginalFile?> FindAsync(string mediaHash, CancellationToken cancellationToken) =>
            Task.FromResult<OriginalFile?>(new OriginalFile(path, new FileInfo(path).Length, "boda"));
    }

    [SalaFact]
    public async Task Quien_entra_con_el_nombre_de_otro_pide_un_original_y_la_pregunta_lleva_sus_palabras()
    {
        await using RoomService host = new(CollabHarness.Env(), new RecordingHandler());
        await using RoomService guest = new(CollabHarness.Env(), new RecordingHandler());
        await host.HostAsync("Ana", CollabHarness.TempFolder());
        CollabInvitation invite = await host.CreateInviteAsync(TimeSpan.FromMinutes(10));
        Task joining = guest.JoinAsync(invite.Link, "Ana", CollabHarness.TempFolder());
        await CollabHarness.Until(() => host.State.Requests.Count == 1, "la solicitud");
        RoomRequest request = host.State.Requests[0];
        Assert.True(CollabNames.AliasTaken(request.Alias, request.Key, host.State.Members));
        await host.ApproveAsync(request.Key, Rol.Mirar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));
        await CollabHarness.Until(() => host.State.Members.Count == 2, "los dos miembros");

        byte[] data = RandomNumberGenerator.GetBytes(100_000);
        string path = Path.Combine(host.RoomFolder, "boda.mp4");
        File.WriteAllBytes(path, data);
        List<OriginalAsk> asks = [];
        using OriginalShareHost share = new(host, new OneFile(path), host.RoomFolder,
            (ask, _) => { lock (asks) { asks.Add(ask); } return Task.FromResult(OriginalDecision.Refuse); });

        await Assert.ThrowsAsync<CollabException>(() => OriginalShareGuest.RequestAsync(guest,
            new MediaManifestEntry("m1", "boda.mp4", data.Length, Convert.ToHexStringLower(SHA256.HashData(data))),
            Path.Combine(guest.RoomFolder, RoomOriginals.FolderName)).WaitAsync(TimeSpan.FromSeconds(30)));

        OriginalAsk asked = Assert.Single(asks);
        Assert.Contains(request.Phrase, asked.Text, StringComparison.Ordinal);
    }
}
