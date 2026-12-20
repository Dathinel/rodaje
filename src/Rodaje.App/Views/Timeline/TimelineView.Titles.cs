using Microsoft.UI.Xaml;
using Rodaje.App.Services;
using Rodaje.App.Services.Effects;
using Rodaje.App.Services.MotionTemplates;
using Rodaje.App.Services.Packages;
using Rodaje.App.Services.Titles;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Packages;
using Rodaje.Packages.Content;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Rodaje.App.Views.Timeline;

/// <summary>Soltar un estilo o una plantilla en la pista, el corte o el clip según su contenido.</summary>
internal sealed partial class TimelineView
{
    private string? _dropTitle;
    private MotionTemplateEntry? _dropTemplate;

    private static bool CarriesTitle(DataPackageView view) => view.Contains(TitleDrag.DragFormat);

    private async Task ReadDroppedTitleAsync(DragEventArgs e)
    {
        _dropTitle = null;
        _dropTemplate = null;
        DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            _dropTitle = (await e.DataView.GetDataAsync(TitleDrag.DragFormat))?.ToString();
            if (_services is { } services)
            {
                _dropTemplate = await TemplateDrops.ReadAsync(services.Packages.Installed, _dropTitle);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _dropTitle = null;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private Time DropTitleDuration => _dropTemplate is { Kind: TemplateKind.Title } title
        ? Time.FromSeconds(title.Document.DurationSeconds) : TitleEdits.DefaultDuration;

    /// <summary>La pista (o nula: la libre más alta) y el instante donde caería el título.</summary>
    private (Track? Track, Time At)? PlanTitleDrop(DragEventArgs e)
    {
        if (Session is not { } session || _renderer?.Layout is not { } layout)
        {
            return null;
        }

        Point p = e.GetPosition(LanesHost);
        Time at = Time.Max(Time.Zero, Viewport.XToTime(p.X)).SnapToFrame(session.Sequence.FrameRate);
        return (TitleDrag.TargetTrack(session.Sequence, layout.RowAt(ContentY(p.Y))?.Track, at, DropTitleDuration), at);
    }

    private (Track Track, Clip Clip)? PlanEffectDrop(DragEventArgs e)
    {
        Point p = e.GetPosition(LanesHost);
        Track? track = _renderer?.Layout?.RowStrictlyAt(ContentY(p.Y))?.Track;
        return track is not null && TemplateDrops.EffectTarget(track, Viewport.XToTime(p.X)) is { } clip
            ? (track, clip) : null;
    }

    private void DragOverTitle(DragEventArgs e)
    {
        if (TemplateDrops.TransitionReference(_dropTemplate) is { } transition)
        {
            DragOverTransition(e, transition);
            return;
        }

        e.Handled = true;
        if (_dropTemplate?.Kind == TemplateKind.Effect)
        {
            var target = PlanEffectDrop(e);
            ClearDragOverlay();
            e.AcceptedOperation = target is null ? DataPackageOperation.None : DataPackageOperation.Copy;
            if (target is { } t)
            {
                e.DragUIOverride.Caption = "Aplicar efecto";
                _overlay.Ghost = (t.Track.Id, t.Clip.Start, t.Clip.End);
            }

            Invalidate();
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Texto";
        if (PlanTitleDrop(e) is { Track: { } track, At: var at })
        {
            _overlay.Ghost = (track.Id, at, at + DropTitleDuration);
        }
        else
        {
            ClearDragOverlay();
        }

        Invalidate();
    }

    private async Task DropTitleAsync(DragEventArgs e)
    {
        EditorSession session = Session!;
        e.Handled = true;
        (Track? Track, Time At)? target = PlanTitleDrop(e);
        DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            _dropTitle ??= (await e.DataView.GetDataAsync(TitleDrag.DragFormat))?.ToString();
            if (_dropTitle is not { } reference || target is not { } t || _services is not { } services)
            {
                return;
            }

            // Una plantilla de movimiento de títulos se suelta igual que un estilo (D-064).
            PackageScan installed = services.Packages.Installed;
            string droppedOn = session.SequenceId;
            if (PackageReference.TryParse(reference, out PackageReference? parsed)
                && installed.Find(parsed.PackageId)?.Manifest.FindItem(parsed.ItemId, ItemKind.MotionTemplate) is not null)
            {
                MotionTemplateEntry? template = _dropTemplate ?? await TemplateDrops.ReadAsync(installed, reference);
                if (session.SequenceId != droppedOn)
                {
                    return;
                }

                if (template is null)
                {
                    session.Notify(NotificationSeverity.Warning, "No se pudo soltar", "La plantilla ya no está instalada o no se puede leer.");
                    return;
                }

                if (TemplateDrops.TransitionReference(template) is { } transition)
                {
                    ApplyTransitionDrop(e, transition);
                    return;
                }

                if (template.Kind == TemplateKind.Effect)
                {
                    if (PlanEffectDrop(e) is { Clip: var targetClip })
                    {
                        var effects = new ElementApplier(session, new InstalledContentLoader(() => services.Packages.Installed));
                        if (await effects.ApplyTemplateEffectAsync(template, targetClip.Id))
                        {
                            session.Select([targetClip.Id]);
                        }
                    }

                    return;
                }

                // Si no hubo DragEnter, acabamos de conocer la duración real. Comprobar que el hueco sigue libre.
                session.AddTemplate(template, TemplateDrops.FitsIn(t.Track, t.At, template.Document.DurationSeconds) ? t.Track!.Id : null, t.At);

                return;
            }

            BuiltInStyle? builtIn = BuiltInStyles.All.FirstOrDefault(s => s.Reference == reference);
            var element = new LibraryElement(builtIn?.Name ?? "Texto", "", "", reference, true,
                builtIn is not null ? null : PackageOrigin.Installed, ItemKind.TextStyle);
            var applier = new ElementApplier(session, new InstalledContentLoader(() => services.Packages.Installed));
            string sequenceId = session.SequenceId;
            if (await applier.LoadTextStyleAsync(element) is { } style && session.SequenceId == sequenceId)
            {
                session.AddTitleAt(t.Track?.Id, t.At, style);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            session.Notify(NotificationSeverity.Warning, "No se pudo soltar", ex.Message);
        }
        finally
        {
            _dropTitle = null;
            _dropTemplate = null;
            ClearDragOverlay();
            Invalidate();
            deferral.Complete();
        }
    }
}
