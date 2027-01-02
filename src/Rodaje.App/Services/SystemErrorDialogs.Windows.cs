using System.Runtime.InteropServices;

namespace Rodaje.App.Services;

/// <summary>
/// Los avisos modales de Windows al abrir un ejecutable dañado. <c>CreateProcess</c> no vuelve hasta que alguien los
/// cierra y .NET lo llama con un cerrojo de todo el proceso: un solo <c>ffmpeg.exe</c> o módulo roto dejaba sin arrancar
/// a los demás. Sin el aviso, <c>CreateProcess</c> falla al momento y Rodaje da su propio mensaje.
/// </summary>
internal static partial class SystemErrorDialogs
{
    private const uint FailCriticalErrors = 0x0001; // SEM_FAILCRITICALERRORS; no toca los informes de fallos.

    /// <summary>Para todo el proceso; lo heredan los procesos que lance.</summary>
    public static void Disable() => _ = SetErrorMode(GetErrorMode() | FailCriticalErrors);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetErrorMode();

    [LibraryImport("kernel32.dll")]
    private static partial uint SetErrorMode(uint mode);
}
