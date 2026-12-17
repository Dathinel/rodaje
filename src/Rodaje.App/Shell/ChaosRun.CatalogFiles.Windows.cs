using System.Buffers.Binary;
using Rodaje.App.Services.Shortcuts;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Shell;

internal static partial class ChaosRun
{
    private sealed partial class Catalog
    {
        private async Task InitialFilesAsync()
        {
            // Las dos órdenes de imagen comparten exportador. Capturar empieza cuando la exportación ya se entregó.
            string png = Path.Combine(root, "exportado.png");
            FileDialogs.FakeSave = (_, _, _) => png;
            await VisitAsync(ActionIds.ExportFrame, () => window.NotificationState.Title == "Fotograma exportado" && CompletePng(png), wait: true);
            string folder = Directory.CreateDirectory(Path.Combine(root, "capturas")).FullName;
            string? original = window.Settings.StillCaptureFolder;
            try
            {
                window.Settings.StillCaptureFolder = folder;
                await VisitAsync(ActionIds.CaptureFrame, () => window.NotificationState.Title == "Captura guardada"
                    && Directory.EnumerateFiles(folder, "*.png").Any(CompletePng), wait: true);
            }
            finally
            {
                window.Settings.StillCaptureFolder = original;
            }

            string html = Path.Combine(root, "atajos.html");
            FileDialogs.FakeSave = (_, _, _) => html;
            await VisitAsync(ShellShortcuts.ShortcutSheet, () => HasText(html, "<title>Atajos de Rodaje</title>", "</html>"), wait: true);

            // Una secuencia simple, antes de añadir las marcas, para no despachar el informe de pérdidas por el usuario.
            string timeline = Path.Combine(root, "cortes.otio");
            FileDialogs.FakeSave = (_, _, _) => timeline;
            await VisitAsync(InterchangeShortcuts.Export, () => HasText(timeline, "Timeline.1", "Track.1", "h264-1080p-23976.mp4"), wait: true);
            FileDialogs.FakeOpen = (_, _, _) => [timeline];
            int sequences = Session.Project.Sequences.Count;
            Session.SeekToStart();
            await VisitAsync(InterchangeShortcuts.Import, () => Session.Project.Sequences.Count == sequences + 1
                && Session.Sequence.AllTracks.Any(t => t.Clips.Any(c => c.IsCompound)), undo: true, wait: true);

            const string first = "Primer subtítulo";
            const string last = "¿Segundo?";
            string srt = Path.Combine(root, "entrada.srt");
            await File.WriteAllTextAsync(srt, $"1\n00:00:00,000 --> 00:00:01,000\n{first}\n\n2\n00:00:02,000 --> 00:00:03,000\n{last}\n");
            FileDialogs.FakeOpen = (_, _, _) => [srt];
            await VisitAsync(SubtitleShortcuts.Import, () => Session.SubtitleTrackToExport() is { } track
                && SubtitleEdits.CuesOf(track) is [{ Text: first }, { Text: last }], wait: true);
            string vtt = Path.Combine(root, "salida.vtt");
            FileDialogs.FakeSave = (_, _, _) => vtt;
            await VisitAsync(SubtitleShortcuts.Export, () => HasText(vtt, "WEBVTT", first, last)
                && SubtitleFiles.Read(vtt).Cues is [{ Text: first }, { Text: last }]);
            if (Session.SubtitleTrackToExport() is not null) Session.Undo();
            FileDialogs.FakeOpen = (_, _, _) => [];
            FileDialogs.FakeSave = (_, _, _) => null;
            await FillersAsync();
        }

        private async Task SaveAndReopenAsync()
        {
            string original = Path.Combine(root, "original.rodaje");
            string copy = Path.Combine(root, "copia.rodaje");
            string id = Session.Project.Id;
            string[] clips = [.. Video.Clips.Select(c => c.Id)];
            bool Saved(string file) => Session.FilePath == file && !Session.IsDirty && File.Exists(file);
            FileDialogs.FakeSave = (_, _, _) => original;
            await VisitAsync(ActionIds.Save, () => Saved(original), wait: true,
                verifyFiles: () => Task.Run(() => ProjectSerializer.Load(original).Id == id));
            byte[] before = await File.ReadAllBytesAsync(original);
            // Diferenciar las dos versiones para comprobar que «Guardar como» conserva la original y abre la correcta.
            Session.AddAudioTrack();
            int tracks = Session.Sequence.AudioTracks.Count;
            FileDialogs.FakeSave = (_, _, _) => copy;
            await VisitAsync(ActionIds.SaveAs, () => Saved(copy), wait: true, verifyFiles: async () =>
            {
                byte[] after = await File.ReadAllBytesAsync(original);
                Project saved = await Task.Run(() => ProjectSerializer.Load(copy));
                return after.SequenceEqual(before) && saved.Id == id && saved.Sequences[0].AudioTracks.Count == tracks;
            });
            await VisitAsync(ActionIds.NewProject, () => Session.FilePath is null && Session.Project.Id != id
                && Session.Project.Media.Count == 0 && Session.Sequence.Duration == Time.Zero);
            FileDialogs.FakeOpen = (_, _, _) => [copy];
            await VisitAsync(ActionIds.OpenProject, () => Session.FilePath == copy && Session.Project.Id == id && !Session.IsDirty
                && Session.Sequence.AudioTracks.Count == tracks && Video.Clips.Select(c => c.Id).SequenceEqual(clips), wait: true);
            FileDialogs.FakeSave = (_, _, _) => null;
            FileDialogs.FakeOpen = (_, _, _) => [];
        }

        private bool CompletePng(string path)
        {
            if (!File.Exists(path)) return false;
            try
            {
                using var input = File.OpenRead(path);
                if (input.Length < 45) return false;
                Span<byte> header = stackalloc byte[24];
                input.ReadExactly(header);
                Span<byte> footer = stackalloc byte[12];
                input.Seek(-12, SeekOrigin.End);
                input.ReadExactly(footer);
                return BinaryPrimitives.ReadUInt64BigEndian(header) == 0x89504e470d0a1a0a
                    && BinaryPrimitives.ReadInt32BigEndian(header[16..]) == Session.Sequence.Width
                    && BinaryPrimitives.ReadInt32BigEndian(header[20..]) == Session.Sequence.Height
                    && footer[4..8].SequenceEqual("IEND"u8);
            }
            catch (IOException)
            {
                // El exportador aún mantiene el archivo abierto. El bucle de espera vuelve a intentarlo.
                return false;
            }
        }

        private static bool HasText(string file, params string[] fragments)
        {
            if (!File.Exists(file)) return false;
            try
            {
                string text = File.ReadAllText(file);
                return fragments.All(part => text.Contains(part, StringComparison.Ordinal));
            }
            catch (IOException)
            {
                return false;
            }
        }
    }
}
