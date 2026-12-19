using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using VaultKeeper.Services;

namespace VaultKeeper;

/// <summary>
/// Entry point. When Firefox starts VaultKeeper.exe as its native messaging host it runs a tiny
/// headless relay (no window); otherwise it starts the normal WinUI app.
/// </summary>
public static class Program
{
    [DllImport("Microsoft.ui.xaml.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern void XamlCheckProcessRequirements();

    [STAThread]
    private static int Main(string[] args)
    {
        if (NativeMessagingHost.IsNativeMessagingLaunch(args))
        {
            return NativeMessagingHost.Run();
        }

        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
