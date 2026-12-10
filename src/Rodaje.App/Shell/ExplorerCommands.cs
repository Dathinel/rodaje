using Rodaje.App.Services;

namespace Rodaje.App.Shell;

internal static class ExplorerCommands
{
    public static NotificationAction OpenFolder(EditorSession session, string path) =>
        new("Abrir carpeta", () => Show(session, path));

    public static void Show(EditorSession session, string path)
    {
        try
        {
            using var process = SystemAccess.Start(ExplorerLocation.StartInfo(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            session.Notify(NotificationSeverity.Warning, "No se pudo abrir la carpeta", ex.Message);
        }
    }
}
