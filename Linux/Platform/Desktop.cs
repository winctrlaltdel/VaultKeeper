using System.Diagnostics;

namespace VaultKeeper.Linux.Platform;

/// <summary>Opening web pages and folders with the desktop's default apps.</summary>
public static class Desktop
{
    public static void Open(string target)
    {
        try
        {
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(target);
            Process.Start(psi)?.Dispose();
        }
        catch
        {
            // xdg-utils missing: nothing else to try.
        }
    }

    public static void OpenUrl(Uri uri)
    {
        if (uri.Scheme is "http" or "https") Open(uri.AbsoluteUri);
    }
}
