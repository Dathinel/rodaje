using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Packages;
using Rodaje.App.Tests.Crashes;

namespace Rodaje.App.Tests.Packages;

/// <summary>El aviso de avance corre en el pool o en la interfaz: su excepción no puede salir de ahí.</summary>
[Collection(nameof(UiTaskTests))] // Reporter es global.
public sealed class ThrottledProgressTests
{
    [Fact]
    public void UnAvisoQueLanza_SeInformaYElSiguienteLlega()
    {
        var error = new InvalidOperationException("falló al pintar el avance");
        var reported = new List<Exception>();
        var seen = new List<int>();
        var context = new QueuedContext();
        SynchronizationContext? previous = SynchronizationContext.Current;
        Action<Exception, bool>? reporter = UiTask.Reporter;
        UiTask.Reporter = (ex, _) => reported.Add(ex);
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            var progress = new ThrottledProgress<int>(value =>
            {
                seen.Add(value);
                if (value == 1) throw error;
            }, TimeSpan.Zero);

            progress.Report(1);
            context.Pump();
            progress.Report(2);
            context.Pump();

            Assert.Equal([1, 2], seen);
            Assert.Contains(error, reported);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            UiTask.Reporter = reporter;
        }
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

        public void Pump()
        {
            while (_queue.TryDequeue(out var next)) next.Callback(next.State);
        }
    }
}
