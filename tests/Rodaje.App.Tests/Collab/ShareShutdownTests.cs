using System.Reflection;
using Rodaje.App.Services.Collab;

namespace Rodaje.App.Tests.Collab;

public sealed class ShareShutdownTests
{
    [Fact]
    public async Task Un_pedido_de_proyecto_que_arranca_tras_dispose_termina_sin_error()
    {
        await using var room = new RoomService(CollabHarness.Env(), new RecordingHandler());
        using var dir = new Rodaje.App.Tests.Support.TempDirectory();
        var share = new ProjectShareHost(room, new UnusedSource(), dir.Path);
        share.Dispose();
        await InvokeAsync(share, "ServeAsync", "miembro");
    }

    [Fact]
    public async Task Un_pedido_de_proxy_que_arranca_tras_dispose_termina_sin_error()
    {
        await using var room = new RoomService(CollabHarness.Env(), new RecordingHandler());
        using var dir = new Rodaje.App.Tests.Support.TempDirectory();
        var share = new ProxyShareHost(room, new UnusedMaker(), dir.Path);
        share.Dispose();
        await InvokeAsync(share, "ServeAsync", "miembro", new string('a', 64));
    }

    private static Task InvokeAsync(object target, string method, params object[] args) =>
        (Task)target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args)!;

    private sealed class UnusedSource : ICollabProjectSource
    {
        public Task<ProjectSnapshot> CaptureAsync(IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No debe fotografiar tras cerrar.");
    }
    private sealed class UnusedMaker : IRoomProxyMaker
    {
        public Task<RoomProxy?> MakeAsync(string mediaHash, string folder, IProgress<double>? progress, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No debe crear el proxy tras cerrar.");
    }
}
