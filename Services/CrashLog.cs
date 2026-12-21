using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using VaultKeeper.Helpers;

namespace VaultKeeper.Services;

/// <summary>
/// Writes a short text file when something goes wrong, so a problem can be reported. A log holds the error and
/// where in the code it happened, never vault contents: no entries, passwords, names or websites.
/// </summary>
public static class CrashLog
{
    private const int KeepNewest = 20;
    private const string SeenMarker = "last-seen.txt";

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VaultKeeper", "Logs");

    /// <summary>Hooks the process-wide handlers. Call once, first thing in Main.</summary>
    public static void Install(string role)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Write(ex, role + ": unhandled", fatal: e.IsTerminating);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write(e.Exception, role + ": background task", fatal: false);
            e.SetObserved();
        };
    }

    /// <summary>Writes a log file and returns its path (or null if even that failed).</summary>
    public static string? Write(Exception ex, string where, bool fatal)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var now = DateTime.Now;
            var path = Path.Combine(Folder, $"{(fatal ? "crash" : "error")}-{now:yyyy-MM-dd-HHmmss-fff}.txt");
            var sb = new StringBuilder();
            sb.AppendLine(fatal ? "VaultKeeper crash report" : "VaultKeeper error report");
            sb.AppendLine("Time:     " + now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            sb.AppendLine("Version:  " + AppInfo.Label + " (" + AppInfo.FileVersion + ")");
            sb.AppendLine("Windows:  " + Environment.OSVersion.Version + " " + RuntimeInformation.OSArchitecture);
            sb.AppendLine(".NET:     " + RuntimeInformation.FrameworkDescription);
            sb.AppendLine("Where:    " + where);
            sb.AppendLine();
            sb.AppendLine(Describe(ex));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            Prune();
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Exception types, messages and stack traces, inner exceptions included.</summary>
    public static string Describe(Exception ex)
    {
        var sb = new StringBuilder();
        int depth = 0;
        for (var e = ex; e is not null && depth < 8; e = e.InnerException, depth++)
        {
            if (depth > 0) sb.AppendLine().AppendLine("--- caused by ---");
            sb.AppendLine(e.GetType().FullName + ": " + Scrub(e.Message));
            sb.AppendLine(e.StackTrace ?? "(no stack trace)");
        }
        return sb.ToString();
    }

    /// <summary>Takes the user's Windows name out of file paths in messages.</summary>
    public static string Scrub(string message)
    {
        var user = Environment.UserName;
        return string.IsNullOrEmpty(user) ? message : message.Replace("\\" + user + "\\", "\\<user>\\", StringComparison.OrdinalIgnoreCase);
    }

    private static void Prune()
    {
        var old = new DirectoryInfo(Folder).GetFiles("*-????-??-??-*.txt")
            .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(KeepNewest);
        foreach (var f in old) { try { f.Delete(); } catch { } }
    }

    /// <summary>Crash logs written since the user was last told about them (oldest first).</summary>
    public static List<string> UnseenCrashes()
    {
        try
        {
            if (!Directory.Exists(Folder)) return new List<string>();
            var marker = Path.Combine(Folder, SeenMarker);
            var seen = File.Exists(marker) ? File.ReadAllText(marker).Trim() : "";
            return Directory.GetFiles(Folder, "crash-*.txt")
                .Select(Path.GetFileName).OfType<string>()
                .Where(n => string.CompareOrdinal(n, seen) > 0)
                .OrderBy(n => n, StringComparer.Ordinal)
                .Select(n => Path.Combine(Folder, n)).ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static void MarkSeen(string newestPath)
    {
        try { File.WriteAllText(Path.Combine(Folder, SeenMarker), Path.GetFileName(newestPath)); } catch { }
    }
}
