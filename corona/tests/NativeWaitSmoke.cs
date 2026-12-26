using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Minimal x86 fixture: pass the same "remaining time" register the game supplies.
// Check the native calling convention, real Win32 timer and untouched comparison.
public static class NativeWaitSmoke
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint Run(uint remaining, uint flag);
    static uint Address(IntPtr p) { return unchecked((uint)p.ToInt32()); }

    public static int Main()
    {
        IntPtr memory = IntPtr.Zero, counter = IntPtr.Zero;
        IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x100002);
        if (timer == IntPtr.Zero)
        {
            Console.WriteLine("High-resolution timer unavailable, native wait unchanged");
            return 0;
        }
        try
        {
            IntPtr kernel = GetModuleHandle("kernel32.dll");
            IntPtr set = GetProcAddress(kernel, "SetWaitableTimer"), wait = GetProcAddress(kernel, "WaitForSingleObjectEx");
            if (set == IntPtr.Zero || wait == IntPtr.Zero) throw new Exception("Missing timer API");
            memory = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 4);
            counter = Marshal.AllocHGlobal(64);
            if (memory == IntPtr.Zero) throw new Exception("Missing test page");
            byte[] entry = {
                0x8B,0x54,0x24,4, 0x83,0x7C,0x24,8,1, // edx=remaining, cmp flag,1
                0xE8,0x72,0,0,0, 0x0F,0x92,0xC0,     // call page+0x80, setb al
                0x0F,0xB6,0xC0, 0xC3
            };
            byte[] stub = FrameWait.MakeStub(Address(counter), Address(timer), Address(set), Address(wait));
            Marshal.Copy(entry, 0, memory, entry.Length);
            Marshal.Copy(stub, 0, memory + 128, stub.Length);
            byte[] capacityEntry = {
                0x57, 0x8B, 0x44, 0x24, 8,       // preserve edi, eax=selected index
                0x8B, 0x7C, 0x24, 12,             // edi=&slot
                0xE8, 0x72, 0, 0, 0, 0x5F, 0xC3   // call entry+128, restore edi, return eax
            };
            byte[] capacity = ParticleBuffers.MakeCapacityStub(Address(counter), 2048);
            Marshal.Copy(capacityEntry, 0, memory + 256, capacityEntry.Length);
            Marshal.Copy(capacity, 0, memory + 384, capacity.Length);
            uint old;
            if (!VirtualProtect(memory, (UIntPtr)4096, 0x20, out old) ||
                !FlushInstructionCache(GetCurrentProcess(), memory, (UIntPtr)4096))
                throw new Exception("Cannot prepare test page");
            var run = (Run)Marshal.GetDelegateForFunctionPointer(memory, typeof(Run));
            var clock = Stopwatch.StartNew();
            foreach (uint flag in new uint[] { 0, 1 })
                foreach (uint ms in new uint[] { 0, 1, 2, 3, 8, 16, 34, 35, UInt32.MaxValue })
                    if (run(ms, flag) != 1 - flag || unchecked((uint)Marshal.ReadInt32(counter)) != ms)
                        throw new Exception("Wait changed the deadline or clock branch");
            if (clock.ElapsedMilliseconds < 80) throw new Exception("Timer did not block");
            Console.WriteLine("PASS: native x86 timer, frame counter and comparison preserved");
            var load = (Run)Marshal.GetDelegateForFunctionPointer(memory + 256, typeof(Run));
            IntPtr slots = counter + 8, buffer = counter + 24;
            Marshal.WriteInt32(counter, 0);
            Marshal.WriteInt32(buffer, 16, 4096);
            for (uint i = 0; i < 10000; ++i)
            {
                int chosen = (int)(i % 2);
                Marshal.WriteIntPtr(slots, chosen * 4, IntPtr.Zero);
                Marshal.WriteIntPtr(slots, (1 - chosen) * 4, buffer);
                if (load((uint)chosen, Address(slots)) != 2048) throw new Exception("Missing resource");
                Marshal.WriteIntPtr(slots, chosen * 4, buffer);
                if (load((uint)chosen, Address(slots)) != 4096) throw new Exception("Live resource ignored");
            }
            if (Marshal.ReadInt32(counter) != 10000) throw new Exception("Capacity counter error");
            Console.WriteLine("PASS: native x86 particle capacity, 10000 drops and restorations");
            return 0;
        }
        finally
        {
            if (counter != IntPtr.Zero) Marshal.FreeHGlobal(counter);
            if (memory != IntPtr.Zero) VirtualFree(memory, UIntPtr.Zero, 0x8000);
            CloseHandle(timer);
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string name, uint flags, uint access);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", ExactSpelling = true)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}
