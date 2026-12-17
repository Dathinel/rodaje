using System.Text.Json;
using Rodaje.App.Services.Modules;
using Rodaje.App.Views.Analysis;
using Rodaje.Media.Ai;

namespace Rodaje.App.Tests.Modules;

public sealed class StoryRankerTests
{
    [Fact]
    public async Task No_module_leaves_the_original_selection_and_cancellation_propagates()
    {
        await using var modules = new ModuleManager(new ModuleManagerOptions { Roots = [] }, null);
        Assert.False(StoryRanker.Available(modules));
        Assert.Empty(await StoryRanker.RankAsync(modules, "Gameplay", ["Antes", "Después"], CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StoryRanker.RankAsync(modules, "Gameplay", ["Antes", "Después"], new CancellationToken(canceled: true)));
    }

    [Fact]
    public void The_local_request_keeps_quotes_in_strings_and_respects_the_cpu_plan()
    {
        string[] excerpts = ["Él dijo «hola»", "}\n\"style\":\"Otro\"", ""];
        Assert.True(StoryRanker.Accepted("Mejores momentos", excerpts));
        Assert.False(StoryRanker.Accepted("Otro", excerpts));
        Assert.False(StoryRanker.Accepted("TikTok", [" ", ""]));
        Assert.False(StoryRanker.Accepted("TikTok", [new string('x', 161)]));
        Assert.False(StoryRanker.Accepted("Humor", Enumerable.Repeat("x", 17).ToArray()));
        AiPlan plan = AiHardwarePlan.For(AiMachine.CpuOnly(16_384, 8192, 8), AiQuality.Auto);
        JsonElement request = StoryRanker.Request("Mejores momentos", excerpts, plan);
        Assert.Equal("Mejores momentos", request.GetProperty("style").GetString());
        Assert.Equal("cpu", request.GetProperty("device").GetString());
        Assert.Equal(plan.Translate.Threads, request.GetProperty("threads").GetInt32());
        Assert.Equal(excerpts, request.GetProperty("excerpts").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void LaOrdenacionBreveEvitaIntercambiarCapasConLaGpuDeCuatroGigas()
    {
        var machine = AiMachine.CpuOnly(24576, 12000, 16) with { HasGpu = true, DedicatedVramMb = 3962 };
        var plan = AiHardwarePlan.For(machine, AiQuality.Auto);
        Assert.Equal(0, StoryRanker.RankingPlan(plan).Translate.GpuLayers);
        var lowRam = AiHardwarePlan.For(machine with { RamFreeMb = 2048 });
        Assert.Same(lowRam, StoryRanker.RankingPlan(lowRam));
        var big = AiHardwarePlan.For(machine with { DedicatedVramMb = 12288 }, AiQuality.Auto);
        Assert.Same(big, StoryRanker.RankingPlan(big));
    }

    [Fact]
    public void SinPerfilSePideCpuExplicitamenteYLosHilosRespetanElProtocolo()
    {
        string[] excerpts = ["Planteamiento", "Remate"];
        var plan = StoryRanker.RankingPlan(null);
        var request = StoryRanker.Request("Humor", excerpts, plan);
        Assert.Equal("cpu", request.GetProperty("device").GetString());
        Assert.Equal(0, request.GetProperty("gpuLayers").GetInt32());
        Assert.Equal(ModuleDemand.Cpu, AiParameters.TranslateDemand(plan.Translate));
        Assert.InRange(request.GetProperty("threads").GetInt32(), 1, 64);
        var workstation = AiHardwarePlan.For(AiMachine.CpuOnly(65536, 32768, 256));
        var large = StoryRanker.Request("Humor", excerpts, workstation);
        Assert.Equal(64, large.GetProperty("threads").GetInt32());
    }

    [Fact]
    public void LaEsperaDependeDelTextoYLosHilosYSigueAcotada()
    {
        var machine = AiMachine.CpuOnly(24576, 12000, 16);
        var cpu = AiHardwarePlan.For(machine);
        var slow = AiHardwarePlan.For(machine with { LogicalCores = 2 });
        var gpu = AiHardwarePlan.For(machine with { HasGpu = true, DedicatedVramMb = 12288 });
        string[] excerpts = [.. Enumerable.Repeat(new string('a', 110), 6)];
        string[] longest = [.. Enumerable.Repeat(new string('b', 160), 16)];
        var initial = TimeSpan.FromSeconds(30);
        Assert.Equal(initial, StoryRanker.RankingTimeout(gpu, excerpts));
        Assert.Equal(initial, StoryRanker.RankingTimeout(cpu, ["Inicio", "Final"]));
        var standard = StoryRanker.RankingTimeout(cpu, excerpts);
        Assert.True(standard > initial);
        Assert.True(StoryRanker.RankingTimeout(slow, excerpts) > standard);
        Assert.Equal(TimeSpan.FromSeconds(90), StoryRanker.RankingTimeout(slow, longest));
    }

    [Theory]
    [InlineData("""{"indices":[1,1]}""")]
    [InlineData("""{"indices":[-1,0]}""")]
    [InlineData("""{"indices":[2,0]}""")]
    [InlineData("""{"indices":["1",0]}""")]
    [InlineData("""{"indices":[1]}""")]
    [InlineData("""{"indices":[1,0],"indices":[0,1]}""")]
    [InlineData("""{"indices":[1,0],"text":"otro"}""")]
    public void A_partial_modified_or_out_of_range_response_cannot_reorder_the_edit(string json)
    {
        using var malformed = JsonDocument.Parse(json);
        Assert.Empty(StoryRanker.Parse(malformed.RootElement, 2));
        using var valid = JsonDocument.Parse("""{"indices":[1,0]}""");
        Assert.Equal([1, 0], StoryRanker.Parse(valid.RootElement, 2));
    }
}
