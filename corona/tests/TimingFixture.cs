using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// Ask the built DLL to emit its actual RA3 timing, limiter and zoom stubs
// in a disposable x86 process. No game files or running game are needed.
static class TimingFixture
{
    const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr at, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr at, UIntPtr size, uint type);

    public static void Emit(Assembly core, string output)
    {
        IntPtr arena = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x4000, 0x3000, 4);
        if (arena == IntPtr.Zero) throw new InvalidOperationException("No private timing fixture arena");
        try
        {
            uint a = (uint)arena;
            var program = core.GetType("Program", true);
            var site = program.GetNestedType("SchedSite", BindingFlags.NonPublic);
            var scheduler = Activator.CreateInstance(site, true);
            site.GetField("Advance").SetValue(scheduler, a + 0x2000);
            site.GetField("Exit").SetValue(scheduler, a + 0x2100);
            site.GetField("TimeFn").SetValue(scheduler, a + 0x2200);
            site.GetField("Phase").SetValue(scheduler, (byte)0x58);
            site.GetField("Interp").SetValue(scheduler, (byte)0x60);
            site.GetField("Dispatch").SetValue(scheduler, 0x90u);
            site.GetField("FfGlobal").SetValue(scheduler, a + 0x2300);
            site.GetField("FfOff").SetValue(scheduler, 0x50u);
            program.GetField("newTickFlag", Hidden).SetValue(null, a + 0x1180);
            program.GetMethod("EmitScheduler", Hidden).Invoke(null,
                new object[] { IntPtr.Zero, scheduler, a, a, true, a + 0x2380 });
            program.GetMethod("PatchZoom", Hidden).Invoke(null,
                new object[] { IntPtr.Zero, a + 0x2400, a + 0x2340, 1.5f, a + 0x98, a + 0x4A0 });
            program.GetMethod("PatchLimiterRounding", Hidden).Invoke(null,
                new object[] { IntPtr.Zero, a + 0x2500, true, a + 0x28, a + 0x2C, a + 0x280 });
            byte[] bytes = new byte[0x4000];
            Marshal.Copy(arena, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(output, "timing.bin"), bytes);
            File.WriteAllText(Path.Combine(output, "timing-base.txt"), a.ToString());
        }
        finally { VirtualFree(arena, UIntPtr.Zero, 0x8000); }
    }
}
