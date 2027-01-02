using System.Runtime.CompilerServices;
using Rodaje.App.Services;

namespace Rodaje.App.Tests.Support;

/// <summary>Como <c>Program</c> en la app: una prueba que abre un exe roto no debe dejar un aviso de Windows esperando un clic.</summary>
internal static class NoSystemErrorDialogs
{
    [ModuleInitializer]
    internal static void Initialize() => SystemErrorDialogs.Disable();
}
