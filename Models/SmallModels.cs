using System.Globalization;

namespace VaultKeeper.Models;

public sealed record VaultFolder(string Id, string Name, int SortOrder, string? ParentId = null);

/// <summary>One line in an entry's history log.</summary>
public sealed record HistoryEvent(DateTimeOffset TimestampUtc, string Action, string? Details);

/// <summary>What is encrypted and stored for each history row.</summary>
public sealed record HistoryRecord(string Action, string? Details);

/// <summary>What is encrypted and stored for each folder row.</summary>
public sealed record FolderData(string Name, string? ParentId = null);

/// <summary>Item in the folder combo box of the edit form.</summary>
public sealed record FolderChoice(string? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A group in the entry list (CollectionViewSource with IsSourceGrouped).</summary>
public sealed class EntryGroup : List<VaultEntry>
{
    public EntryGroup(string key, IEnumerable<VaultEntry> items) : base(items)
    {
        Key = key;
    }

    public string Key { get; }
}

public enum NavKind { All, Attention, Unfiled, Folder, Trash }

/// <summary>Item in the left-hand folder list: built-in views plus the user's folders.</summary>
public sealed class FolderNavItem
{
    public const string AllKey = "all";

    public NavKind Kind { get; init; }
    public string? FolderId { get; init; }
    public string Name { get; init; } = "";
    public string Glyph { get; init; } = "";
    public int Count { get; init; }
    public int Depth { get; init; }
    public bool IsFolder => Kind == NavKind.Folder;
    public string? Path { get; init; }

    /// <summary>Left margin that shows how deep a subfolder is.</summary>
    public Microsoft.UI.Xaml.Thickness Indent => new(Depth * 16, 0, 0, 0);

    public string CountText => Count.ToString(CultureInfo.CurrentCulture);
    public string Key => Kind == NavKind.Folder ? KeyFor(FolderId) : Kind.ToString().ToLowerInvariant();

    public static string KeyFor(string? folderId) => folderId is null ? "unfiled" : "folder:" + folderId;
}

/// <summary>Puts folders in tree order (parents before their children) and works out depth and full path.</summary>
public static class FolderTree
{
    public sealed record Node(VaultFolder Folder, int Depth, string Path);

    public static List<Node> Order(IReadOnlyList<VaultFolder> folders)
    {
        var byId = folders.ToDictionary(f => f.Id);
        // A parent that is missing (deleted on another PC) or that would make a loop counts as top level.
        string? ParentOf(VaultFolder f)
        {
            if (f.ParentId is null || !byId.ContainsKey(f.ParentId)) return null;
            var seen = new HashSet<string> { f.Id };
            for (var p = f.ParentId; p is not null && byId.TryGetValue(p, out var pf); p = pf.ParentId)
                if (!seen.Add(p)) return null;
            return f.ParentId;
        }
        var children = folders.GroupBy(ParentOf).ToDictionary(g => g.Key ?? "", g => g.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        var result = new List<Node>();
        void Walk(string key, int depth, string prefix)
        {
            if (!children.TryGetValue(key, out var list)) return;
            foreach (var f in list)
            {
                var path = prefix.Length == 0 ? f.Name : prefix + " / " + f.Name;
                result.Add(new Node(f, depth, path));
                Walk(f.Id, depth + 1, path);
            }
        }
        Walk("", 0, "");
        return result;
    }

    /// <summary>The folder and every folder below it.</summary>
    public static HashSet<string> SelfAndDescendants(IReadOnlyList<VaultFolder> folders, string folderId)
    {
        var set = new HashSet<string> { folderId };
        bool added = true;
        while (added)
        {
            added = false;
            foreach (var f in folders)
                if (f.ParentId is not null && set.Contains(f.ParentId) && set.Add(f.Id)) added = true;
        }
        return set;
    }
}
