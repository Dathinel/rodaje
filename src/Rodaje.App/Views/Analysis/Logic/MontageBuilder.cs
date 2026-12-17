using Rodaje.App.Services.Titles;
using Rodaje.App.Views.Subtitles;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Views.Analysis;

/// <summary>Compone medios originales en una secuencia independiente. No lee ni modifica los efectos de la secuencia de trabajo.</summary>
internal static class MontageBuilder
{
    internal static Sequence Build(Project project, Sequence original, MontageOptions options, IReadOnlyList<MontageCut> cuts,
        IReadOnlyList<MontageSource> support, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var ids = GuidIdGenerator.Instance;
        bool narration = options.Preset.Style == MontageStyle.Narration;
        bool vertical = options.Preset.Style == MontageStyle.Short;
        var video = new Track { Id = ids.NewId("track"), Name = narration ? "Planos de apoyo" : "Montaje", Kind = TrackKind.Video };
        var audio = new Track { Id = ids.NewId("track"), Name = narration ? "Narración" : "Sonido directo", Kind = TrackKind.Audio };
        string name = "Montaje · " + options.Preset.Label;
        string unique = name;
        for (int n = 2; project.Sequences.Exists(s => s.Name == unique); n++)
        {
            unique = $"{name} {n}";
        }

        var sequence = new Sequence
        {
            Id = ids.NewId("montaje"), Name = unique, FrameRate = original.FrameRate, SampleRate = original.SampleRate,
            Width = vertical ? 1080 : original.Width, Height = vertical ? 1920 : original.Height, ColorSpace = original.ColorSpace,
            VideoTracks = [video], AudioTracks = [audio],
        };
        var context = new EditContext(project, sequence, ids);
        var captions = new List<SpeechSegment>();
        var windows = new TranscriptWindows();
        Time cursor = Time.Zero;
        foreach (MontageCut cut in cuts)
        {
            token.ThrowIfCancellationRequested();
            var source = cut.Input.Source;
            var media = source.Media;
            Time plannedStart = Time.FromSeconds(cut.Start);
            Time plannedEnd = narration ? source.Out - source.In : Time.FromSeconds(cut.End);
            Time start = Time.Max(Time.Zero, plannedStart.SnapToFrame(sequence.FrameRate));
            Time end = narration ? plannedEnd : Time.Min(source.Out - source.In, plannedEnd.SnapToFrame(sequence.FrameRate));

            if (end <= start)
            {
                continue;
            }

            string? link = media.HasAudio && media.HasVideo && !narration ? ids.NewId("link") : null;
            Clip MakeClip() => new()
            {
                Id = ids.NewId("clip"), MediaId = media.Id, SourceIn = source.In + start, SourceOut = source.In + end,
                Start = cursor, LinkId = link,
            };
            if (media.HasVideo && !narration)
            {
                Clip clip = MakeClip();
                video.Clips.Add(clip);
                if (options.Fill && (vertical || options.Preset.Style == MontageStyle.Travel))
                    FillFrame(clip, media, sequence);
            }

            if (media.HasAudio)
            {
                var sound = MakeClip();
                if (options.Preset.Style == MontageStyle.Travel) SoftenAmbience(sound, cut);
                audio.Clips.Add(sound);
            }

            if (options.Captions)
            {
                // El ajuste al fotograma puede incluir milisegundos de la palabra vecina. Limitar el
                // texto al corte previsto, manteniendo los tiempos relativos al inicio real del clip.
                AppendCaptions(captions, windows, cut.Input.Transcript, cursor - start,
                    Time.Max(start, plannedStart), Time.Min(end, plannedEnd));
            }

            cursor += end - start;
        }

        if (cursor <= Time.Zero)
        {
            throw new EditException("No queda material de al menos un fotograma. Prueba otra toma.");
        }

        if (narration)
        {
            Cover(video, cuts[0].Input, support, windows, options.Pace, sequence.FrameRate, cursor, token);
            if (options.Fill)
            {
                var byId = support.DistinctBy(s => s.Media.Id).ToDictionary(s => s.Media.Id, s => s.Media);
                foreach (Clip shot in video.Clips) FillFrame(shot, byId[shot.MediaId], sequence);
            }
        }

        if (captions.Count > 0)
        {
            SubtitleLayout? layout = sequence.Height > sequence.Width
                ? SubtitleLayout.Default with { MaxLineChars = 22, MaxDuration = Time.FromSeconds(3.5) } : null;
            AutoSubtitles.Apply(context, captions, SubtitleStyles.NewSubtitle(sequence), layout);
            // El mínimo de lectura de un subtítulo nunca debe añadir negro al final del montaje.
            foreach (Track track in sequence.VideoTracks.Where(t => t.Role == TrackRoles.Subtitles))
            {
                track.Clips.RemoveAll(c => c.Start >= cursor);
                if (options.RaiseCaptions)
                {
                    // Mantener libre el cuarto inferior para letras, marcadores y rótulos ya grabados.
                    foreach (Clip caption in track.Clips)
                    {
                        var transform = caption.Effects.FirstOrDefault(fx => fx.Type == BuiltInEffects.Transform);
                        if (transform?.Parameters.TryGetValue(BuiltInEffects.TransformParameters.Y, out var y) == true)
                            y.Value = 0.15 * sequence.Height;
                    }
                }

                if (track.Clips.Count > 0 && track.Clips[^1].End > cursor)
                {
                    Clip last = track.Clips[^1];
                    last.SourceOut = last.SourceIn + (cursor - last.Start);
                }
            }
        }

        return sequence;
    }

    private static void FillFrame(Clip clip, MediaRef media, Sequence sequence)
    {
        if (media.Width <= 0 || media.Height <= 0) return;
        double ratio = (double)media.Width * sequence.Height / (media.Height * (double)sequence.Width);
        double scale = Math.Min(100, Math.Max(ratio, 1 / ratio));
        if (scale <= 1.001) return;
        clip.Effects.Add(new EffectInstance
        {
            Id = GuidIdGenerator.Instance.NewId("effect"), Type = BuiltInEffects.Transform,
            Parameters = { [BuiltInEffects.TransformParameters.Scale] = new Parameter { Value = scale } },
        });
    }

    // Los sonidos de ambiente de tomas independientes pueden tener niveles muy distintos.
    // Atenuar ambientes fuertes sin amplificar el ruido de otros planos ni tocar la voz en off.
    private static void SoftenAmbience(Clip clip, MontageCut cut)
    {
        var sound = cut.Input.Sound;
        int start = Math.Max(0, (int)(cut.Start / MontagePlanner.SoundStep));
        int end = Math.Min(sound.Count, (int)Math.Ceiling(cut.End / MontagePlanner.SoundStep));
        double gain = 0;
        if (end > start)
        {
            var levels = sound.Skip(start).Take(end - start).Order().ToArray();
            gain = Math.Clamp(-26 - levels[levels.Length / 2], -10, 0);
        }

        double fade = Math.Min(0.14, clip.Duration.ToSeconds() / 4);
        clip.Effects.Add(new EffectInstance
        {
            Id = GuidIdGenerator.Instance.NewId("effect"), Type = BuiltInEffects.Audio,
            Parameters =
            {
                [BuiltInEffects.AudioParameters.GainDb] = new Parameter { Value = gain },
                [BuiltInEffects.AudioParameters.FadeIn] = new Parameter { Value = fade },
                [BuiltInEffects.AudioParameters.FadeOut] = new Parameter { Value = fade },
            },
        });
    }

    // El orden de un Short puede saltar hacia atrás. Un índice por lista permite buscar el primer
    // solapamiento también dentro de un párrafo largo. Solo vive mientras se prepara esta secuencia.
    internal sealed class TranscriptWindows
    {
        private readonly Dictionary<object, Time[]> _ends = new(ReferenceEqualityComparer.Instance);

        public IEnumerable<SpeechSegment> Phrases(IReadOnlyList<SpeechSegment> transcript, Time from, Time to) =>
            Within(transcript, from, to, static s => s.Start, static s => s.End);

        public IEnumerable<SpeechWord> Words(IReadOnlyList<SpeechWord> words, Time from, Time to) =>
            Within(words, from, to, static w => w.Start, static w => w.End);

        // Los inicios están ordenados, los finales pueden solaparse. Buscar sobre el mayor final hasta cada posición.
        private IEnumerable<T> Within<T>(IReadOnlyList<T> items, Time from, Time to, Func<T, Time> start, Func<T, Time> end)
        {
            int first = 0;
            if (from > Time.Zero && items.Count > 16)
            {
                if (!_ends.TryGetValue(items, out Time[]? ends))
                {
                    ends = new Time[items.Count];
                    Time latest = Time.Zero;
                    for (int i = 0; i < items.Count; i++) ends[i] = latest = Time.Max(latest, end(items[i]));
                    _ends.Add(items, ends);
                }

                int limit = ends.Length;
                while (first < limit)
                {
                    int middle = first + ((limit - first) / 2);
                    if (ends[middle] <= from) first = middle + 1;
                    else limit = middle;
                }
            }

            for (int i = first; i < items.Count; i++)
            {
                T item = items[i];
                if (start(item) >= to) yield break;
                if (end(item) > from) yield return item;
            }
        }

        public IEnumerable<string> Text(IReadOnlyList<SpeechSegment> transcript, Time from, Time to)
        {
            foreach (SpeechSegment phrase in Phrases(transcript, from, to))
            {
                if (phrase.Words is not { Count: > 0 } words)
                {
                    yield return phrase.Text;
                    continue;
                }

                foreach (SpeechWord word in Words(words, from, to)) yield return word.Text;
            }
        }
    }

    private static void AppendCaptions(List<SpeechSegment> captions, TranscriptWindows windows,
        IReadOnlyList<SpeechSegment> transcript, Time offset, Time from, Time to)
    {
        foreach (SpeechSegment phrase in windows.Phrases(transcript, from, to))
        {
            if (phrase.Words is not { Count: > 0 } timed)
            {
                captions.Add(new(Time.Max(from, phrase.Start) + offset, Time.Min(to, phrase.End) + offset, phrase.Text));
                continue;
            }

            var words = windows.Words(timed, from, to)
                .Select(w => new SpeechWord(Time.Max(from, w.Start) + offset, Time.Min(to, w.End) + offset, w.Text)).ToArray();
            if (words.Length > 0)
            {
                captions.Add(new(words[0].Start, words[^1].End, string.Join(" ", words.Select(w => w.Text)), words));
            }
        }
    }

    private static void Cover(Track track, MontageSignals narration, IReadOnlyList<MontageSource> material, TranscriptWindows windows, double pace,
        Rational rate, Time duration, CancellationToken token)
    {
        var pool = material.Where(s => s.Media.HasVideo && s.Media.Id != narration.Source.Media.Id && s.Seconds >= 0.5).ToList();
        if (pool.Count == 0)
        {
            throw new EditException("Elige al menos un video o una foto de apoyo además de la narración.");
        }

        int[] uses = new int[pool.Count];
        Time[] offsets = new Time[pool.Count];
        // Los nombres no cambian entre planos. Sin transcripción o con un solo apoyo no hay nada que comparar.
        string[][]? keywords = narration.Transcript.Count > 0 && pool.Count > 1
            ? [.. pool.Select(s => Path.GetFileNameWithoutExtension(s.Media.Name)
                .Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 4).ToArray())]
            : null;
        int previous = -1;
        Time at = Time.Zero;
        int nextPause = 0;
        while (at < duration)
        {
            token.ThrowIfCancellationRequested();
            if (track.Clips.Count >= 5000)
            {
                throw new EditException("La narración necesita más de 5000 planos. Usa tomas más largas o monta por partes.");
            }

            double now = at.ToSeconds(), target = now + (4.5 / pace);
            while (nextPause < narration.Speech.Count && narration.Speech[nextPause].End < target - 1.2)
            {
                nextPause++;
            }

            if (nextPause < narration.Speech.Count && narration.Speech[nextPause].End < target + 1.2)
            {
                target = narration.Speech[nextPause].End + 0.1;
            }

            Time until = Time.Min(duration, Time.FromSeconds(target).SnapToFrame(rate));
            if (until <= at || duration - until < Time.FromSeconds(0.7)) until = duration;
            string words = keywords is null ? "" : string.Join(' ', windows.Text(narration.Transcript, at, until));
            // Sin texto que comparar, la puntuación por número de usos equivale a rotar en orden.
            int choice = track.Clips.Count % pool.Count;
            double best = double.NegativeInfinity;
            for (int i = 0; keywords is not null && i < pool.Count; i++)
            {
                double score = -uses[i] - (previous == i ? 3 : 0);
                if (words.Length > 0 && score + 1.5 > best)
                {
                    foreach (string keyword in keywords[i])
                    {
                        if (!words.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                        score += 1.5;
                        break;
                    }
                }

                if (score > best)
                {
                    (choice, best) = (i, score);
                    if (best == (words.Length == 0 ? 0 : 1.5)) break;
                }
            }

            var selected = pool[choice];
            Time left = selected.Out - selected.In - offsets[choice];
            if (left < Time.FromSeconds(0.5))
            {
                offsets[choice] = Time.Zero;
                left = selected.Out - selected.In;
            }

            Time start = selected.In + offsets[choice];
            Time span = Time.Min(until - at, left);
            track.Clips.Add(new Clip
            {
                Id = GuidIdGenerator.Instance.NewId("clip"), MediaId = selected.Media.Id,
                SourceIn = start, SourceOut = start + span, Start = at,
            });
            offsets[choice] += span;
            uses[choice]++;
            at += span;
            previous = choice;
        }
    }
}
