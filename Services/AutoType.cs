using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;

namespace VaultKeeper.Services;

/// <summary>
/// Global auto-type hotkey: in any app, press the hotkey and VaultKeeper types the matching entry's
/// username, Tab, password and Enter (or the entry's own Auto-Type sequence) after a fingerprint check.
/// </summary>
public sealed class AutoTypeHotkey : IDisposable
{
    public static readonly (string Label, uint Modifiers, uint Key)[] Choices =
    {
        ("Ctrl+Alt+A", ModControl | ModAlt, 0x41),
        ("Ctrl+Shift+A", ModControl | ModShift, 0x41),
        ("Ctrl+Alt+V", ModControl | ModAlt, 0x56),
        ("Ctrl+Shift+Alt+A", ModControl | ModShift | ModAlt, 0x41),
    };

    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModNoRepeat = 0x4000;
    private const int WmHotkey = 0x0312, WmQuit = 0x0012, WmApp = 0x8000;
    private const int HotkeyId = 0x5654; // "VT"

    private readonly DispatcherQueue _dispatcher;
    private readonly Action _onPressed;
    private Thread? _thread;
    private uint _threadId;

    public AutoTypeHotkey(DispatcherQueue dispatcher, Action onPressed)
    {
        _dispatcher = dispatcher;
        _onPressed = onPressed;
    }

    /// <summary>Null when the hotkey is off or registered; otherwise why it couldn't be registered.</summary>
    public string? Problem { get; private set; }

    /// <summary>Registers the hotkey with this label (e.g. "Ctrl+Alt+A"), or turns it off for null/empty.</summary>
    public void Apply(string? label)
    {
        Stop();
        Problem = null;
        var choice = Choices.FirstOrDefault(c => c.Label == label);
        if (choice.Label is null) return;

        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            bool ok = RegisterHotKey(IntPtr.Zero, HotkeyId, choice.Modifiers | ModNoRepeat, choice.Key);
            if (!ok) Problem = $"{choice.Label} is already used by another app. Pick a different auto-type hotkey in Settings.";
            ready.Set();
            if (!ok) return;
            try
            {
                while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.message == WmHotkey && (int)msg.wParam == HotkeyId) _dispatcher.TryEnqueue(() => _onPressed());
                    if (msg.message == WmApp) break;
                }
            }
            finally
            {
                UnregisterHotKey(IntPtr.Zero, HotkeyId);
            }
        }) { IsBackground = true, Name = "VaultKeeper auto-type hotkey" };
        _thread.Start();
        ready.Wait(2000);
    }

    public void Stop()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WmApp, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
        _thread = null;
    }

    public void Dispose() => Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}

/// <summary>Types keystrokes into the window in front (SendInput with Unicode characters).</summary>
public static class KeyboardTyper
{
    public static IntPtr ForegroundWindow => GetForegroundWindow();

    public static string WindowTitle(IntPtr hwnd)
    {
        int length = GetWindowTextLength(hwnd);
        if (length <= 0) return "";
        var sb = new StringBuilder(length + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static uint ProcessId(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    /// <summary>The program's file name, e.g. "UniFi OS Server.exe" ("" if Windows won't say).</summary>
    public static string ProcessName(IntPtr hwnd)
    {
        var pid = ProcessId(hwnd);
        if (pid == 0) return "";
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(process, 0, sb, ref size) ? Path.GetFileName(sb.ToString(0, size)) : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public static bool IsWindow(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindowNative(hwnd);

    /// <summary>An app window someone could sign in to.</summary>
    public sealed record AppWindowInfo(IntPtr Handle, string Title, string ProcessName)
    {
        public string Label => $"{Title}  ({ProcessName})";
    }

    /// <summary>The visible top-level windows of other apps, front to back.</summary>
    public static List<AppWindowInfo> ListAppWindows()
    {
        var list = new List<AppWindowInfo>();
        uint own = (uint)Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            long exStyle = GetWindowLongPtr(hwnd, -20 /* GWL_EXSTYLE */).ToInt64();
            if ((exStyle & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var title = WindowTitle(hwnd).Trim();
            if (title.Length == 0 || ProcessId(hwnd) == own) return true;
            var name = ProcessName(hwnd);
            if (name.Length == 0 || (name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && title == "Program Manager")) return true;
            list.Add(new AppWindowInfo(hwnd, title, name));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Brings the window back to the front; true once it's the foreground window.</summary>
    public static async Task<bool> ActivateAsync(IntPtr hwnd)
    {
        for (int i = 0; i < 15; i++)
        {
            if (GetForegroundWindow() == hwnd) return true;
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
            SetForegroundWindow(hwnd);
            await Task.Delay(100);
        }
        return GetForegroundWindow() == hwnd;
    }

    /// <summary>Waits until Ctrl, Alt, Shift and Win are released, so they don't change what gets typed.</summary>
    public static async Task WaitForModifiersReleasedAsync()
    {
        int[] keys = { 0x10, 0x11, 0x12, 0x5B, 0x5C }; // Shift, Ctrl, Alt, LWin, RWin
        for (int i = 0; i < 40 && keys.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0); i++) await Task.Delay(50);
    }

    /// <summary>Types the steps. Stops (returning false) if a different window comes to the front.</summary>
    public static async Task<bool> TypeAsync(IReadOnlyList<AutoTypeStep> steps, IntPtr target)
    {
        foreach (var step in steps)
        {
            if (GetForegroundWindow() != target) return false;
            switch (step)
            {
                case TypeText t:
                    foreach (var ch in t.Text)
                    {
                        if (ch == '\n') { SendKey(0x0D); continue; }
                        if (ch == '\r') continue;
                        SendChar(ch);
                        await Task.Delay(8);
                        if (GetForegroundWindow() != target) return false;
                    }
                    break;
                case PressKey k:
                    SendKey(k.VirtualKey);
                    await Task.Delay(40);
                    break;
                case Pause p:
                    await Task.Delay(p.Milliseconds);
                    break;
            }
        }
        return true;
    }

    private static void SendChar(char ch)
    {
        var inputs = new[]
        {
            new Input { type = 1, ki = new KeybdInput { wScan = ch, dwFlags = KeyeventfUnicode } },
            new Input { type = 1, ki = new KeybdInput { wScan = ch, dwFlags = KeyeventfUnicode | KeyeventfKeyup } },
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static void SendKey(ushort vk)
    {
        uint extended = vk is >= 0x21 and <= 0x2E ? KeyeventfExtended : 0; // arrows, Home/End, Delete...
        var inputs = new[]
        {
            new Input { type = 1, ki = new KeybdInput { wVk = vk, dwFlags = extended } },
            new Input { type = 1, ki = new KeybdInput { wVk = vk, dwFlags = extended | KeyeventfKeyup } },
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private const uint KeyeventfExtended = 0x1, KeyeventfKeyup = 0x2, KeyeventfUnicode = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    // INPUT is a union; MOUSEINPUT is its largest member, so pad the keyboard variant to that size.
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public KeybdInput ki;
        private readonly long _pad; // KEYBDINPUT is 24 bytes, MOUSEINPUT 32: sizeof(INPUT) must be 40 on x64
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", EntryPoint = "IsWindow")] private static extern bool IsWindowNative(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
}
