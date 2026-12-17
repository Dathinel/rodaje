using Rodaje.App.Services;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Views.Timeline;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Shell;

internal static partial class ChaosRun
{
    private sealed partial class Catalog
    {
        private async Task TransportAsync()
        {
            // Esperar la posición publicada por el motor. El destino pedido al visor por sí solo no confirma el salto.
            Session.Seek(Cut);
            await VisitAsync(ActionIds.GoToEnd, () => Session.Transport is { FrameCount: > 1 } t && t.Frame == t.FrameCount - 1, wait: true);
            await VisitAsync(ActionIds.GoToStart, () => Session.Position == Time.Zero, wait: true);
            await VisitAsync(ActionIds.NextFrame, () => Session.Position == Frame && Session.Transport.Frame == 1, wait: true);
            await VisitAsync(ActionIds.PreviousFrame, () => Session.Position == Time.Zero && Session.Transport.Frame == 0, wait: true);
            await VisitAsync(ActionIds.TogglePlay, () => Session.IsPlaying && Session.Position > Time.Zero, wait: true);
            Session.Pause();
            Session.Seek(Time.FromSeconds(2));
            await VisitAsync(ActionIds.ShuttleReverse, () => Session.Transport.ShuttleRate == -1, wait: true);
            await VisitAsync(ActionIds.ShuttleForward, () => Session.Transport.ShuttleRate == 1 && Session.IsPlaying, wait: true);
            await VisitAsync(ActionIds.ShuttleStop, () => Session.Transport.ShuttleRate == 0 && !Session.IsPlaying, wait: true);
            Session.Seek(Cut);
        }

        private async Task EditingAsync()
        {
            Time end = Video.End;
            string first = Video.Clips[0].Id;
            bool SplitPair() => Video.Clips.Count == 2 && Audio.Clips.Count == 2
                && Video.Clips[0].End == Cut && Video.Clips[1].Start == Cut && Audio.Clips[0].End == Cut && Audio.Clips[1].Start == Cut;
            void SelectFirst()
            {
                Session.Select([first]);
                Session.Seek(Cut);
            }

            SelectFirst();
            await VisitAsync(ActionIds.ClipSpeed, () => window.InspectorPane.CurrentTabName == "Velocidad");
            await VisitAsync(ActionIds.SpeedUp, () => Video.Clips[0].Speed?.Rate == new Rational(5, 4) && Video.End < end, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.SlowDown, () => Video.Clips[0].Speed?.Rate == new Rational(3, 4) && Video.End > end, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.Reverse, () => Video.Clips[0].Speed?.Reverse == true && Video.End == end, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.FreezeFrame, () => Video.ClipAt(Cut) is { Speed.Freeze: true } still
                && still.Start == Cut && still.Duration == EditorSession.FreezeDuration && Session.SelectedClipIds.Contains(still.Id), undo: true);
            SelectFirst();
            await VisitAsync(TimelineShortcuts.FadeInToCursor, () => FadeHandles.Seconds(Audio.Clips[0]).In == Math.Round(Cut.ToSeconds(), 3), undo: true);
            Session.Select([Audio.Clips[0].Id]);
            Session.Seek((Audio.End - Cut).SnapToFrame(Session.Sequence.FrameRate));
            double fade = Math.Round((Audio.End - Session.EditPosition).ToSeconds(), 3);
            await VisitAsync(TimelineShortcuts.FadeOutFromCursor, () => FadeHandles.Seconds(Audio.Clips[0]).Out == fade, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.TrimStart, () => Video.Clips[0].SourceIn == Cut && Video.Clips[0].Duration == end - Cut, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.TrimEnd, () => Video.End == Cut && Audio.End == Cut, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.Delete, () => Video.Clips.Count == 0 && Audio.Clips.Count == 0, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.DuplicateClips, () => Video.Clips.Count == 2 && Video.Clips[1].Start == end
                && Video.Clips[1].Id != first && Video.Clips[1].MediaId == Video.Clips[0].MediaId && Audio.Clips.Count == 2, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.SplitAllTracks, SplitPair, undo: true);
            SelectFirst();
            await VisitAsync(ActionIds.Split, SplitPair);
            await VisitAsync(ActionIds.Undo, () => Video.Clips.Count == 1 && Audio.Clips.Count == 1 && Video.End == end);
            await VisitAsync(ActionIds.Redo, SplitPair);
            await NavigationAsync();
            await ClipboardAsync();
            await GapsAsync();

            Session.Select([Video.Clips[0].Id]);
            Session.Seek(Cut);
            await VisitAsync(ActionIds.AddTransition, () => Video.Transitions.Count == 1
                && Video.Transitions[0].Id == Session.SelectedTransitionId, undo: true);
            Session.ClearSelection();
        }

        private async Task NavigationAsync()
        {
            Session.Seek(Cut);
            await VisitAsync(ActionIds.AddMarker, () => Session.Sequence.Markers is [{ Time: var at }] && at == Cut);
            await VisitAsync(ActionIds.AddRegion, () => Session.Sequence.Regions.Count == 1);
            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.NextCut, () => Session.Position == Cut, wait: true);
            Session.Seek(Time.FromSeconds(2));
            await VisitAsync(TimelineShortcuts.PreviousCut, () => Session.EditPosition == Cut);
            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.NextMarker, () => Session.EditPosition == Cut);
            Session.Seek(Time.FromSeconds(2));
            await VisitAsync(TimelineShortcuts.PreviousMarker, () => Session.EditPosition == Cut);

            TimelineState timeline = Session.Timeline;
            Session.Select([Video.Clips[0].Id]);
            timeline.PixelsPerSecond = TimelineState.DefaultPixelsPerSecond;
            await VisitAsync(ActionIds.ZoomIn, () => timeline.PixelsPerSecond > TimelineState.DefaultPixelsPerSecond);
            await VisitAsync(ActionIds.ZoomOut, () => timeline.PixelsPerSecond == TimelineState.DefaultPixelsPerSecond);
            double width = window.TimelinePane.Renderer!.Viewport.Width;
            await VisitAsync(ActionIds.ZoomToSelection, () => width > 0
                && Math.Abs(timeline.PixelsPerSecond - ZoomFit.Span(Time.Zero, Cut, width).PixelsPerSecond) < 0.01, wait: true);
            await VisitAsync(ActionIds.ZoomToFit, () => width > 0
                && Math.Abs(timeline.PixelsPerSecond - ZoomFit.Whole(Session.Sequence.Duration, width).PixelsPerSecond) < 0.01, wait: true);
        }

        private async Task ClipboardAsync()
        {
            string first = Video.Clips[0].Id;
            string second = Video.Clips[1].Id;
            Time end = Video.End;
            Session.ClearSelection();
            await VisitAsync(ActionIds.SelectAll, () => Session.SelectedClipIds.Count == 4
                && Session.Sequence.AllTracks.SelectMany(t => t.Clips).All(c => Session.SelectedClipIds.Contains(c.Id)));
            await VisitAsync(TimelineShortcuts.Group, () => Video.Clips[0].GroupId is { } group
                && Session.Sequence.AllTracks.SelectMany(t => t.Clips).All(c => c.GroupId == group));
            await VisitAsync(TimelineShortcuts.Ungroup, () => Session.Sequence.AllTracks.SelectMany(t => t.Clips).All(c => c.GroupId is null));

            Session.Select([second]);
            await VisitAsync(ActionIds.CutClips, () => Video.Clips.Count == 1 && Audio.Clips.Count == 1
                && Session.Clipboard?.Items.Any(item => item.Clip.Id == second) == true, undo: true);
            Session.Select([first]);
            await VisitAsync(ActionIds.CopyClips, () => Session.Clipboard is { Items.Count: 2 } board
                && board.Items.Any(item => item.Clip.Id == first) && board.Length == Cut);
            Session.Seek(Cut);
            await VisitAsync(ActionIds.PasteAtCursor, () => Video.ClipAt(Cut) is { } pasted && pasted.Id != second
                && pasted.SourceIn == Time.Zero && Session.SelectedClipIds.Contains(pasted.Id) && Video.End == end, undo: true);
            Session.Seek(Cut);
            await VisitAsync(ActionIds.PasteInsert, () => Video.Clips.Count == 3 && Video.Clips[1].Start == Cut
                && Video.Clips[2].Id == second && Video.Clips[2].Start == Cut + Cut && Video.End == end + Cut, undo: true);
        }

        private async Task GapsAsync()
        {
            // El hueco de un cuadro en las dos pistas debe poder cerrarse sin desincronizarlas.
            Session.Select([Video.Clips[1].Id, Audio.Clips[1].Id]);
            bool Moved() => Video.Clips[1].Start == Cut + Frame && Audio.Clips[1].Start == Cut + Frame;
            bool Closed() => Video.Clips[1].Start == Cut && Audio.Clips[1].Start == Cut;
            await VisitAsync(TimelineShortcuts.NudgeRight, Moved);
            await VisitAsync(TimelineShortcuts.NudgeLeft, Closed);
            if (!Session.NudgeSelection(1)) throw new InvalidOperationException("No se pudo preparar el hueco entre los clips.");
            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.NextGap, () => Session.EditPosition == Cut);
            Session.Seek(Time.FromSeconds(2));
            await VisitAsync(TimelineShortcuts.PreviousGap, () => Session.EditPosition == Cut);
            await VisitAsync(TimelineShortcuts.CloseGaps, Closed);
        }

        private async Task SourceEditsAsync(string source)
        {
            Time end = Video.End;
            Session.ClearSelection();
            Session.SeekToStart();
            Session.OpenSource(source);
            await VisitAsync(TimelineShortcuts.ToggleSource, () => !Session.IsSourceActive && Session.SourceMediaId == source);
            await VisitAsync(TimelineShortcuts.MarkIn, () => Session.SequenceIn == Time.Zero);
            Session.Seek(Time.FromSeconds(2));
            await VisitAsync(TimelineShortcuts.MarkOut, () => Session.SequenceOut > Session.SequenceIn);
            await VisitAsync(TimelineShortcuts.ClearMarks, () => Session.SequenceIn is null && Session.SequenceOut is null);

            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.ReplaceSource, () => Video.Clips[0].MediaId == source
                && Video.Clips[0].Duration == Cut && Video.End == end, undo: true);
            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.FitToFillSource, () => Video.Clips[0].MediaId == source
                && Video.Clips[0].Duration == Cut && Video.Clips[0].Speed?.Rate.ToDouble() > 1 && Video.End == end, undo: true);
            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.SuperimposeSource, () => Video.Clips[0].MediaId != source
                && Session.Sequence.VideoTracks.Skip(1).Any(t => t.ClipAt(Time.Zero)?.MediaId == source), undo: true);
            Session.SeekToStart();
            await VisitAsync(TimelineShortcuts.InsertSource, () => Video.Clips[0].MediaId == source && Video.End > end
                && Video.Clips.Count == 3 && Audio.Clips.Count == 3, undo: true);
            Session.SeekToStart();
            Session.SetSequenceRange(Time.Zero, Cut);
            await VisitAsync(TimelineShortcuts.OverwriteSource, () => Video.Clips[0].MediaId == source
                && Video.Clips[0].End == Cut && Video.End == end && Session.SequenceIn is null, undo: true);
            Session.ClearMarks();
        }
    }
}
