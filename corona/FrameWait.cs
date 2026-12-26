// RA3 1.12/1.13 only. Let the CPU sleep for part of the time the engine
// already chose to spend polling. The engine still owns every frame deadline.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

public static class FrameWait
{
    internal const string Loop =
        "8B D6 2B D0 33 ED 01 15 ?? ?? ?? ?? 3B C6 89 15 ?? ?? ?? ?? 73 22 " +
        "8D 54 24 14 52 89 6C 24 18 E8 ?? ?? ?? ?? 83 C4 04 E8 ?? ?? ?? ?? " +
        "8B C8 2B 05 ?? ?? ?? ?? 3B C6 72 DE 89 0D ?? ?? ?? ??";
    const int Store = 14, LoopSize = 62;
    const uint HighResolution = 2, TimerAccess = 0x100002; // SYNCHRONIZE | TIMER_MODIFY_STATE

    public static int Locate(byte[] image)
    {
        int start = AutoZoom.FindUnique(image, Loop);
        long total = BitConverter.ToUInt32(image, start + 8);
        if (total + 4 != BitConverter.ToUInt32(image, start + 16) ||
            total + 12 != BitConverter.ToUInt32(image, start + 48) ||
            total + 12 != BitConverter.ToUInt32(image, start + 58))
            throw new InvalidDataException("Inconsistent frame timing counters");
        int sleep = checked(start + 36 + BitConverter.ToInt32(image, start + 32));
        int clock = checked(start + 44 + BitConverter.ToInt32(image, start + 40));
        byte[] yieldCall = { 0x8B, 0x44, 0x24, 0x04, 0x8B, 0x08, 0x6A, 0x01, 0x51, 0xFF, 0x15 };
        if (sleep < 0 || sleep > image.Length - 16 || image[sleep + 15] != 0xC3 ||
            clock < 0 || clock > image.Length - 5 || image[clock] != 0xE9)
            throw new InvalidDataException("Unknown clock or poll function");
        for (int i = 0; i < yieldCall.Length; ++i)
            if (image[sleep + i] != yieldCall[i]) throw new InvalidDataException("Unknown yield function");
        return start + Store;
    }

    // The original unsigned comparison is consumed by the branch just after this
    // store. Preserve it along with all registers, including XMM and x87 state.
    // This code runs once before the poll loop, never on each iteration.
    public static byte[] MakeStub(uint remaining, uint timer, uint setTimer, uint wait)
    {
        var code = new List<byte>();
        Action<uint> dword = n => code.AddRange(BitConverter.GetBytes(n));
        code.AddRange(new byte[] { 0x89, 0x15 }); dword(remaining); // native mov [remaining],edx
        code.AddRange(new byte[] { 0x9C, 0x83, 0xFA, 3, 0x72, 0 }); // pushfd, jb done
        int shortWait = code.Count - 1;
        code.AddRange(new byte[] { 0x83, 0xFA, 34, 0x77, 0 });       // ja done
        int longWait = code.Count - 1;
        code.AddRange(new byte[] {
            0x60, 0x8B, 0xEC,                                   // pushad, mov ebp,esp
            0x81, 0xEC, 0x10, 0x02, 0, 0, 0x83, 0xE4, 0xF0,     // reserve aligned scratch
            0x0F, 0xAE, 0x04, 0x24,                             // fxsave [esp]
            0x8D, 0x5A, 0xFF,                                   // ebx = remaining - 1 (timeout)
            0x8D, 0x42, 0xFE, 0x69, 0xC0 });                    // eax = remaining - 2
        dword(unchecked((uint)-10000));                           // relative, units of 100 ns
        code.AddRange(new byte[] {
            0x6A, 0xFF, 0x50, 0x8B, 0xCC,                       // signed 64-bit due time, ecx=&due
            0x33, 0xC0, 0x50, 0x50, 0x50, 0x50, 0x51, 0x68 });
        dword(timer);
        code.Add(0xB8); dword(setTimer);
        code.AddRange(new byte[] { 0xFF, 0xD0, 0x85, 0xC0, 0x74, 0 }); // if not armed, resume polling
        int notArmed = code.Count - 1;
        code.AddRange(new byte[] { 0x6A, 1, 0x53, 0x68 });       // alertable, bounded, like SleepEx
        dword(timer);
        code.Add(0xB8); dword(wait);
        code.AddRange(new byte[] { 0xFF, 0xD0 });
        code[notArmed] = checked((byte)(code.Count - notArmed - 1));
        code.AddRange(new byte[] {
            0x83, 0xC4, 8, 0x0F, 0xAE, 0x0C, 0x24,              // discard due time, fxrstor
            0x8B, 0xE5, 0x61 });                                // mov esp,ebp, popad
        code[shortWait] = checked((byte)(code.Count - shortWait - 1));
        code[longWait] = checked((byte)(code.Count - longWait - 1));
        code.AddRange(new byte[] { 0x9D, 0xC3 });
        return code.ToArray();
    }

    static uint Api(string name)
    {
        IntPtr address = GetProcAddress(GetModuleHandle("kernel32.dll"), name);
        if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return unchecked((uint)address.ToInt32());
    }

    internal static void Install(string dir, Lazy<ExtensionImage> game)
    {
        string path = Path.Combine(dir, "SAGEUnlocked.ini");
        if (!File.Exists(path)) return;
        if (!AutoZoom.RenderEnabled(AutoZoom.ReadIni(path, "framewait"))) return;
        if (AutoZoom.ReadIni(path, "skip").IndexOf("limiter", StringComparison.OrdinalIgnoreCase) >= 0) return;
        ExtensionImage source = game.Value;
        int at = Locate(source.Bytes);
        uint remaining = BitConverter.ToUInt32(source.Bytes, at + 2);
        if (remaining < source.Base || remaining - source.Base > source.Bytes.Length - 4)
            throw new InvalidDataException("Frame counter outside game image");
        IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, TimerAccess);
        if (timer == IntPtr.Zero) { AutoZoom.Log(dir, "No high resolution timer, keeping native wait"); return; }
        bool active = false;
        try
        {
            byte[] stub = MakeStub(remaining, unchecked((uint)timer.ToInt32()),
                Api("SetWaitableTimer"), Api("WaitForSingleObjectEx"));
            RenderPatch.Call(source, at, stub, at - Store, LoopSize, ref active);
            AutoZoom.Log(dir, "Frame wait active, original clock with 2 ms polling margin");
        }
        finally
        {
            if (!active) CloseHandle(timer);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string name, uint flags, uint access);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", ExactSpelling = true)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}

// Only used during the bridge's initial load, before the first device or frame.
internal static class RenderPatch
{
    internal static void Call(ExtensionImage source, int offset, byte[] stub, int start, int length, ref bool active)
    {
        UIntPtr size = (UIntPtr)stub.Length;
        IntPtr memory = VirtualAlloc(IntPtr.Zero, size, 0x3000, 4);
        if (memory == IntPtr.Zero) throw new InvalidOperationException("No room for render code");
        try
        {
            Marshal.Copy(stub, 0, memory, stub.Length);
            uint old;
            if (!VirtualProtect(memory, size, 0x20, out old) ||
                !FlushInstructionCache(GetCurrentProcess(), memory, size))
                throw new InvalidOperationException("Cannot prepare render code");
            byte[] call = { 0xE8, 0, 0, 0, 0, 0x90 };
            uint delta = unchecked((uint)memory.ToInt32() - source.Base - (uint)offset - 5);
            Buffer.BlockCopy(BitConverter.GetBytes(delta), 0, call, 1, 4);
            Apply(source, offset, call, start, length, ref active);
        }
        finally
        {
            // An installed call owns its page until the game exits.
            if (!active) VirtualFree(memory, UIntPtr.Zero, 0x8000);
        }
    }

    internal static void Check(ExtensionImage source, int start, int length)
    {
        if (start < 0 || length < 1 || length > source.Bytes.Length - start)
            throw new InvalidDataException("Invalid render range");
        byte[] live = new byte[length];
        Marshal.Copy(new IntPtr(checked((int)source.Base + start)), live, 0, length);
        for (int i = 0; i < length; i++)
            if (live[i] != source.Bytes[start + i]) throw new InvalidDataException("Render code already changed");
    }

    static void Apply(ExtensionImage source, int offset, byte[] change, int start, int length, ref bool active)
    {
        Check(source, start, length);
        if (offset < start || offset - start > length - change.Length)
            throw new InvalidDataException("Invalid render offset");
        IntPtr site = new IntPtr(checked((int)source.Base + offset));
        uint old, ignored;
        UIntPtr size = (UIntPtr)change.Length;
        if (!VirtualProtect(site, size, 0x40, out old))
            throw new InvalidOperationException("Render site not writable");
        try
        {
            Marshal.Copy(change, 0, site, change.Length);
            active = true;
        }
        finally
        {
            bool restored = VirtualProtect(site, size, old, out ignored);
            bool flushed = FlushInstructionCache(GetCurrentProcess(), site, size);
            if (!restored || !flushed) throw new InvalidOperationException("Render code finalization failed");
        }
    }
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
}
