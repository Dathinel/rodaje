using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Tests.Support;

namespace Rodaje.App.Tests.Crashes;

[CollectionDefinition("Filtro nativo", DisableParallelization = true)]
public sealed class NativeFilterGroup;

[Collection("Filtro nativo")]
public sealed unsafe class NativeConcurrentCrashTests
{
    private static int s_forwarded;

    [UnmanagedCallersOnly]
    private static int Previous(void* _) { Interlocked.Increment(ref s_forwarded); return 0; }

    [Fact]
    public void El_segundo_fallo_no_entrega_el_proceso_al_SO_antes_de_terminar_el_informe()
    {
        using var folder = new TempDirectory();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var secondEntered = new ManualResetEventSlim();
        var reporter = new CrashReporter(folder.Path, "1.0.9+prueba", new SessionLog())
        {
            MinidumpWriter = (path, _) => { entered.Set(); release.Wait(); File.WriteAllText(path, "MDMP"); return 0; },
        };
        Type handler = typeof(NativeCrashHandler);
        FieldInfo Reporter = handler.GetField("s_reporter", BindingFlags.Static | BindingFlags.NonPublic)!;
        FieldInfo Entered = handler.GetField("s_entered", BindingFlags.Static | BindingFlags.NonPublic)!;
        FieldInfo Prev = handler.GetField("s_previous", BindingFlags.Static | BindingFlags.NonPublic)!;
        object? oldReporter = Reporter.GetValue(null);
        object? oldEntered = Entered.GetValue(null);
        object? oldPrevious = Prev.GetValue(null);
        MethodInfo callback = handler.GetMethod("OnUnhandledException", BindingFlags.Static | BindingFlags.NonPublic)!;
        RuntimeHelpers.PrepareMethod(callback.MethodHandle);
        nint pointer = callback.MethodHandle.GetFunctionPointer();
        Reporter.SetValue(null, reporter);
        Entered.SetValue(null, 0);
        Prev.SetValue(null, (nint)(delegate* unmanaged<void*, int>)&Previous);
        s_forwarded = 0;
        Thread first = new(() => ((delegate* unmanaged<void*, int>)pointer)(null));
        first.Start();
        Thread? second = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            second = new Thread(() => { secondEntered.Set(); _ = ((delegate* unmanaged<void*, int>)pointer)(null); });
            second.Start();
            Assert.True(secondEntered.Wait(TimeSpan.FromSeconds(10)));
            Assert.False(second.Join(TimeSpan.FromMilliseconds(100)));
            Assert.Equal(0, Volatile.Read(ref s_forwarded));
        }
        finally
        {
            release.Set();
            Assert.True(first.Join(TimeSpan.FromSeconds(20)));
            if (second is not null) Assert.True(second.Join(TimeSpan.FromSeconds(20)));
            Reporter.SetValue(null, oldReporter);
            Entered.SetValue(null, oldEntered);
            Prev.SetValue(null, oldPrevious);
        }
        Assert.Equal(2, Volatile.Read(ref s_forwarded));
        Assert.Equal("MDMP", File.ReadAllText(Assert.Single(Directory.GetFiles(folder.Path, "*.dmp"))));
    }
}
