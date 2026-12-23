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
    static IntPtr toast, toastFont;
    static int toastDpi;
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
                if (msg.Id == 0x0312 && msg.W.ToUInt32() == KeyId && focused) {
                    if (Marshal.ReadInt32((IntPtr)network) != 0) {
                        ShowToast(window, "联机对局：自动维修已停用");
                    } else {
                        int enabled = Marshal.ReadInt32((IntPtr)(data + AutoRepair.Enabled)) == 0 ? 1 : 0;
                        Marshal.WriteInt32((IntPtr)(data + AutoRepair.Enabled), enabled);
                        Marshal.WriteInt32((IntPtr)(data + AutoRepair.LastScan), 0);
                        ShowToast(window, enabled == 1 ? "自动维修：已开启" : "自动维修：已关闭");
                        log("hotkey: " + (enabled == 1 ? "on" : "off"));
                    }
                }
                int status = Marshal.ReadInt32((IntPtr)(data + AutoRepair.Status));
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
            if (toastFont != IntPtr.Zero) DeleteObject(toastFont);
            toast = toastFont = IntPtr.Zero;
            toastDpi = 0;
            hideAt = 0;
        }
    }

    static int WindowDpi(IntPtr game)
    {
        try { return Math.Max(96, (int)GetDpiForWindow(game)); }
        catch (EntryPointNotFoundException) { return 96; } // Pre-Windows 10
    }

    static Rect ToastBounds(Point origin, int width, int height, int dpi)
    {
        int w = Math.Min(360 * dpi / 96, width), h = Math.Min(42 * dpi / 96, height);
        int inset = 16 * dpi / 96;
        int x = origin.X + width - w - Math.Min(inset, (width - w) / 2);
        int y = origin.Y + Math.Min(inset, (height - h) / 2);
        return new Rect { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }

    static void ShowToast(IntPtr game, string text)
    {
        Rect client;
        Point origin = new Point();
        if (!GetClientRect(game, out client) || client.Right <= 0 || client.Bottom <= 0 ||
            !ClientToScreen(game, ref origin)) return;

        int dpi = WindowDpi(game);
        Rect bounds = ToastBounds(origin, client.Right, client.Bottom, dpi);
        if (toast == IntPtr.Zero) {
            // Mouse pass-through, no activation or taskbar entry. Ellipsize in narrow windows.
            toast = CreateWindowEx(0x080800A8, "STATIC", text, 0x80004201,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (toast == IntPtr.Zero) return;
            SetLayeredWindowAttributes(toast, 0, 230, 2);
        }
        if (toastDpi != dpi) {
            IntPtr font = CreateFont(-15 * dpi / 96, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Microsoft YaHei UI");
            SendMessage(toast, 0x30, font == IntPtr.Zero ? GetStockObject(17) : font, IntPtr.Zero);
            if (toastFont != IntPtr.Zero) DeleteObject(toastFont);
            toastFont = font;
            toastDpi = dpi;
        }
        SetWindowText(toast, text);
        SetWindowPos(toast, new IntPtr(-1), bounds.Left, bounds.Top,
            bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x50);
        hideAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 5 / 2;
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
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charset, uint output, uint clip, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr argument);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr window, string text);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int index);
}
