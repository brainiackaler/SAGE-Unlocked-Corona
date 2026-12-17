using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// Read the current world on its own thread and submit normal player commands.
// No object pointers survive a scan, and the render-frame fast path stays native.
public static class AutoRepair
{
    public const string QueuePattern = "83 EC 0C 56 57 6A 74 8B F1 E8 ?? ?? ?? ?? 33 D2 83 C4 04 3B C2 74 ?? 8B 0D ?? ?? ?? ?? 3B CA 74 08 8B 49 28 8B 49 20";
    public const string ContextPattern = "8B 0D ?? ?? ?? ?? 68 27 02 00 00 E8 ?? ?? ?? ?? 8B 8E DC 00 00 00 51 8B C8 E8 ?? ?? ?? ?? 5F 5E 5D 5B 83 C4 14 C2 18 00";
    public const string ArgumentPattern = "E8 ?? ?? ?? ?? 8B 4C 24 04 89 48 04 C7 00 04 00 00 00 C2 04 00";
    public const string ReplayPattern = "A1 ?? ?? ?? ?? 80 78 44 00 74 ?? 8B 0D ?? ?? ?? ?? 68 ?? ?? ?? ?? E8 ?? ?? ?? ?? 8B 0D ?? ?? ?? ?? 50 E8";
    public const string RepairingPattern = "56 8B F1 B8 01 00 00 00 84 46 30 75 ?? 80 7C 24 08 00 74 06 32 C0 5E C2 04 00";
    public const string RepairModulePattern = "8B 44 24 04 8B 80 84 03 00 00 C3";
    public const uint Enabled = 0, Status = 4, LastFrame = 8, LastScan = 12;
    public const uint Scans = 16, Visited = 20, Commands = 24, Limited = 28;
    public const uint StartedAt = 32, LastTicks = 40, TotalTicks = 48, MaximumTicks = 56;
    public const uint CursorBucket = 64, CursorId = 68, Remaining = 72, WorldId = 76, BucketCount = 80, WorldCount = 84;
    public const uint DataOffset = 0x1000;
    // Status: 0 waiting, 1 single-player, 2 switched off, 3 network, 4 replay.
    public sealed class Sites
    {
        public uint Frame, Game, Network, Players, Queue, CreateMessage, AddObjectId, IsRepairing;
    }

    sealed class Code
    {
        public readonly List<byte> Bytes = new List<byte>();
        readonly Dictionary<string, int> labels = new Dictionary<string, int>();
        readonly List<KeyValuePair<int, string>> fixes = new List<KeyValuePair<int, string>>();
        public void E(params byte[] values) { Bytes.AddRange(values); }
        public void U(uint value) { Bytes.AddRange(BitConverter.GetBytes(value)); }
        public void Mark(string name) { labels.Add(name, Bytes.Count); }
        public void J(byte condition, string label) { E(0x0F, condition); fixes.Add(new KeyValuePair<int, string>(Bytes.Count, label)); U(0); }
        public void Jump(string label) { E(0xE9); fixes.Add(new KeyValuePair<int, string>(Bytes.Count, label)); U(0); }
        public void Set(uint address, uint value) { E(0xC7, 0x05); U(address); U(value); }
        public void Call(uint target) { E(0xB8); U(target); E(0xFF, 0xD0); }
        public void Inc(uint address) { E(0xFF, 0x05); U(address); }
        public byte[] Finish(uint at, uint resume)
        {
            E(0xE9); U(unchecked(resume - at - (uint)Bytes.Count - 4));
            foreach (var f in fixes) {
                byte[] value = BitConverter.GetBytes(labels[f.Value] - f.Key - 4);
                for (int i = 0; i < 4; i++) Bytes[f.Key + i] = value[i];
            }
            return Bytes.ToArray();
        }
    }

    public static Sites Inspect(byte[] image, uint imageBase)
    {
        var s = new Sites();
        s.Frame = imageBase + (uint)AutoZoom.FindUnique(image, TraceHooks.FramePattern);
        s.Game = BitConverter.ToUInt32(image, AutoZoom.FindUnique(image, StartupZoom.ClockPattern) + 2);
        s.Network = BitConverter.ToUInt32(image, AutoZoom.FindUnique(image, AutoZoom.NetworkPattern) + 2);
        int context = AutoZoom.FindUnique(image, ContextPattern);
        s.Queue = BitConverter.ToUInt32(image, context + 2);
        s.CreateMessage = imageBase + (uint)AutoZoom.FindUnique(image, QueuePattern);
        s.Players = BitConverter.ToUInt32(image, (int)(s.CreateMessage - imageBase) + 25);
        s.AddObjectId = imageBase + (uint)AutoZoom.FindUnique(image, ArgumentPattern);
        s.IsRepairing = imageBase + (uint)AutoZoom.FindUnique(image, RepairingPattern);
        AutoZoom.FindUnique(image, RepairModulePattern);
        int replay = AutoZoom.FindUnique(image, ReplayPattern);
        if (BitConverter.ToUInt32(image, replay + 1) != s.Game ||
            unchecked(imageBase + (uint)context + 16u + (uint)BitConverter.ToInt32(image, context + 12)) != s.CreateMessage ||
            unchecked(imageBase + (uint)context + 30u + (uint)BitConverter.ToInt32(image, context + 26)) != s.AddObjectId)
            throw new InvalidDataException("Repair command signatures disagree");
        return s;
    }

    public static byte[] MakeStub(uint at, uint resume, uint data, Sites s, uint counter, bool originalPrologue)
    {
        var c = new Code();
        c.E(0x9C, 0x60); // Preserve every register/flag on both the fast and slow paths.
        c.E(0x83, 0x3D); c.U(s.Network); c.E(0); c.J(0x85, "network");
        c.E(0xA1); c.U(s.Game); c.E(0x85, 0xC0); c.J(0x84, "waiting");
        c.E(0x80, 0x78, 0x44, 0); c.J(0x85, "replay");
        c.E(0x83, 0x3D); c.U(data + Enabled); c.E(1); c.J(0x85, "off");
        c.E(0x3B, 0x05); c.U(data + WorldId); c.J(0x84, "sameWorld");
        c.E(0xA3); c.U(data + WorldId); c.Set(data + Remaining, 0); c.Set(data + LastScan, 0); c.Set(data + LastFrame, 0);
        c.Mark("sameWorld");
        c.E(0x8B, 0x50, 0x50, 0x83, 0xFA, 3); c.J(0x82, "waiting");
        c.Set(data + Status, 1);
        c.E(0x3B, 0x15); c.U(data + LastFrame); c.J(0x84, "done");
        c.E(0x89, 0x15); c.U(data + LastFrame);
        c.E(0xA1); c.U(s.Players); c.E(0x85, 0xC0); c.J(0x84, "waiting");
        c.E(0x8B, 0x78, 0x28, 0x85, 0xFF); c.J(0x84, "waiting");
        c.E(0xA1); c.U(s.Game);
        c.E(0x8B, 0x88, 0xC8, 0, 0, 0, 0x89, 0x0D); c.U(data + WorldCount);
        c.E(0x8B, 0xB0, 0xC0, 0, 0, 0, 0x85, 0xF6); c.J(0x84, "done");
        c.E(0x8B, 0x80, 0xC4, 0, 0, 0, 0x85, 0xC0); c.J(0x84, "done");
        c.E(0x3D); c.U(0x100000); c.J(0x87, "done"); // Corrupt-world guard, not a map-size cap.
        c.E(0x3B, 0x05); c.U(data + BucketCount); c.J(0x84, "sameTable");
        c.E(0xA3); c.U(data + BucketCount); c.Set(data + Remaining, 0); c.Set(data + LastScan, 0);
        c.Mark("sameTable");
        c.E(0x83, 0x3D); c.U(data + Remaining); c.E(0); c.J(0x85, "scan");
        c.E(0x8B, 0xCA, 0x2B, 0x0D); c.U(data + LastScan);
        c.E(0x83, 0xF9, 8); c.J(0x82, "done");
        c.E(0xA3); c.U(data + Remaining); c.Set(data + CursorBucket, 0); c.Set(data + CursorId, 0);
        c.Mark("scan");
        // The stack locals start after the 512-byte FXSAVE area.
        c.E(0x8B, 0xEC, 0x81, 0xEC, 0x30, 2, 0, 0, 0x83, 0xE4, 0xF0, 0x0F, 0xAE, 0x04, 0x24);
        c.E(0x89, 0x84, 0x24, 0, 2, 0, 0); // bucket count
        c.E(0x89, 0xBC, 0x24, 4, 2, 0, 0); // local owner
        foreach (byte offset in new byte[] { 8, 12, 20 }) c.E(0xC7, 0x84, 0x24, offset, 2, 0, 0, 0, 0, 0, 0);
        c.E(0x68); c.U(data + StartedAt); c.Call(counter);
        c.Inc(data + Scans);
        c.E(0x8B, 0x1D); c.U(data + CursorBucket);
        c.Mark("bucket");
        c.E(0x8B, 0x3C, 0x9E); // edi is a hash node, not a retained object pointer.
        c.E(0xA1); c.U(data + CursorId); c.E(0x85, 0xC0); c.J(0x84, "node");
        // Re-find the last processed ID in the current table. A destroyed ID
        // restarts this bucket. Never dereference a node saved by an older frame.
        c.E(0x33, 0xD2);
        c.Mark("seek");
        c.E(0x85, 0xFF); c.J(0x84, "seekMissing");
        c.E(0x3B, 0x07); c.J(0x84, "seekFound");
        c.E(0x8B, 0x7F, 8, 0x42, 0x3B, 0x15); c.U(data + WorldCount); c.J(0x86, "seek");
        c.Mark("seekMissing"); c.E(0x8B, 0x3C, 0x9E); c.Jump("node");
        c.Mark("seekFound"); c.E(0x8B, 0x7F, 8);
        c.Mark("node");
        c.E(0x85, 0xFF); c.J(0x84, "nextBucket");
        c.E(0x81, 0xBC, 0x24, 8, 2, 0, 0); c.U(2048); c.J(0x83, "limit");
        c.E(0xFF, 0x84, 0x24, 8, 2, 0, 0);
        c.Inc(data + Visited);
        c.E(0x8B, 0x57, 4, 0x85, 0xD2); c.J(0x84, "nextNode");
        c.E(0x8B, 0x84, 0x24, 4, 2, 0, 0, 0x39, 0x82, 0x18, 4, 0, 0); c.J(0x85, "nextNode");
        c.E(0x8B, 0x42, 4, 0x85, 0xC0); c.J(0x84, "nextNode");
        c.E(0x8B, 0x80, 0xC0, 0, 0, 0, 0x25); c.U(0x202); c.E(0x3D); c.U(0x202); c.J(0x85, "nextNode"); // Selectable STRUCTURE.
        c.E(0xF7, 0x82, 0x80, 0, 0, 0); c.U(0xE4000D); c.J(0x85, "nextNode"); // dead/construction/hidden/unselectable/sold/repair/rebuild.
        c.E(0xF6, 0x82, 0x71, 4, 0, 0, 1); c.J(0x85, "nextNode");
        c.E(0x8B, 0x8A, 0x84, 3, 0, 0, 0x85, 0xC9); c.J(0x84, "nextNode");
        c.E(0x6A, 0); c.Call(s.IsRepairing); c.E(0x84, 0xC0); c.J(0x85, "nextNode");
        c.E(0x8B, 0x57, 4); // Restore the object after the native thiscall.
        c.E(0x8B, 0x8A, 0x3C, 3, 0, 0, 0x85, 0xC9); c.J(0x84, "nextNode");
        c.E(0x8B, 0x01, 0xFF, 0x50, 0x40); // Native Body::getHealthPercent.
        c.E(0xD9, 0x9C, 0x24, 16, 2, 0, 0, 0x8B, 0x84, 0x24, 16, 2, 0, 0, 0x85, 0xC0); c.J(0x8E, "nextNode");
        c.E(0x3D); c.U(0x3F800000); c.J(0x83, "nextNode"); // Also rejects NaN/infinity.
        // A hotkey or a mode change can invalidate a batch after the health query.
        // Bail out through FXRSTOR before using the previous world or owner again.
        c.E(0x83, 0x3D); c.U(s.Network); c.E(0); c.J(0x85, "abort");
        c.E(0xA1); c.U(s.Game); c.E(0x3B, 0x05); c.U(data + WorldId); c.J(0x85, "abort");
        c.E(0x80, 0x78, 0x44, 0); c.J(0x85, "abort");
        c.E(0xA1); c.U(s.Players); c.E(0x85, 0xC0); c.J(0x84, "abort");
        c.E(0x8B, 0x40, 0x28, 0x3B, 0x84, 0x24, 4, 2, 0, 0); c.J(0x85, "abort");
        c.E(0x8B, 0x57, 4, 0x3B, 0x82, 0x18, 4, 0, 0); c.J(0x85, "nextNode");
        c.E(0x8B, 0x0D); c.U(s.Queue); c.E(0x85, 0xC9); c.J(0x84, "finish");
        c.E(0x83, 0x3D); c.U(data + Enabled); c.E(1); c.J(0x85, "abort");
        c.E(0x68); c.U(0x228); c.Call(s.CreateMessage); // MSG_START_SELF_REPAIR, never the UI toggle.
        c.E(0x85, 0xC0); c.J(0x84, "nextNode");
        c.E(0x8B, 0x57, 4, 0xFF, 0xB2, 0xDC, 0, 0, 0, 0x8B, 0xC8); c.Call(s.AddObjectId);
        c.Inc(data + Commands);
        c.E(0x8B, 0x07, 0xA3); c.U(data + CursorId);
        c.E(0xFF, 0x84, 0x24, 12, 2, 0, 0, 0x83, 0xBC, 0x24, 12, 2, 0, 0, 32); c.J(0x83, "limit");
        c.Mark("nextNode"); c.E(0x8B, 0x07, 0xA3); c.U(data + CursorId); c.E(0x8B, 0x7F, 8); c.Jump("node");
        c.Mark("nextBucket");
        c.Set(data + CursorId, 0); c.E(0x43, 0x89, 0x1D); c.U(data + CursorBucket);
        c.E(0xFF, 0x0D); c.U(data + Remaining); c.J(0x84, "complete");
        c.E(0xFF, 0x84, 0x24, 20, 2, 0, 0, 0x81, 0xBC, 0x24, 20, 2, 0, 0); c.U(2048); c.J(0x83, "limit");
        c.Jump("bucket");
        c.Mark("complete"); c.E(0xA1); c.U(data + LastFrame); c.E(0xA3); c.U(data + LastScan); c.Jump("finish");
        c.Mark("abort"); c.Set(data + Remaining, 0); c.Set(data + LastScan, 0); c.Jump("finish");
        c.Mark("limit"); c.Inc(data + Limited);
        c.Mark("finish");
        c.E(0x68); c.U(data + LastTicks); c.Call(counter);
        c.E(0xA1); c.U(data + LastTicks); c.E(0x8B, 0x15); c.U(data + LastTicks + 4);
        c.E(0x2B, 0x05); c.U(data + StartedAt); c.E(0x1B, 0x15); c.U(data + StartedAt + 4);
        c.E(0xA3); c.U(data + LastTicks); c.E(0x89, 0x15); c.U(data + LastTicks + 4);
        c.E(0x01, 0x05); c.U(data + TotalTicks); c.E(0x11, 0x15); c.U(data + TotalTicks + 4);
        c.E(0x3B, 0x15); c.U(data + MaximumTicks + 4); c.J(0x87, "max"); c.J(0x82, "restored");
        c.E(0x3B, 0x05); c.U(data + MaximumTicks); c.J(0x86, "restored");
        c.Mark("max"); c.E(0xA3); c.U(data + MaximumTicks); c.E(0x89, 0x15); c.U(data + MaximumTicks + 4);
        c.Mark("restored"); c.E(0x0F, 0xAE, 0x0C, 0x24, 0x8B, 0xE5); c.Jump("done");
        c.Mark("off"); c.Set(data + Status, 2); c.Jump("reset");
        c.Mark("network"); c.Set(data + Status, 3); c.Jump("reset");
        c.Mark("replay"); c.Set(data + Status, 4); c.Jump("reset");
        c.Mark("waiting"); c.Set(data + Status, 0);
        c.Mark("reset"); c.Set(data + Remaining, 0); c.Set(data + WorldId, 0);
        c.Mark("done"); c.E(0x61, 0x9D);
        if (originalPrologue) c.E(0x51, 0x53, 0x56, 0x8B, 0xF1);
        return c.Finish(at, resume);
    }

    static IntPtr allocation;
    static uint state;
    static long frequency;
    static string directory;
    static Sites installed;

    public static bool EnabledInConfig(string settings)
    {
        var value = System.Text.RegularExpressions.Regex.Match(settings ?? "",
            @"(?im)^[\t ]*autorepair[\t ]*=[\t ]*([^;#\r\n]*)");
        return !value.Success || value.Groups[1].Value.Trim() == "1";
    }

    public static void Install(string dir)
    {
        string ini = Path.Combine(dir, "SAGEUnlocked.ini");
        if (!EnabledInConfig(File.Exists(ini) ? File.ReadAllText(ini) : "")) return;
        ProcessModule module = Process.GetCurrentProcess().MainModule;
        string name = Path.GetFileName(module.FileName);
        if (IntPtr.Size != 4 || (!name.Equals("ra3_1.12.game", StringComparison.OrdinalIgnoreCase) && !name.Equals("ra3_1.13.game", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Auto repair supports RA3 1.12/1.13 only");
        byte[] file = File.ReadAllBytes(module.FileName);
        uint imageBase = BitConverter.ToUInt32(file, BitConverter.ToInt32(file, 0x3C) + 52);
        if (module.BaseAddress.ToInt64() != imageBase) throw new InvalidDataException("Unexpected game relocation");
        Sites s = Inspect(AutoZoom.MapImage(file), imageBase);
        byte[] original = { 0x51, 0x53, 0x56, 0x8B, 0xF1 }, live = new byte[5];
        Marshal.Copy((IntPtr)s.Frame, live, 0, 5);
        bool pristine = true;
        for (int i = 0; i < 5; i++) pristine &= live[i] == original[i];
        uint resume = s.Frame + 5;
        if (!pristine) {
            resume = unchecked(s.Frame + 5u + (uint)BitConverter.ToInt32(live, 1));
            if (live[0] != 0xE9 || s.Frame != StartupZoom.HookSite || resume != StartupZoom.HookTarget)
                throw new InvalidDataException("Camera hook belongs to another extension; repair left disabled");
        }
        allocation = VirtualAlloc(IntPtr.Zero, (UIntPtr)8192, 0x3000, 0x04);
        if (allocation == IntPtr.Zero) throw new InvalidOperationException("Repair allocation failed");
        uint at = unchecked((uint)allocation.ToInt64()), data = at + DataOffset;
        uint counter = unchecked((uint)GetProcAddress(GetModuleHandle("kernel32.dll"), "QueryPerformanceCounter").ToInt64());
        if (counter == 0 || !QueryPerformanceFrequency(out frequency)) throw new InvalidOperationException("Performance counter unavailable");
        byte[] code = MakeStub(at, resume, data, s, counter, pristine);
        if (code.Length > DataOffset) throw new InvalidDataException("Repair stub overlaps its data");
        Marshal.Copy(code, 0, allocation, code.Length);
        Marshal.WriteInt32((IntPtr)(data + Enabled), 1);
        uint old, ignored;
        if (!VirtualProtect(allocation, (UIntPtr)4096, 0x20, out old)) throw new InvalidOperationException("Repair code protection failed");
        byte[] jump = new byte[5]; jump[0] = 0xE9;
        Buffer.BlockCopy(BitConverter.GetBytes(unchecked(at - s.Frame - 5)), 0, jump, 1, 4);
        if (!VirtualProtect((IntPtr)s.Frame, (UIntPtr)5, 0x40, out old)) throw new InvalidOperationException("Repair hook protection failed");
        Marshal.Copy(jump, 0, (IntPtr)s.Frame, 5); VirtualProtect((IntPtr)s.Frame, (UIntPtr)5, old, out ignored);
        FlushInstructionCache(GetCurrentProcess(), IntPtr.Zero, UIntPtr.Zero);
        directory = dir; state = data; installed = s;
        Log("installed; data=0x" + data.ToString("X") + "; mode=actual match; interval=8 logic ticks; Ctrl+Alt+R toggles");
        var thread = new Thread(ControlLoop); thread.IsBackground = true; thread.Start();
    }

    static void Log(string text) { try { File.AppendAllText(Path.Combine(directory, "SAGEAutoRepair.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + text + Environment.NewLine); } catch { } }
    static void ControlLoop() { RepairControl.Run(state, installed.Network, directory, Log); }

    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr length, uint type, uint protection);
    [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr address, UIntPtr length, uint protection, out uint old);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long value);
}
