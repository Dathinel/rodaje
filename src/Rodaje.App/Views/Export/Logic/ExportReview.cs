using Rodaje.App.Views.Player;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Offline;
using Rodaje.Engine.Presentation;
using Rodaje.Export;
using Rodaje.Media.Export;
using Rodaje.Playback.Composition;
using Rodaje.Text;

namespace Rodaje.App.Views.Export;

internal enum ReviewKind { MissingFile, PictureGap, Subtitle, AudioPeak }

internal sealed record ReviewFinding(ReviewKind Kind, Time Start, Time End, string? ClipId, string Title, string Advice)
{
    public string Interval => $"{Timecode.Format(Start)} – {Timecode.Format(End)}";
}

/// <summary>Revisión voluntaria del rango de una copia. Nunca cambia el proyecto ni decide si se puede exportar.</summary>
internal sealed class ExportReview
{
    private readonly List<ReviewFinding> _findings = [];

    private ExportReview(ExportRange range) => Range = range;

    public ExportRange Range { get; }

    public IReadOnlyList<ReviewFinding> Findings => _findings;

    public bool HasAudio { get; private set; }

    public bool MissingAudio { get; private set; }

    public int Subtitles { get; private set; }

    public int Unmeasured { get; private set; }

    public bool CanMeasureAudio => HasAudio && !MissingAudio && Range.Duration > Time.Zero;

    public static ExportReview Analyze(ExportRequest request, CancellationToken token, Func<string, bool>? exists = null)
    {
        token.ThrowIfCancellationRequested();
        Sequence source = request.Project.GetSequence(request.SequenceId);
        Sequence sequence = CompoundOps.Flatten(request.Project, source);
        ExportRange range = request.Range ?? new ExportRange(Time.Zero, source.Duration);
        var review = new ExportReview(new ExportRange(Time.Max(Time.Zero, range.Start), Time.Min(source.Duration, range.End)));
        if (review.Range.Duration <= Time.Zero)
        {
            return review;
        }

        review.Scan(sequence, request, exists ?? File.Exists, token);
        review.Sort();
        return review;
    }

    private void Scan(Sequence sequence, ExportRequest request, Func<string, bool> exists, CancellationToken token)
    {
        string directory = request.ProjectDirectory ?? Environment.CurrentDirectory;
        Dictionary<string, MediaRef> media = request.Project.IndexMedia();
        var missing = new Dictionary<string, ReviewFinding>(StringComparer.Ordinal);
        var available = new Dictionary<string, bool>(StringComparer.Ordinal);
        var picture = new List<ExportRange>();
        using TitleFontSet fonts = new();
        ExportSettings settings = request.Settings;
        bool drawSubtitles = settings.Subtitles != SubtitleExport.Embedded || !FfmpegPipeSinkOptions.AllowsSoftSubtitles(settings.Container);
        foreach (Track track in sequence.AllTracks)
        {
            bool video = track.Kind == TrackKind.Video;
            if (video ? settings.Video is null || track.Hidden : settings.Audio is null || track.Muted)
            {
                continue;
            }

            bool subtitles = video && track.Role == TrackRoles.Subtitles;
            if (subtitles && !drawSubtitles)
            {
                continue;
            }

            foreach (Clip clip in track.Clips)
            {
                token.ThrowIfCancellationRequested();
                if (!clip.Enabled || clip.End <= Range.Start || clip.Start >= Range.End)
                {
                    continue;
                }

                Time start = Time.Max(clip.Start, Range.Start);
                Time end = Time.Min(clip.End, Range.End);
                if (clip.Generator is { } generator)
                {
                    if (subtitles && generator.Kind == GeneratorKinds.Text && !string.IsNullOrWhiteSpace(generator.Text))
                    {
                        CheckSubtitle(sequence, clip, generator, fonts, settings.Video!, start, end);
                    }
                    else if (video && (generator.Kind == GeneratorKinds.Template || !string.IsNullOrWhiteSpace(generator.Text)))
                    {
                        picture.Add(new ExportRange(start, end));
                    }

                    continue;
                }

                media.TryGetValue(clip.MediaId, out MediaRef? file);
                if (file is not null && (video ? !file.HasVideo : !file.HasAudio))
                {
                    continue;
                }

                if (video)
                {
                    // Un archivo perdido ya tiene su propio aviso, el clip no es un espacio vacío.
                    picture.Add(new ExportRange(start, end));
                }
                else
                {
                    HasAudio = true;
                }

                if (!available.TryGetValue(clip.MediaId, out bool present))
                {
                    present = file is { Path.Length: > 0 } && exists(file.ResolvePath(directory));
                    available.Add(clip.MediaId, present);
                }

                if (!present)
                {
                    MissingAudio |= !video;
                    if (!missing.TryGetValue(clip.MediaId, out ReviewFinding? first) || first.Start > start)
                    {
                        string name = file is { Name.Length: > 0 } ? file.Name
                            : file is { Path.Length: > 0 } ? Path.GetFileName(file.Path) : clip.MediaId;
                        missing[clip.MediaId] = new ReviewFinding(ReviewKind.MissingFile, start, end, clip.Id,
                            $"No se encuentra «{name}»", "Comprueba la unidad y vuelve a vincular el archivo desde la biblioteca.");
                    }
                }
            }
        }

        _findings.AddRange(missing.Values);
        if (picture.Count > 1)
        {
            CheckGaps(picture, settings.Video!.FrameRate ?? sequence.FrameRate, token);
        }
    }

    // Unión de capas. Solo huecos interiores de un cuadro de salida o más. Un título puede ser una cartela
    // intencional, pero los subtítulos por sí solos no cubren un corte de la imagen de fondo.
    private void CheckGaps(List<ExportRange> picture, Rational rate, CancellationToken token)
    {
        picture.Sort((a, b) => a.Start.CompareTo(b.Start));
        Time covered = picture[0].End;
        Time frame = Time.FromFrames(1, rate);
        for (int i = 1; i < picture.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            ExportRange next = picture[i];
            if (next.Start - covered >= frame)
            {
                _findings.Add(new ReviewFinding(ReviewKind.PictureGap, covered, next.Start, null,
                    "Hueco entre imágenes", "Si no buscas una pausa, extiende el clip anterior o cierra el hueco."));
            }

            covered = Time.Max(covered, next.End);
        }
    }

    // La posición se evalúa en el centro del tramo visible. La composición puede variar por animación o tipografía.
    private void CheckSubtitle(Sequence sequence, Clip clip, ClipGenerator generator, TitleFontSet fonts,
        VideoExportSettings video, Time start, Time end)
    {
        Subtitles++;
        Time at = start + Time.FromTicks((end - start).Ticks / 2);
        LayerTransform transform = MaskHandles.TransformAt(clip, clip.ToEffectTime(at));
        if (transform.Opacity <= 0 || transform.Scale <= 0)
        {
            return;
        }

        int w = sequence.Width, h = sequence.Height;
        TextStyle style = generator.Style ?? new TextStyle();
        if (style.Path is not null || generator.Text.Length > 4096)
        {
            Unmeasured++;
            return;
        }

        double unit = GeneratedContent.UnitScaleFor(style.Reference, w, h);
        double box = generator.Box switch
        {
            { WidthFraction: > 0 and <= 1 } f => f.WidthFraction.Value * w,
            { Width: > 0 } f => f.Width.Value * unit,
            _ => 0,
        };
        double height = generator.Box?.HeightFraction is > 0 and <= 1 ? generator.Box.HeightFraction.Value * h : 0;
        var content = new GeneratedContent(GeneratorKinds.Text, generator.Text, style, box, w, h, 1,
            extras: new TextExtras(generator.Spans, height));
        TitleLayout layout;
        try
        {
            layout = TitleLayout.Create(content, fonts);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            Unmeasured++;
            return;
        }

        var title = new TitleBox(clip.Id, transform, layout.TextWidth, layout.Height);
        if (TitleHandles.Corners(title, w, h, new ImageFrame(0, 0, 1)) is not { } corners)
        {
            return;
        }

        (int width, int outputHeight) = video.OutputSize(w, h);
        double scale = Math.Max((double)width / w, (double)outputHeight / h);
        double trimX = video.Fit == ExportFit.Crop ? (w - width / scale) / 2 : 0;
        double trimY = video.Fit == ExportFit.Crop ? (h - outputHeight / scale) / 2 : 0;
        // Omite diferencias pequeñas entre la caja tipográfica y los píxeles dibujados por DirectWrite.
        double tolerance = Math.Max(2, 0.15 * layout.Size * transform.Scale);
        if (corners.Any(p => p.X < trimX - tolerance || p.X > w - trimX + tolerance ||
            p.Y < trimY - tolerance || p.Y > h - trimY + tolerance))
        {
            _findings.Add(new ReviewFinding(ReviewKind.Subtitle, at, end, clip.Id, "Posible subtítulo recortado",
                "La caja estimada sale del cuadro a mitad del tramo. Revisa su posición, el tamaño y la forma de salida."));
        }
    }

    public void IncludePeak(MixPeakMeasurement peak)
    {
        if (peak.TruePeakDbtp > 0)
        {
            _findings.Add(new ReviewFinding(ReviewKind.AudioPeak, peak.Start, peak.End, null,
                $"Riesgo de saturación ({PeakText(peak)})",
                "La mezcla supera 0 dBTP antes de la protección final. Baja la ganancia y vuelve a medir."));
            Sort();
        }
    }

    public static string PeakText(MixPeakMeasurement peak) => double.IsNegativeInfinity(peak.TruePeakDbtp)
        ? "silencio" : $"{peak.TruePeakDbtp:+0.00;-0.00;0.00} dBTP";

    private void Sort() => _findings.Sort((a, b) => a.Start.CompareTo(b.Start));
}
