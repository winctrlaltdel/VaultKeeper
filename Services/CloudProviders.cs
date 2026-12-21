using System.Text.Json;

namespace VaultKeeper.Services;

/// <summary>A cloud storage folder that its provider's desktop app keeps in sync.</summary>
public sealed record CloudLocation(string Provider, string FolderPath)
{
    public override string ToString() =>
        string.IsNullOrEmpty(FolderPath) ? Provider : $"{Provider}   ({FolderPath})";
}

public static class CloudProviders
{
    /// <summary>Where to turn on two-step verification for each provider's account.</summary>
    public static IReadOnlyList<(string Name, string Url)> TwoFactorPages { get; } = new List<(string, string)>
    {
        ("Google account (Google Drive)", "https://myaccount.google.com/signinoptions/twosv"),
        ("Microsoft account (OneDrive)", "https://account.microsoft.com/security"),
        ("Dropbox", "https://www.dropbox.com/account/security"),
        ("Apple Account (iCloud Drive)", "https://support.apple.com/en-us/102660"),
    };

    /// <summary>Finds the synced folders of cloud storage apps installed on this PC.</summary>
    public static List<CloudLocation> Detect()
    {
        var found = new List<CloudLocation>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        void Add(string provider, string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (!Directory.Exists(path)) return;
            }
            catch
            {
                return;
            }
            if (found.Any(l => string.Equals(l.FolderPath.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return;
            found.Add(new CloudLocation(provider, path));
        }

        if (!OperatingSystem.IsWindows())
        {
            // Linux: the folders the usual sync clients create (Dropbox, Nextcloud, ownCloud, the "onedrive"
            // client, Insync/rclone mounts, MEGA, pCloud, Syncthing).
            foreach (var path in DropboxFolders(Path.Combine(home, ".dropbox", "info.json"))) Add("Dropbox", path);
            Add("Dropbox", Path.Combine(home, "Dropbox"));
            Add("Nextcloud", Path.Combine(home, "Nextcloud"));
            Add("ownCloud", Path.Combine(home, "ownCloud"));
            Add("OneDrive", Path.Combine(home, "OneDrive"));
            Add("Google Drive", Path.Combine(home, "Google Drive"));
            Add("Google Drive", Path.Combine(home, "GoogleDrive"));
            Add("Google Drive", Path.Combine(home, "gdrive"));
            Add("MEGA", Path.Combine(home, "MEGA"));
            Add("pCloud", Path.Combine(home, "pCloudDrive"));
            Add("Syncthing", Path.Combine(home, "Sync"));
            return found;
        }

        // Google Drive for desktop: a virtual drive (e.g. G:\My Drive) or a mirrored folder.
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType is DriveType.Fixed or DriveType.Network && drive.IsReady)
                    {
                        Add("Google Drive", Path.Combine(drive.RootDirectory.FullName, "My Drive"));
                    }
                }
                catch { /* drive not ready */ }
            }
        }
        catch { /* ignore */ }
        Add("Google Drive", Path.Combine(home, "My Drive"));
        Add("Google Drive", Path.Combine(home, "Google Drive"));

        Add("OneDrive", Environment.GetEnvironmentVariable("OneDriveConsumer"));
        Add("OneDrive for work or school", Environment.GetEnvironmentVariable("OneDriveCommercial"));
        Add("OneDrive", Environment.GetEnvironmentVariable("OneDrive"));

        foreach (var path in DropboxFolders()) Add("Dropbox", path);
        Add("Dropbox", Path.Combine(home, "Dropbox"));

        Add("iCloud Drive", Path.Combine(home, "iCloudDrive"));
        Add("Box", Path.Combine(home, "Box"));
        return found;
    }

    private static IEnumerable<string> DropboxFolders(params string[] candidates)
    {
        if (candidates.Length == 0) candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dropbox", "info.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dropbox", "info.json"),
        };
        foreach (var file in candidates)
        {
            List<string> paths = new();
            try
            {
                if (!File.Exists(file)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var account in doc.RootElement.EnumerateObject())
                {
                    if (account.Value.ValueKind == JsonValueKind.Object &&
                        account.Value.TryGetProperty("path", out var p) && p.GetString() is { } path)
                    {
                        paths.Add(path);
                    }
                }
            }
            catch { /* unreadable */ }
            foreach (var path in paths) yield return path;
        }
    }
}
