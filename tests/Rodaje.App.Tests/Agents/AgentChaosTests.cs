using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Xunit.Abstractions;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentChaosTests(ITestOutputHelper output)
{
    [Fact]
    public void VeinteSemillas_MilOrdenes_ValidasAtomicasYReversibles() => UiThread.Run(async () =>
    {
        var clock = Stopwatch.StartNew();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int successes = 0;
        int failures = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
            foreach (double seconds in new[] { 6.0, 5.017 })
            {
                var media = new MediaRef { Id = session.Ids.NewId("media"), Path = "caos.mp4" };
                MediaSamples.Video(media.Path, seconds, 320, 180, Rational.Fps30, true).ApplyTo(media);
                session.Project.Media.Add(media);
            }
            string initial = ProjectSerializer.Serialize(session.Project);
            SynchronizationContext ui = SynchronizationContext.Current!;
            var agent = new AgentDispatcher(session, new AppSettings(), new AgentPaths([]), a => ui.Post(_ => a(), null), AgentCatalog.Orders);
            var random = new Random(seed);
            var repeat = new Random(seed);
            for (int step = 1; step <= 1000; step++)
            {
                JsonObject sequence = await agent.ExecuteAsync("secuencia");
                JsonObject state = await agent.ExecuteAsync("estado");
                (string name, JsonElement args) = AgentChaos.Next(random, sequence, state);
                var same = AgentChaos.Next(repeat, sequence, state);
                string context = $"Semilla {seed}, paso {step}: {name} {args}";
                Assert.True(name == same.Name && args.GetRawText() == same.Arguments.GetRawText(), context);
                Assert.True(AgentCatalog.Find(name)!.Kind == AgentOrderKind.Edit || name is "deshacer" or "rehacer", context);
                seen.Add(name);
                string before = ProjectSerializer.Serialize(session.Project);
                int undo = session.History.Count;
                int redo = session.History.RedoCount;
                try
                {
                    await agent.ExecuteAsync(name, args);
                    successes++;
                }
                catch (AgentException ex)
                {
                    Assert.True(ex.Code != AgentErrorCodes.Internal && AgentErrorCodes.All.Contains(ex.Code), $"{context}: {ex.Code}: {ex.Message}");
                    Assert.True(before == ProjectSerializer.Serialize(session.Project), $"{context}: un rechazo cambió el proyecto");
                    Assert.True(undo == session.History.Count && redo == session.History.RedoCount, $"{context}: un rechazo cambió el historial");
                    failures++;
                }
                IReadOnlyList<string> errors = ModelValidator.Validate(session.Project);
                Assert.True(errors.Count == 0, $"{context}: {string.Join("; ", errors)}");
                Assert.True(session.History.Count < session.History.Limit, $"{context}: se perdería el estado inicial por el límite del historial");
            }
            while (session.History.CanUndo) await agent.ExecuteAsync("deshacer");
            Assert.True(initial == ProjectSerializer.Serialize(session.Project), $"Semilla {seed}: deshacer todo no devuelve el proyecto inicial");
        }
        Assert.All(AgentCatalog.Orders.Where(o => o.Kind == AgentOrderKind.Edit || o.Name is "deshacer" or "rehacer"), o => Assert.Contains(o.Name, seen));
        Assert.True(successes > failures, $"Éxitos: {successes}; rechazos: {failures}");
        output.WriteLine($"20 semillas × 1000 órdenes: {successes} éxitos, {failures} rechazos; {clock.Elapsed.TotalSeconds:F2} s.");
        // 20 s sola, pero pasa de los 120 s de costumbre cuando otras suites ocupan todos los núcleos.
    }, TimeSpan.FromMinutes(6));
}
