using System.Runtime.InteropServices;

namespace VaultKeeper.Services;

/// <summary>
/// Reports when another app's window comes to the front, or the front window's title changes. The callbacks run on
/// the thread that created the watcher (it needs a message loop, like the UI thread). VaultKeeper's own windows are
/// left out.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    private readonly WinEventProc _proc; // kept alive for as long as the hooks exist
    private IntPtr _foregroundHook, _titleHook;

    public event Action<IntPtr>? Changed;

    public ForegroundWatcher()
    {
        _proc = OnEvent;
        _foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _proc, 0, 0, Flags);
        _titleHook = SetWinEventHook(EventObjectNameChange, EventObjectNameChange, IntPtr.Zero, _proc, 0, 0, Flags);
    }

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != ObjIdWindow) return;
        if (eventType == EventObjectNameChange && hwnd != GetForegroundWindow()) return;
        try { Changed?.Invoke(hwnd); }
        catch (Exception ex) { CrashLog.Write(ex, "foreground watcher", fatal: false); }
    }

    public void Dispose()
    {
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_titleHook != IntPtr.Zero) UnhookWinEvent(_titleHook);
        _foregroundHook = _titleHook = IntPtr.Zero;
    }

    private const uint EventSystemForeground = 0x0003, EventObjectNameChange = 0x800C;
    private const uint Flags = 0x0000 /* WINEVENT_OUTOFCONTEXT */ | 0x0002 /* WINEVENT_SKIPOWNPROCESS */;
    private const int ObjIdWindow = 0;

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
