using System.Text.Json.Nodes;
using Rodaje.App.Services.Effects;
using Rodaje.App.Services.Packages;
using Rodaje.App.Services.Titles;
using Rodaje.App.Views.Export;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Export;
using Rodaje.Media.Export;
using Rodaje.Media.Proxies;
using Rodaje.Packages;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentOrder ExportOrder() => new("exportar", AgentOrderKind.Action, "Exporta y espera al archivo verificado.",
        "`ruta`, `codec?` (`h264`, `hevc`, `av1`, `vp9`, `prores`, `dnxhr`, `cineform`), `ancho?`, `alto?`, `entrada?`, `salida?`")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "ruta", "codec", "ancho", "alto", "entrada", "salida");
            string path = ctx.Paths.Authorize(Text(args, "ruta"));
            string? codecName = OptionalText(args, "codec");
            ExportCodec? requested = codecName is null ? null : ParseCodec(codecName);
            int? width = OptionalInteger(args, "ancho");
            int? height = OptionalInteger(args, "alto");
            Sequence sequence = ctx.Session.Sequence;
            Time start = OptionalSeconds(args, "entrada", sequence) ?? Time.Zero;
            Time end = OptionalSeconds(args, "salida", sequence) ?? sequence.Duration;
            if (end <= start || end > sequence.Duration)
            {
                throw ArgumentsError("La entrada y la salida deben delimitar un tramo de la secuencia.");
            }

            if (File.Exists(path) && !ctx.Confirmed)
            {
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, "El archivo ya existe; confirma que quieres reemplazarlo.");
            }

            ct.ThrowIfCancellationRequested();
            Project project = ctx.Session.Project.Clone();
            AuthorizeProjectPaths(project, ctx.Paths);
            PackageScan installed = PackageLibrary.Scan(PackageService.DefaultLocations(), PackageService.AppId);
            var content = new EffectContent(new InstalledContentLoader(() => installed))
            {
                ProjectFolder = ctx.Session.FilePath is { } file ? Path.GetDirectoryName(ctx.Paths.Authorize(file)) : null,
                StabilizationSource = Views.Analysis.StabilizationStore.Default.Find,
            };
            try
            {
                var runner = new AppExportRunner(content, null, () => TitleFontFiles.Find(installed));
                IReadOnlyList<EncoderSpec> encoders = await runner.GetEncodersAsync(ct);
                ExportSettings settings = ExportPresets.YouTube1080p.Settings;
                ExportCodec codec = requested ?? (ExportChoices.DefaultEncoder(ExportCodec.H264, encoders) is null ? ExportCodec.Av1 : ExportCodec.H264);
                settings = settings with
                {
                    Container = Path.GetExtension(path).ToLowerInvariant() switch
                    {
                        ".mov" => ExportContainer.Mov, ".mkv" => ExportContainer.Mkv, ".webm" => ExportContainer.WebM,
                        ".avi" => ExportContainer.Avi, ".mxf" => ExportContainer.Mxf, ".ts" => ExportContainer.MpegTs,
                        ".mp4" => ExportContainer.Mp4,
                        _ => throw ArgumentsError("La ruta debe tener una extensión de video: mp4, mov, mkv, webm, avi, mxf o ts."),
                    },
                    Video = ExportSettingsEditor.DefaultVideo(codec, encoders) with
                    {
                        Width = width, Height = height,
                    },
                };
                CoercedSettings compatible = ExportSettingsEditor.Coerce(settings, encoders);
                if (compatible.Settings.Container != settings.Container || (requested is { } wanted && compatible.Settings.Video?.Codec != wanted))
                {
                    throw new AgentException(AgentErrorCodes.NotPossible, "No se puede exportar con ese códec y contenedor en este equipo.");
                }

                settings = compatible.Settings;
                IReadOnlyList<ExportProblem> problems = ExportSettingsEditor.Validate(settings, encoders);
                if (problems.Count > 0)
                {
                    throw new AgentException(AgentErrorCodes.NotPossible, string.Join(" ", problems.Select(p => p.Message)));
                }

                var request = new ExportRequest(project, sequence.Id, path, settings, new ExportRange(start, end));
                using IExportJob job = runner.Start(request);
                using CancellationTokenRegistration registration = ct.Register(job.Cancel);
                await job.Completion;
                ct.ThrowIfCancellationRequested();
                if (job.Progress.State != ExportJobState.Completed)
                {
                    throw new AgentException(AgentErrorCodes.NotPossible, job.Failure?.Message ?? "No se pudo terminar la exportación.");
                }

                ExportReport report = await Task.Run(() => ExportVerifier.For(FfmpegExecutable.Locate()).Inspect(path, ct), ct);
                return new JsonObject
                {
                    ["ruta"] = ctx.Paths.Authorize(path), ["cuadros"] = report.Video?.FrameCount ?? 0, ["duracion"] = report.DurationSeconds,
                };
            }
            finally
            {
                content.CloseMattes();
            }
        },
    };

    private static ExportCodec ParseCodec(string name) => name switch
    {
        "h264" => ExportCodec.H264, "hevc" => ExportCodec.Hevc, "av1" => ExportCodec.Av1, "vp9" => ExportCodec.Vp9,
        "prores" => ExportCodec.ProRes, "dnxhr" => ExportCodec.DnxHr, "cineform" => ExportCodec.CineForm,
        "ffv1" => ExportCodec.Ffv1, "mjpeg" => ExportCodec.Mjpeg, "qtanimation" => ExportCodec.QtAnimation,
        _ => throw ArgumentsError($"No existe el códec de video «{name}» en el exportador."),
    };

    private static void AuthorizeProjectPaths(Project project, IAgentPaths paths)
    {
        foreach (MediaRef media in project.Media)
        {
            media.Path = paths.Authorize(media.Path);
        }

        foreach (Sequence sequence in project.Sequences)
        {
            AuthorizeEffects(sequence.MasterEffects, paths);
            foreach (AudioBus bus in sequence.AudioBuses)
            {
                AuthorizeEffects(bus.Effects, paths);
            }

            foreach (Track track in sequence.AllTracks)
            {
                AuthorizeEffects(track.Effects, paths);
                foreach (Clip clip in track.Clips)
                {
                    AuthorizeEffects(clip.Effects, paths);
                }

                foreach (TransitionInstance transition in track.Transitions)
                {
                    AuthorizeOptions(transition.Type, transition.Options, paths);
                }
            }
        }
    }

    private static void AuthorizeEffects(IEnumerable<EffectInstance> effects, IAgentPaths paths)
    {
        foreach (EffectInstance effect in effects)
        {
            AuthorizeOptions(effect.Type, effect.Options, paths);
        }
    }

    private static void AuthorizeOptions(string type, Dictionary<string, string> options, IAgentPaths paths)
    {
        foreach ((string key, string value) in options.ToArray())
        {
            if (ProjectFilePaths.IsFileOption(type, key) && value.StartsWith(OptionDefinition.FilePrefix, StringComparison.Ordinal))
            {
                options[key] = OptionDefinition.FilePrefix + paths.Authorize(value[OptionDefinition.FilePrefix.Length..]).Replace('\\', '/');
            }
        }
    }
}
