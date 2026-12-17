using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

// A blocking Windows message loop with a 5 Hz focus check; no busy polling or
// render hook for keyboard/UI work. The shortcut is registered only in-game.
public static class RepairControl
{
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Message { public IntPtr Window; public uint Id; public UIntPtr W; public IntPtr L; public uint Time; public Point Position; public uint Private; }
    static IntPtr toast;
    static long hideAt;
    const int KeyId = 0x5241;

    public static void Run(uint data, uint network, string directory, Action<string> log)
    {
        bool registered = false, attempted = false;
        int previous = -1;
        uint ownPid = (uint)Process.GetCurrentProcess().Id;
        UIntPtr timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 200, IntPtr.Zero);
        if (timer == UIntPtr.Zero) { log("hotkey timer failed"); return; }
        try {
            Message msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) {
                IntPtr window = GetForegroundWindow();
                uint pid; GetWindowThreadProcessId(window, out pid);
                bool focused = pid == ownPid;
                if (focused && !attempted) {
                    attempted = true;
                    registered = RegisterHotKey(IntPtr.Zero, KeyId, 0x4003, 0x52); // Ctrl+Alt+R, MOD_NOREPEAT.
                    if (!registered) log("Ctrl+Alt+R is already in use; hotkey could not register");
                } else if (!focused) {
                    if (registered) UnregisterHotKey(IntPtr.Zero, KeyId);
                    registered = attempted = false;
                }
                int status = Marshal.ReadInt32((IntPtr)(data + AutoRepair.Status));
                if (msg.Id == 0x0312 && msg.W.ToUInt32() == KeyId && focused) {
                    if (status == 3 || Marshal.ReadInt32((IntPtr)network) != 0) {
                        ShowToast(window, "联机对局：自动维修已停用");
                    } else if (status == 4) {
                        ShowToast(window, "录像播放：自动维修已停用");
                    } else {
                        int enabled = Marshal.ReadInt32((IntPtr)(data + AutoRepair.Enabled)) == 0 ? 1 : 0;
                        Marshal.WriteInt32((IntPtr)(data + AutoRepair.Enabled), enabled);
                        Marshal.WriteInt32((IntPtr)(data + AutoRepair.LastScan), 0);
                        ShowToast(window, enabled == 1 ? "自动维修：已开启" : "自动维修：已关闭");
                        log("hotkey: " + (enabled == 1 ? "on" : "off"));
                    }
                }
                if (status != previous) {
                    log("state=" + status);
                    if (focused && (status == 1 || status == 3 || status == 4))
                        ShowToast(window, status == 1 ? "自动维修：已开启  Ctrl+Alt+R 开关" : status == 3 ? "联机对局：自动维修已停用" : "录像播放：自动维修已停用");
                    previous = status;
                }
                if (hideAt != 0 && (!focused || Stopwatch.GetTimestamp() >= hideAt)) {
                    ShowWindow(toast, 0);
                    hideAt = 0;
                }
                TranslateMessage(ref msg); DispatchMessage(ref msg);
            }
        } catch (Exception error) { log("hotkey controller stopped: " + error.Message); }
        finally {
            if (registered) UnregisterHotKey(IntPtr.Zero, KeyId);
            KillTimer(IntPtr.Zero, timer);
            if (toast != IntPtr.Zero) DestroyWindow(toast);
        }
    }

    static void ShowToast(IntPtr game, string text)
    {
        Rect bounds;
        if (!GetWindowRect(game, out bounds)) return;
        if (toast == IntPtr.Zero) {
            // No activation, no taskbar entry and mouse pass-through. Shown only on state changes.
            toast = CreateWindowEx(0x080800A8, "STATIC", text, 0x80000201,
                0, 0, 360, 42, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (toast == IntPtr.Zero) return;
            SetLayeredWindowAttributes(toast, 0, 230, 2);
            SendMessage(toast, 0x30, GetStockObject(17), new IntPtr(1));
        }
        SetWindowText(toast, text);
        SetWindowPos(toast, new IntPtr(-1), Math.Max(bounds.Left, bounds.Right - 385), bounds.Top + 40, 360, 42, 0x50);
        hideAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 3 / 2;
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint milliseconds, IntPtr callback);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, UIntPtr id);
    [DllImport("user32.dll")] static extern int GetMessage(out Message message, IntPtr window, uint first, uint last);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr argument);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr window, string text);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int index);
}
