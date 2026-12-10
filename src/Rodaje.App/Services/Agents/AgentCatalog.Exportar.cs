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
    private static AgentOrder ExportOrder() => new("exportar", AgentOrderKind.Action, "Exporta y espera al archivo verificado o devuelve un trabajo.",
        "`ruta`, `codec?` (`h264`, `hevc`, `av1`, `vp9`, `prores`, `dnxhr`, `cineform`), `ancho?`, `alto?` (pares, de 16 a 16384), `entrada?`, `salida?`, `esperar?` (booleano, por defecto `true`)")
    {
        Run = async (ctx, args, ct) =>
        {
            CheckArguments(args, "ruta", "codec", "ancho", "alto", "entrada", "salida", "esperar");
            bool wait = !args.TryGetProperty("esperar", out _) || Boolean(args, "esperar");
            ctx.Jobs.CheckAvailable();
            string requestedPath = Text(args, "ruta");
            string path = ctx.Paths.Authorize(requestedPath);
            string? codecName = OptionalText(args, "codec");
            ExportCodec? requested = codecName is null ? null : ParseCodec(codecName);
            int? width = ExportDimension(args, "ancho");
            int? height = ExportDimension(args, "alto");
            Sequence sequence = ctx.Session.Sequence;
            Completed(sequence.Duration > Time.Zero, "La secuencia está vacía.");
            Time start = OptionalSeconds(args, "entrada", sequence) ?? Time.Zero;
            Time end = OptionalSeconds(args, "salida", sequence) ?? sequence.Duration;
            if (end > sequence.Duration && end - sequence.Duration < Time.FromFrames(1, sequence.FrameRate))
            {
                end = sequence.Duration; // La duración que da «estado» puede no caer en un cuadro.
            }

            if (end <= start || end > sequence.Duration)
            {
                throw ArgumentsError("La entrada y la salida deben delimitar un tramo de la secuencia.");
            }

            if (File.Exists(path) && !ctx.Confirmed)
            {
                throw new AgentException(AgentErrorCodes.NeedsConfirmation, $"Reemplazar el archivo «{path}».");
            }

            ct.ThrowIfCancellationRequested();
            Project project = ctx.Session.Project.Clone();
            string sequenceId = sequence.Id;
            string? projectFolder = ctx.Session.FilePath is { } file ? Path.GetDirectoryName(file) : null;
            JsonObject result = PathInfo(ctx, path);
            AgentJobs.Lease lease = ctx.Jobs.Begin(ct);
            PreparedExport? prepared = null;
            bool handedOff = false;
            try
            {
                // Ni las sondas ni la verificación necesitan volver al hilo de interfaz.
                prepared = await Task.Run(() => PrepareExportAsync(ctx, project, sequenceId, projectFolder,
                    path, requested, width, height, new ExportRange(start, end), lease.Token)).ConfigureAwait(false);
                if (!wait)
                {
                    lease.DetachRequest();
                    PreparedExport background = prepared;
                    result["trabajo"] = ctx.Jobs.Start(lease, result, background.FinishAsync, () => background.Progress);
                    handedOff = true;
                    return result;
                }

                JsonObject report;
                try { report = await prepared.FinishAsync(lease.Token).ConfigureAwait(false); }
                catch (ExportException)
                {
                    throw new AgentException(AgentErrorCodes.NotPossible, "No se pudo terminar la exportación.");
                }
                result["cuadros"] = report["cuadros"]!.DeepClone();
                result["duracion"] = report["duracion"]!.DeepClone();
                return result;
            }
            finally
            {
                if (!handedOff)
                {
                    prepared?.Dispose();
                    lease.Dispose();
                }
            }
        },
    };

    private static async Task<PreparedExport> PrepareExportAsync(AgentRunContext ctx, Project project, string sequenceId,
        string? projectFolder, string path, ExportCodec? requested, int? width, int? height, ExportRange range, CancellationToken ct)
    {
        PackageScan installed = PackageLibrary.Scan(PackageService.DefaultLocations(), PackageService.AppId);
        var content = new EffectContent(new InstalledContentLoader(() => installed))
        {
            ProjectFolder = projectFolder,
            StabilizationSource = Views.Analysis.StabilizationStore.Default.Find,
        };
        try
        {
            IExportRunner runner = ctx.ExportRunner ?? new AppExportRunner(content, null, () => TitleFontFiles.Find(installed));
            IReadOnlyList<EncoderSpec> encoders = await runner.GetEncodersAsync(ct).ConfigureAwait(false);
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

            ct.ThrowIfCancellationRequested();
            var request = new ExportRequest(project, sequenceId, path, settings, range);
            return new PreparedExport(runner.Start(request), content, ctx.InspectExport);
        }
        catch
        {
            content.CloseMattes();
            throw;
        }
    }

    private sealed partial class PreparedExport(IExportJob job, EffectContent content,
        Func<string, CancellationToken, ExportReport>? inspect) : IDisposable
    {
        private volatile bool _disposed;
        private double _progress;
        public double Progress => _disposed ? _progress : job.Progress.Fraction;

        public async Task<JsonObject> FinishAsync(CancellationToken ct)
        {
            try
            {
                using CancellationTokenRegistration registration = ct.Register(job.Cancel);
                await job.Completion.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (job.Progress.State == ExportJobState.Canceled) throw new OperationCanceledException(ct);
                if (job.Progress.State != ExportJobState.Completed)
                {
                    if (job.Failure is { } failure) throw failure;
                    throw new AgentException(AgentErrorCodes.NotPossible, "No se pudo terminar la exportación.");
                }
                // El archivo ya está entero: cancelar ahora llega tarde, y el estado debe decir lo que hay en disco.
                ExportReport report = await Task.Run(() => inspect is not null ? inspect(job.Request.OutputPath, CancellationToken.None)
                    : ExportVerifier.For(FfmpegExecutable.Locate()).Inspect(job.Request.OutputPath, CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
                return new JsonObject { ["cuadros"] = report.Video?.FrameCount ?? 0, ["duracion"] = report.DurationSeconds };
            }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _progress = job.Progress.Fraction;
            _disposed = true;
            try { job.Dispose(); }
            finally { content.CloseMattes(); }
        }
    }

    private static ExportCodec ParseCodec(string name) => name switch
    {
        "h264" => ExportCodec.H264, "hevc" => ExportCodec.Hevc, "av1" => ExportCodec.Av1, "vp9" => ExportCodec.Vp9,
        "prores" => ExportCodec.ProRes, "dnxhr" => ExportCodec.DnxHr, "cineform" => ExportCodec.CineForm,
        _ => throw ArgumentsError($"No existe el códec de video «{name}» en el exportador."),
    };

    private static int? ExportDimension(System.Text.Json.JsonElement args, string name)
    {
        int? value = OptionalInteger(args, name);
        if (value is { } size && (size < 16 || size > ExportVideoFormat.MaxDimension || size % 2 != 0))
        {
            throw ArgumentsError($"«{name}» debe ser par y estar entre 16 y {ExportVideoFormat.MaxDimension}.");
        }

        return value;
    }

    private static void AuthorizeProjectPaths(Project project, IAgentPaths paths)
    {
        try
        {
            AuthorizeProjectContents(project, paths);
        }
        catch (AgentException ex)
        {
            throw new AgentException(ex.Code, "El proyecto contiene una ruta que no está autorizada para agentes.");
        }
    }

    private static void AuthorizeProjectContents(Project project, IAgentPaths paths)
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
