using System.Diagnostics;
using Rodaje.App.Services.Titles;
using Rodaje.App.Views.Timeline;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Xunit.Abstractions;

namespace Rodaje.App.Tests.Performance;

public sealed class TimelinePointerScalingTests(ITestOutputHelper output)
{
    [Trait("Categoria", "Rendimiento")]
    [Theory]
    [InlineData(200)]
    [InlineData(2000)]
    public void Mover_el_puntero_por_el_ultimo_corte_libre(int count)
    {
        var track = new Track { Id = "v" };
        for (int i = 0; i < count; i++)
        {
            string id = $"c{i}";
            if (i > 0 && i % 2 == 0)
            {
                track.Transitions.Add(new TransitionInstance
                {
                    Id = $"t{i}", Type = BuiltInTransitions.Crossfade, From = track.Clips[^1].Id, To = id, Duration = Time.FromSeconds(0.5),
                });
            }

            track.Clips.Add(new Clip { Id = id, Start = Time.FromSeconds(i), SourceOut = Time.FromSeconds(1) });
        }

        var layout = TrackLayout.Build(new Sequence { VideoTracks = [track] }, track);
        var viewport = new TimelineViewport { Width = 1000, PixelsPerSecond = 100, ScrollX = (count - 6) * 100 };
        double y = layout.Rows[0].Top + (layout.Rows[0].Height / 2);
        TransitionHit Hit() => TransitionPlanning.Hit(layout, viewport, 500, y, track);

        Assert.Equal(TransitionHitKind.AutoCrossfade, Hit().Kind);
        Measure($"Puntero, {count} clips", Hit, hit => Assert.Same(track.Clips[^2], hit.From));
    }

    [Trait("Categoria", "Rendimiento")]
    [Theory]
    [InlineData(200)]
    [InlineData(2000)]
    public void Medir_rotulos_y_sincronia_del_montaje_completo(int count)
    {
        var video = new Track { Id = "v" };
        var audio = new Track { Id = "a", Kind = TrackKind.Audio };
        var sequence = new Sequence { VideoTracks = [video], AudioTracks = [audio] };
        var project = new Project { Sequences = [sequence] };
        for (int i = 0; i < count; i++)
        {
            string id = $"m{i}";
            project.Media.Add(new MediaRef { Id = id, Name = $"Toma {i}" });
            foreach (Track track in sequence.AllTracks)
            {
                track.Clips.Add(new Clip
                {
                    Id = $"{track.Id}{i}", MediaId = id, LinkId = $"enlace{i}", Start = Time.FromSeconds(i), SourceOut = Time.FromSeconds(1),
                });
            }
        }

        int Names()
        {
            var names = new ClipLabels.TimelineNames(project);
            int length = 0;
            foreach (Track track in sequence.AllTracks)
            {
                foreach (Clip clip in track.Clips)
                {
                    length += names.Get(clip).Length;
                }
            }

            return length;
        }

        int expected = 2 * project.Media.Sum(m => m.Name.Length);
        Measure($"Nombres, {count} pares", Names, n => Assert.Equal(expected, n));
        Measure($"Sincronía, {count} pares", () => LinkSync.Find(sequence), offsets => Assert.Empty(offsets));
    }

    private void Measure<T>(string name, Func<T> action, Action<T> check)
    {
        check(action());
        const int Runs = 31;
        double[] times = new double[Runs];
        long[] bytes = new long[Runs];
        for (int i = 0; i < Runs; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            T result = action();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            bytes[i] = GC.GetAllocatedBytesForCurrentThread() - before;
            check(result);
        }

        Array.Sort(times);
        Array.Sort(bytes);
        output.WriteLine($"{name}: mediana de {Runs} pasadas, {times[Runs / 2]:F1} µs, {bytes[Runs / 2]:N0} B");
    }
}
