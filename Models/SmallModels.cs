using System.Globalization;

namespace VaultKeeper.Models;

public sealed record VaultFolder(string Id, string Name, int SortOrder);

/// <summary>One line in an entry's history log.</summary>
public sealed record HistoryEvent(DateTimeOffset TimestampUtc, string Action, string? Details);

/// <summary>What is encrypted and stored for each history row.</summary>
public sealed record HistoryRecord(string Action, string? Details);

/// <summary>What is encrypted and stored for each folder row.</summary>
public sealed record FolderData(string Name);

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

public enum NavKind { All, Attention, Unfiled, Folder }

/// <summary>Item in the left-hand folder list: built-in views plus the user's folders.</summary>
public sealed class FolderNavItem
{
    public const string AllKey = "all";

    public NavKind Kind { get; init; }
    public string? FolderId { get; init; }
    public string Name { get; init; } = "";
    public string Glyph { get; init; } = "";
    public int Count { get; init; }

    public string CountText => Count.ToString(CultureInfo.CurrentCulture);
    public string Key => Kind == NavKind.Folder ? KeyFor(FolderId) : Kind.ToString().ToLowerInvariant();

    public static string KeyFor(string? folderId) => folderId is null ? "unfiled" : "folder:" + folderId;
}
