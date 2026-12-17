using System.Diagnostics;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services;
using Rodaje.App.Services.RenderCache;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Shortcuts;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Shell;

internal static partial class ChaosRun
{
    /// <summary>En --caos, antes de los pasos al azar. Cada orden recibe un montaje en el que tiene sentido.</summary>
    private static Task<(int Steps, int Failures)> WalkCatalogAsync(MainWindow window, IReadOnlyList<string> corpus,
        string root, ChaosLog log, ChaosWatchdog watchdog) => new Catalog(window, root, log, watchdog).RunAsync(corpus);

    private sealed partial class Catalog(MainWindow window, string root, ChaosLog log, ChaosWatchdog watchdog)
    {
        private readonly HashSet<string> _visited = new(StringComparer.Ordinal);
        private int _failures;
        private EditorSession Session => window.Session;
        private ShortcutRouter Router => window.Router;
        private Track Video => Session.MainTrack!;
        private Track Audio => Session.Sequence.AudioTracks[0];
        private Time Frame => Time.FromFrames(1, Session.Sequence.FrameRate);
        private Time Cut => Time.FromSeconds(1).SnapToFrame(Session.Sequence.FrameRate);

        public async Task<(int Steps, int Failures)> RunAsync(IReadOnlyList<string> corpus)
        {
            string source = corpus.FirstOrDefault(p => string.Equals(Path.GetFileName(p), "h264-1080p-23976.mp4", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("El catálogo necesita el video H.264 de build/caos.ps1.");
            await Session.OpenFilesAsync([source]);
            if (Session.MainTrack is not { Clips.Count: 1 } || Session.Sequence.AudioTracks.FirstOrDefault() is not { Clips.Count: 1 })
            {
                throw new InvalidOperationException("El video del catálogo debe abrirse con un clip de video y su audio.");
            }

            // --caos también acepta cualquier corpus. Los selectores de archivos dejan de dar respuestas aleatorias
            // durante el catálogo. Por defecto cancelan. Se restauran incluso si falla una prueba.
            var open = FileDialogs.FakeOpen;
            var save = FileDialogs.FakeSave;
            try
            {
                FileDialogs.FakeOpen = (_, _, _) => [];
                FileDialogs.FakeSave = (_, _, _) => null;
                await TransportAsync();
                await CacheAsync();
                await InitialFilesAsync();
                await EditingAsync();
                await MulticamAsync(source);
                await TimelineAsync();
                await PanelsAsync();
                await SaveAndReopenAsync();
                await VisitAsync(ShellShortcuts.Tour, () => window.Content is Panel panel
                    && panel.Children.OfType<TeachingTip>().Any(tip => tip.IsOpen && !string.IsNullOrEmpty(tip.Title)));

                foreach (ShortcutAction action in Router.Registry.Actions)
                {
                    if (!_visited.Contains(action.Id)) await VisitAsync(action.Id);
                }
            }
            finally
            {
                FileDialogs.FakeOpen = open;
                FileDialogs.FakeSave = save;
            }

            log.Line($"catálogo: fin de {_visited.Count} acciones, {_failures} fallos");
            return (_visited.Count, _failures);
        }

        private async Task MulticamAsync(string source)
        {
            string mediaId = Video.Clips[0].MediaId;
            string folder = Directory.CreateDirectory(Path.Combine(root, "angulos")).FullName;
            string[] copies = [.. Enumerable.Range(2, 8).Select(i => Path.Combine(folder, $"angulo-{i}.mp4"))];
            foreach (string copy in copies)
            {
                await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                await using var output = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await input.CopyToAsync(output);
            }
            FileDialogs.FakeOpen = (_, _, _) => copies;
            await VisitAsync(ActionIds.Import, () => copies.All(path => Session.Project.Media.Any(media => media.Path == path)), wait: true);
            FileDialogs.FakeOpen = (_, _, _) => [];
            string[] ids = [.. copies.Select(path => Session.Project.Media.Single(media => media.Path == path).Id)];
            await SourceEditsAsync(ids[0]);

            // La biblioteca conserva el grupo al terminar el análisis de duplicados, como al sincronizar por audio.
            MulticamAngle[] angles = [new(mediaId, Time.Zero), .. ids.Select(id => new MulticamAngle(id, Time.Zero))];
            window.LibraryPane.AddSyncedMulticam(angles);
            for (int i = 1; i <= angles.Length; i++)
            {
                int angle = i % angles.Length;
                Time at = Time.FromSeconds(1 + i * 0.2).SnapToFrame(Session.Sequence.FrameRate);
                Session.Seek(at);
                await VisitAsync(TimelineShortcuts.Angle(angle + 1), () => Video.ClipAt(at)?.MediaId == angles[angle].MediaId);
            }
        }

        private async Task TimelineAsync()
        {
            string audio = Audio.Id;
            window.SelectTrackHeader(audio);
            await VisitAsync(TimelineShortcuts.MuteTrack, () => Audio.Muted);
            await VisitAsync(TimelineShortcuts.SoloTrack, () => Audio.Solo);
            await VisitAsync(TimelineShortcuts.LockTrack, () => Audio.Locked);
            Router.Invoke(TimelineShortcuts.LockTrack);
            window.SelectTrackHeader(null);

            TimelineState timeline = Session.Timeline;
            timeline.Tool = TimelineTool.Zoom;
            foreach (ShortcutAction tool in Router.Registry.Actions.Where(a => a.Id.StartsWith("tool.", StringComparison.Ordinal)))
            {
                await VisitAsync(tool.Id, () => string.Equals(timeline.Tool.ToString(), tool.Id[5..], StringComparison.OrdinalIgnoreCase));
            }

            Router.Invoke(ActionIds.NormalTool);
            Session.Select([Video.Clips[0].Id]);
            await VisitAsync(TimelineShortcuts.CreateCompound, () => Session.SelectedCompoundId is not null);
            if (Session.SelectedCompoundId is { } compound && Session.EnterCompound(compound))
            {
                await VisitAsync(TimelineShortcuts.LeaveCompound, () => Session.SequencePath.Count == 1);
                Session.Select([compound]);
                await VisitAsync(TimelineShortcuts.DecomposeCompound, () => Session.Sequence.FindClip(compound) is null);
            }

            await VisitAsync(ActionIds.AddText, () => Session.SelectedTitle is not null, undo: true);
            int video = Session.Sequence.VideoTracks.Count;
            int audioCount = Session.Sequence.AudioTracks.Count;
            await VisitAsync(ActionIds.AddSubtitleTrack, () => Session.Sequence.VideoTracks.Count == video + 1
                && Session.Sequence.VideoTracks[^1].Role == TrackRoles.Subtitles, undo: true);
            await VisitAsync(ActionIds.AddVideoTrack, () => Session.Sequence.VideoTracks.Count == video + 1
                && Session.Sequence.VideoTracks[^1].Role is null, undo: true);
            await VisitAsync(ActionIds.AddAudioTrack, () => Session.Sequence.AudioTracks.Count == audioCount + 1, undo: true);

            await ToggleAsync(ActionIds.ToggleSnapping, () => timeline.Snapping);
            TimelineGapBehavior gaps = timeline.GapBehavior;
            await VisitAsync(ActionIds.ToggleAutoRipple, () => timeline.GapBehavior != gaps);
            await ToggleAsync(ActionIds.ToggleMagneticMain, () => timeline.MagneticMainTrack);
            await ToggleAsync(TimelineShortcuts.AutoCrossfade, () => timeline.AutoCrossfade);
            await ToggleAsync(TimelineShortcuts.LockEnvelopes, () => timeline.LockEnvelopes);
            await ToggleAsync(TimelineShortcuts.IgnoreGroups, () => timeline.IgnoreGroups);
        }

        private async Task CacheAsync()
        {
            // Solo un tramo de ocho cuadros, en una carpeta vacía y exclusiva del catálogo. La fase de toques
            // aleatorios vuelve a tener el cálculo de fondo desactivado.
            RenderCacheHost cache = window.RenderCache;
            string folder = Directory.CreateDirectory(Path.Combine(root, "cache-catalogo")).FullName;
            string sequenceId = Session.SequenceId;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnStrip(object? sender, EventArgs e)
            {
                if (cache.Directory == folder && cache.StripSequenceId == sequenceId && cache.Strip.Count > 0)
                {
                    ready.TrySetResult();
                }
            }

            cache.StripChanged += OnStrip;
            try
            {
                cache.Configure(RenderCacheMode.Manual, folder, null);
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Rational rate = Session.Sequence.FrameRate;
                Session.SetSequenceRange(Time.FromFrames(4, rate), Time.FromFrames(12, rate));
                await VisitAsync(TimelineShortcuts.RenderCache, () => cache.Status is { Completed: 1, Failed: 0 }
                    && cache.Strip.Any(s => s is { Start: 4, End: 12, State: CacheStripState.Cached }), wait: true);
            }
            finally
            {
                cache.StripChanged -= OnStrip;
                Session.ClearMarks();
                cache.Configure(RenderCacheMode.Off, folder, null);
            }
        }

        private Task ToggleAsync(string id, Func<bool> read)
        {
            bool before = read();
            return VisitAsync(id, () => read() != before);
        }

        private ContentDialog? Dialog => VisualTreeHelper.GetOpenPopupsForXamlRoot(window.XamlRoot)
            .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();

        private async Task VisitAsync(string id, Func<bool>? check = null, bool undo = false, bool wait = false,
            Func<Task<bool>>? verifyFiles = null)
        {
            if (!_visited.Add(id)) throw new InvalidOperationException($"Acción repetida en el catálogo: {id}");
            int step = _visited.Count;
            watchdog.Step = step;
            log.Line($"{step}\tcatálogo\t{id}");
            string result;
            // Aquí el buscador solo recibe una consulta fija y se cancela. Durante los toques al azar sigue vetado.
            if (ForbiddenActions.Contains(id) && id != ShellShortcuts.FindAction)
            {
                result = "excluida";
            }
            else if (!Router.CanInvoke(id))
            {
                result = "deshabilitada";
            }
            else
            {
                // Comprobar el proyecto completo al deshacer descubre enlaces, efectos o medios perdidos aunque se
                // recupere la duración. No deshacer una operación ajena si la orden no hizo nada.
                if (undo) Session.BreakMerge();
                int before = Session.History.Count;
                string? saved = undo ? ProjectSerializer.Serialize(Session.Project) : null;
                bool invoked = Router.Invoke(id);
                await Task.Delay(100);
                var started = Stopwatch.StartNew();
                // La primera exportación puede tardar varios segundos en iniciar FFmpeg y los sombreadores.
                TimeSpan limit = TimeSpan.FromSeconds(id is ActionIds.ExportFrame or ActionIds.CaptureFrame
                    or TimelineShortcuts.RenderCache or ActionIds.Export ? 45 : 12);
                // La puerta puede abrirse antes de que WinUI cree el Popup y seleccione la pestaña.
                // Esperar solo los diálogos previstos evita que una alerta inesperada haga pasar la prueba.
                bool expectsDialog = invoked && (id is ShellShortcuts.FindAction or TranscriptShortcuts.RemoveFillers
                    or ActionIds.GoToTime or PlayerShortcuts.ProjectFormat or ActionIds.ShowPreferences
                    || PreferenceSections.All.Any(section => section.Id == id));
                if (expectsDialog)
                {
                    while (Dialog is null && started.Elapsed < limit) await Task.Delay(50);
                    log.Line($"{step}\t  ventana · diálogo {Dialog?.Title} · activo {DialogGate.IsOpen} · espera {started.ElapsedMilliseconds} ms");
                }
                if (id == ShellShortcuts.FindAction && Dialog?.Content is ActionFinderView finder && finder.FindName("Query") is TextBox box)
                {
                    box.Text = "proxies";
                }
                while (Session.IsBusy || ((wait || expectsDialog) && check is not null && !check() && started.Elapsed < limit
                    && (!DialogGate.IsOpen || expectsDialog)))
                {
                    if (started.Elapsed > TimeSpan.FromSeconds(45))
                    {
                        throw new TimeoutException($"La acción {id} no terminó en 45 s.");
                    }
                    await Task.Delay(50);
                }

                result = !invoked ? "deshabilitada" : check is null ? "invocada" : check() ? "comprobada" : "falló";
                if (result == "comprobada" && verifyFiles is not null && !await verifyFiles()) result = "falló";
                if (id == TranscriptShortcuts.RemoveFillers)
                {
                    var model = window.LibraryPane.TranscriptPanel.Model;
                    log.Line($"{step}\t  transcripción · diálogo {Dialog?.Title} · palabras {model.Document.Words.Count} · candidatas {model.Fillers.Count}");
                }
                if (id == TimelineShortcuts.RenderCache)
                {
                    RenderCacheStatus status = window.RenderCache.Status;
                    log.Line($"{step}\t  caché · {status.State} · completados {status.Completed} · fallos {status.Failed}");
                }
                if (Dialog is { } dialog)
                {
                    dialog.Hide();
                    started.Restart();
                    while (DialogGate.IsOpen || Dialog is not null)
                    {
                        if (started.Elapsed > limit) throw new TimeoutException($"El diálogo de {id} no se cerró.");
                        await Task.Delay(50);
                    }
                }

                window.ClosePage();
                if (undo && (Session.History.Count != before + 1 || !Session.Undo() || ProjectSerializer.Serialize(Session.Project) != saved))
                {
                    log.Line($"{step}\t  {id} no restauró el proyecto con un solo deshacer");
                    result = "falló";
                }
            }

            if (result is "falló" or "deshabilitada")
            {
                _failures++;
                log.Line($"{step}\t  {id} · tiempo {Session.EditPosition} · clips {Session.Sequence.AllTracks.Sum(t => t.Clips.Count)} · selección {Session.SelectedClipIds.Count} · aviso {window.NotificationState.Title}");
            }
            log.Line($"catálogo\t{id}\t{result}");
        }
    }
}
