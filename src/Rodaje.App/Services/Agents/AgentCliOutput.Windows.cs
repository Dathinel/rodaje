using System.Runtime.InteropServices;

namespace Rodaje.App.Services.Agents;

/// <summary>Reserva el stdout original para JSON; los procesos hijos reciben NUL.</summary>
internal sealed partial class AgentCliOutput : IDisposable
{
    private readonly nint _original = GetStdHandle(-11);
    private readonly FileStream _nul = new("NUL", FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Inheritable);

    public AgentCliOutput()
    {
        if (!SetStdHandle(-11, _nul.SafeFileHandle.DangerousGetHandle()))
        {
            _nul.Dispose();
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    public void Dispose()
    {
        _ = SetStdHandle(-11, _original);
        _nul.Dispose();
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int handle, nint value);
}
