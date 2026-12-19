using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;

namespace VaultKeeper.Models;

public enum ExpiryState { None, Ok, Soon, Expired }

/// <summary>A decrypted entry as shown in the UI. Rebuilt from the database after every save.</summary>
public sealed class VaultEntry
{
    public const int ExpiringSoonDays = 14;

    private ImageSource? _customIconSource;

    public VaultEntry(string id, string? folderId, EntryData data, DateTimeOffset createdUtc, DateTimeOffset updatedUtc)
    {
        Id = id;
        FolderId = folderId;
        Data = data;
        CreatedUtc = createdUtc;
        UpdatedUtc = updatedUtc;
    }

    public string Id { get; }
    public string? FolderId { get; }
    public EntryData Data { get; }
    public DateTimeOffset CreatedUtc { get; }
    public DateTimeOffset UpdatedUtc { get; }

    // ---- Display helpers (bound from XAML with x:Bind) ----

    public string Title => string.IsNullOrWhiteSpace(Data.Title) ? "(untitled)" : Data.Title;

    public string Subtitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Data.Username)) return Data.Username;
            if (!string.IsNullOrWhiteSpace(Data.Url)) return UrlHelper.DisplayHost(Data.Url);
            return "";
        }
    }

    public string IconGlyph => Data.IconGlyph;
    public SolidColorBrush IconBrush => new(ColorUtil.Parse(Data.IconColor));
    public bool HasCustomIcon => Data.CustomIcon is { Length: > 0 };
    public bool ShowGlyph => !HasCustomIcon;

    public ImageSource? CustomIconSource
    {
        get
        {
            if (_customIconSource is null && Data.CustomIcon is { Length: > 0 } bytes)
            {
                _customIconSource = ImageUtil.FromBytes(bytes, 72);
            }
            return _customIconSource;
        }
    }

    public ExpiryState ExpiryState
    {
        get
        {
            if (!Data.ExpiresEnabled || Data.ExpiresOn is not DateOnly expires) return ExpiryState.None;
            var today = DateOnly.FromDateTime(DateTime.Today);
            if (expires <= today) return ExpiryState.Expired;
            if (expires <= today.AddDays(ExpiringSoonDays)) return ExpiryState.Soon;
            return ExpiryState.Ok;
        }
    }

    public bool IsTrashed => Data.DeletedUtc is not null;

    public bool NeedsAttention => !IsTrashed && (ExpiryState == ExpiryState.Expired || ExpiryState == ExpiryState.Soon);
    public bool ShowExpiryBadge => NeedsAttention;
    public string ExpiryBadgeText => ExpiryState == ExpiryState.Expired ? "Expired" : "Expires soon";
    public SolidColorBrush BadgeBrush =>
        new(ColorUtil.Parse(ExpiryState == ExpiryState.Expired ? "#C42B1C" : "#9D5D00"));

    /// <summary>
    /// Space-separated terms must all match. "#term" only matches tags; plain terms match
    /// name, username, URL and tags.
    /// </summary>
    public bool Matches(string query)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var term in terms)
        {
            if (term.StartsWith('#'))
            {
                var tag = term[1..];
                if (tag.Length == 0) continue;
                if (!Data.Tags.Any(t => t.StartsWith(tag, StringComparison.CurrentCultureIgnoreCase))) return false;
            }
            else
            {
                bool hit = Contains(Data.Title, term) || Contains(Data.Username, term) || Contains(Data.Url, term)
                           || Data.Tags.Any(t => Contains(t, term))
                           || Data.Fields.Any(f => Contains(f.Name, term) || (!f.Protected && Contains(f.Value, term)));
                if (!hit) return false;
            }
        }
        return true;
    }

    private static bool Contains(string haystack, string needle) =>
        haystack.Contains(needle, StringComparison.CurrentCultureIgnoreCase);
}
