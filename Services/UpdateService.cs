using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using VaultKeeper.Helpers;

namespace VaultKeeper.Services;

public sealed record ReleaseInfo(
    string Tag,
    string Name,
    string Notes,
    string PageUrl,
    Uri InstallerUrl,
    string InstallerName,
    long InstallerSize,
    Uri? ChecksumsUrl,
    bool Prerelease,
    ParsedVersion Version);

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
}

/// <summary>
/// Checks the project's GitHub releases for a newer VaultKeeper and installs it.
/// A release is usable when it has an installer asset named "VaultKeeper-Setup-*.exe"; if it also has
/// "SHA256SUMS.txt", the download is checked against it.
/// </summary>
public static class UpdateService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"VaultKeeper/{AppInfo.FileVersion}");
        return client;
    }

    /// <summary>The newest release on GitHub that has an installer (betas included), or null if there is none.</summary>
    public static async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{AppInfo.GitHubOwner}/{AppInfo.GitHubRepo}/releases?per_page=30");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, token);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException("Couldn't reach GitHub. Check your internet connection. (" + ex.Message + ")");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new UpdateException("GitHub didn't find the VaultKeeper project. Update checks only work while the repository is public.");
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateException("GitHub is limiting requests right now. Try again in a while.");
            if (!response.IsSuccessStatusCode)
                throw new UpdateException($"GitHub answered with an error ({(int)response.StatusCode}).");

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            ReleaseInfo? best = null;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
                var tag = release.GetProperty("tag_name").GetString();
                var version = AppInfo.Parse(tag);
                if (version is null) continue;

                Uri? installer = null, checksums = null;
                string installerName = "";
                long size = 0;
                foreach (var asset in release.GetProperty("assets").EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    var url = asset.GetProperty("browser_download_url").GetString();
                    if (url is null || !IsGitHubDownload(url)) continue;
                    if (name.StartsWith("VaultKeeper-Setup", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installer = new Uri(url);
                        installerName = name;
                        size = asset.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
                    }
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksums = new Uri(url);
                    }
                }
                if (installer is null) continue;

                if (best is null || version.CompareTo(best.Version) > 0)
                {
                    best = new ReleaseInfo(
                        tag!,
                        release.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } title ? title : tag!,
                        release.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                        release.GetProperty("html_url").GetString() ?? AppInfo.ReleasesUrl,
                        installer, installerName, size, checksums,
                        release.TryGetProperty("prerelease", out var p) && p.GetBoolean(),
                        version);
                }
            }
            return best;
        }
    }

    public static bool IsNewerThanRunning(ReleaseInfo release) =>
        AppInfo.Parse(AppInfo.Label) is not { } current || release.Version.CompareTo(current) > 0;

    /// <summary>Downloads the installer to a temporary folder and checks it against SHA256SUMS.txt if present.</summary>
    public static async Task<string> DownloadInstallerAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken token)
    {
        var folder = Path.Combine(Path.GetTempPath(), "VaultKeeper-Update");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, Path.GetFileName(release.InstallerName));

        using (var response = await Http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, token))
        {
            if (!response.IsSuccessStatusCode) throw new UpdateException($"The download failed ({(int)response.StatusCode}).");
            long total = response.Content.Headers.ContentLength ?? release.InstallerSize;
            await using var source = await response.Content.ReadAsStreamAsync(token);
            await using var file = File.Create(target);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, token)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), token);
                done += read;
                if (total > 0) progress.Report((double)done / total);
            }
        }

        if (release.ChecksumsUrl is not null)
        {
            var sums = await Http.GetStringAsync(release.ChecksumsUrl, token);
            var expected = sums.Split('\n')
                .Select(line => line.Trim().Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(parts => parts.Length >= 2 && parts[^1].Equals(release.InstallerName, StringComparison.OrdinalIgnoreCase))?[0];
            if (expected is not null)
            {
                await using var stream = File.OpenRead(target);
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                {
                    stream.Close();
                    File.Delete(target);
                    throw new UpdateException("The downloaded installer doesn't match the release's checksum, so it wasn't run.");
                }
            }
        }
        return target;
    }

    /// <summary>Starts the installer quietly; it closes VaultKeeper, updates it and reopens it.</summary>
    public static void StartInstaller(string installerPath)
    {
        Process.Start(new ProcessStartInfo(installerPath, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1")
        {
            UseShellExecute = true,
        });
    }

    private static bool IsGitHubDownload(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith($"/{AppInfo.GitHubOwner}/{AppInfo.GitHubRepo}/releases/download/", StringComparison.OrdinalIgnoreCase);
}
