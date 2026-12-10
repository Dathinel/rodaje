using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Inspector;
using Rodaje.App.Services.Shortcuts;
using Rodaje.Core.Effects;
using Rodaje.Core.Editing;
using Windows.Foundation;

namespace Rodaje.App.Views.Timeline;

/// <summary>Menú contextual de un clip: enlazar o desenlazar, separar audio, y copiar y pegar atributos, y análisis de audio.</summary>
internal sealed partial class TimelineView
{
    private static readonly (ClipAttributeKinds Kind, string Text)[] PasteChoices =
    [
        (ClipAttributeKinds.All, "Todo"),
        (ClipAttributeKinds.Effects, "Efectos"),
        (ClipAttributeKinds.Transform, "Transformación"),
        (ClipAttributeKinds.Speed, "Velocidad"),
        (ClipAttributeKinds.Volume, "Volumen"),
        (ClipAttributeKinds.Text, "Estilo del texto"),
        (ClipAttributeKinds.Shadow, "Sombras"),
    ];

    /// <summary>Abre el menú del clip en <paramref name="p"/>; la selección ya incluye el clip pulsado.</summary>
    private void ShowClipMenu(Point p)
    {
        EditorSession session = Session!;
        var menu = new MenuFlyout();

        LinkAction link = session.LinkActionForSelection;
        var toggleLink = new MenuFlyoutItem
        {
            Text = link == LinkAction.Unlink ? "Desenlazar" : "Enlazar",
            IsEnabled = link != LinkAction.None,
        };
        toggleLink.Click += (_, _) => session.ToggleLinkSelection();
        menu.Items.Add(toggleLink);

        var detach = new MenuFlyoutItem { Text = "Separar audio", IsEnabled = session.CanDetachAudio };
        detach.Click += (_, _) => session.DetachAudioOfSelection();
        menu.Items.Add(detach);
        menu.Items.Add(new MenuFlyoutSeparator());

        ShortcutRegistry registry = _services!.ShortcutRegistry;
        AddMenuAction(menu, "Cortar clips", ActionIds.CutClips);
        AddMenuAction(menu, "Borrar", ActionIds.Delete);
        AddMenuAction(menu, "Cortar en el cursor", ActionIds.Split);
        var copyClips = new MenuFlyoutItem { Text = "Copiar clips", KeyboardAcceleratorTextOverride = registry.GetKeyText(ActionIds.CopyClips) };
        copyClips.Click += (_, _) => session.CopySelection();
        menu.Items.Add(copyClips);
        var duplicate = new MenuFlyoutItem { Text = "Duplicar clip", KeyboardAcceleratorTextOverride = registry.GetKeyText(ActionIds.DuplicateClips) };
        duplicate.Click += (_, _) => session.DuplicateSelection();
        menu.Items.Add(duplicate);
        AddPasteItems(menu, "Pegar en el cursor");
        menu.Items.Add(new MenuFlyoutSeparator());

        // Fundidos de audio hasta el cursor: para clips de audio o videos con su audio enlazado.
        bool hasAudio = Rodaje.App.Services.Audio.LoudnessNormalizer.AudioClips(session).Count > 0;
        var fadeIn = new MenuFlyoutItem
        {
            Text = "Fundido de entrada hasta el cursor",
            IsEnabled = hasAudio,
            KeyboardAcceleratorTextOverride = registry.GetKeyText(TimelineShortcuts.FadeInToCursor),
        };
        fadeIn.Click += (_, _) => session.FadeToPlayhead(FadeHandle.In);
        menu.Items.Add(fadeIn);
        var fadeOut = new MenuFlyoutItem
        {
            Text = "Fundido de salida desde el cursor",
            IsEnabled = hasAudio,
            KeyboardAcceleratorTextOverride = registry.GetKeyText(TimelineShortcuts.FadeOutFromCursor),
        };
        fadeOut.Click += (_, _) => session.FadeToPlayhead(FadeHandle.Out);
        menu.Items.Add(fadeOut);
        menu.Items.Add(new MenuFlyoutSeparator());

        var copy = new MenuFlyoutItem { Text = "Copiar atributos" };
        copy.Click += (_, _) => session.CopyAttributes();
        menu.Items.Add(copy);

        ClipAttributeKinds available = session.CopiedAttributes?.Available ?? ClipAttributeKinds.None;
        var paste = new MenuFlyoutSubItem { Text = "Pegar atributos", IsEnabled = available != ClipAttributeKinds.None };
        bool stillSelection = session.SelectedClipIds.Count > 0 && session.SelectedClipIds.All(id =>
            session.Sequence.FindClip(id) is { Clip: { } clip } && session.Project.FindMedia(clip.MediaId)?.IsStillImage == true);
        foreach ((ClipAttributeKinds kind, string text) in PasteChoices)
        {
            bool applies = kind != ClipAttributeKinds.Speed || !stillSelection;
            var item = new MenuFlyoutItem
            {
                Text = text,
                IsEnabled = (available & kind) != ClipAttributeKinds.None && applies,
            };
            if (!applies)
            {
                ToolTipService.SetToolTip(item, "No aplica a imágenes fijas.");
            }

            item.Click += (_, _) => session.PasteAttributes(kind);
            paste.Items.Add(item);
            if (kind == ClipAttributeKinds.All)
            {
                paste.Items.Add(new MenuFlyoutSeparator());
            }
        }

        menu.Items.Add(paste);
        AddKenBurnsItems(menu);
        AddCompoundItems(menu);
        AddTemplateItems(menu);
        AddOrganizeItems(menu);
        AddAnalysisItems(menu);
        menu.ShowAt(LanesHost, new FlyoutShowOptions { Position = p });
    }

    private void AddMenuAction(MenuFlyout menu, string text, string action, bool enabled = true)
    {
        var item = new MenuFlyoutItem
        {
            Text = text, IsEnabled = enabled,
            KeyboardAcceleratorTextOverride = _services!.ShortcutRegistry.GetKeyText(action),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, text);
        item.Click += (_, _) => _services.Shortcuts.Invoke(action);
        menu.Items.Add(item);
    }

    private void AddPasteItems(MenuFlyout menu, string label)
    {
        AddMenuAction(menu, label, ActionIds.PasteAtCursor, Session!.CanPaste);
        AddMenuAction(menu, "Pegar insertando", ActionIds.PasteInsert, Session.CanPaste);
    }

    private void ShowEmptyMenu(Point p)
    {
        var menu = new MenuFlyout();
        AddPasteItems(menu, "Pegar aquí");
        AddMenuAction(menu, "Añadir marcador", ActionIds.AddMarker);
        AddMenuAction(menu, "Añadir región", ActionIds.AddRegion);
        AddMenuAction(menu, "Cerrar todos los huecos", TimelineShortcuts.CloseGaps);
        AddMenuAction(menu, "Seleccionar todo", ActionIds.SelectAll);
        menu.ShowAt(LanesHost, new FlyoutShowOptions { Position = p });
    }

    private void AddKenBurnsItems(MenuFlyout menu)
    {
        EditorSession session = Session!;
        List<string> photoClips = [.. session.SelectedClipIds.Where(id =>
            session.Sequence.FindClip(id) is { Clip: { } clip } && session.Project.FindMedia(clip.MediaId)?.IsStillImage == true)];
        if (photoClips.Count == 0)
        {
            return;
        }

        var kenBurns = new MenuFlyoutSubItem { Text = "Efecto Ken Burns…" };
        (string Id, string Text)[] choices =
        [
            (MotionPresets.KenBurnsZoomIn, "Acercar"),
            (MotionPresets.KenBurnsZoomOut, "Alejar"),
            (MotionPresets.KenBurnsPanLeft, "Desplazar a la izquierda"),
            (MotionPresets.KenBurnsPanRight, "Desplazar a la derecha"),
        ];

        foreach ((string id, string text) in choices)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => session.Execute(MotionPresetCommands.Apply(session.SequenceId, photoClips, id));
            kenBurns.Items.Add(item);
        }

        menu.Items.Add(kenBurns);
    }
}
