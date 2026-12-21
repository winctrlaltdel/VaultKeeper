using Avalonia;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Helpers;
using VaultKeeper.Services;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

namespace VaultKeeper.Linux;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Browsers start "vaultkeeper" as their native messaging host: run the small relay, no window.
        if (BrowserRelay.IsNativeMessagingLaunch(args))
        {
            CrashLog.Install("browser relay");
            try { return BrowserRelay.Run(); }
            catch (Exception ex) { CrashLog.Write(ex, "browser relay", fatal: true); return 1; }
        }

        if (args.Contains("--version"))
        {
            Console.WriteLine("VaultKeeper " + AppInfo.Label);
            return 0;
        }

        CrashLog.Install("app");
        VaultService.KeyProtector = new LinuxKeyProtector();

        using var instance = SingleInstance.TryAcquire();
        SingleInstance.Current = instance;
        if (instance is null)
        {
            // Already running: ask it to come to the front.
            SingleInstance.SignalOtherInstance();
            return 0;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont();
}
