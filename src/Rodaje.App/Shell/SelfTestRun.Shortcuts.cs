using Rodaje.App.Services.Shortcuts;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    internal static async Task RestoreShortcutsAfterAsync(ShortcutRegistry registry, Func<Task> exercise)
    {
        ShortcutSnapshot before = registry.TakeSnapshot();
        try
        {
            await exercise();
        }
        finally
        {
            registry.Restore(before);
        }
    }
}
