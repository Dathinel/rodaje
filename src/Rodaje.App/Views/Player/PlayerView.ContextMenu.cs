using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Rodaje.App.Services.Shortcuts;

namespace Rodaje.App.Views.Player;

internal sealed partial class PlayerView
{
    private void OnViewerContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.Handled || _shortcuts is null || Session is null
            || Session.IsMaskEditing || Session.IsTrackEditing || Session.EditedCropId is not null
            || _zoneEditor is not null || _inlineEditor is not null || _keyPick is not null
            || _titleDrag is not null || _clipDrag is not null || _compareDragging)
        {
            return;
        }

        var menu = new MenuFlyout();
        Add("Capturar fotograma", ActionIds.CaptureFrame);
        Add("Exportar fotograma…", ActionIds.ExportFrame);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(IsFullScreen ? "Salir de pantalla completa" : "Pantalla completa", PlayerActionIds.FullScreen);
        Add("Visor en otra pantalla", SecondScreenActionId);
        Add("Zonas seguras", PlayerActionIds.SafeAreas);
        Add("Antes y después", PlayerShortcuts.Compare);
        Add("Monitores de imagen", PlayerShortcuts.Scopes);
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach ((string label, RadioMenuFlyoutItem zoom) in new[] { ("Ajustar", ZoomFitItem), ("50 %", ZoomHalfItem), ("100 %", ZoomFullItem) })
        {
            var item = new ToggleMenuFlyoutItem { Text = label, IsChecked = zoom.IsChecked };
            AutomationProperties.SetName(item, label);
            item.Click += (_, _) => SetZoom(zoom);
            menu.Items.Add(item);
        }

        args.Handled = true;
        if (args.TryGetPosition(Stage, out Windows.Foundation.Point point))
        {
            menu.ShowAt(Stage, point);
        }
        else
        {
            menu.ShowAt(Stage);
        }

        void Add(string label, string action)
        {
            var item = new MenuFlyoutItem { Text = label, KeyboardAcceleratorTextOverride = _shortcuts.Registry.GetKeyText(action) };
            AutomationProperties.SetName(item, label);
            item.Click += (_, _) => _shortcuts.Invoke(action);
            menu.Items.Add(item);
        }
    }
}
