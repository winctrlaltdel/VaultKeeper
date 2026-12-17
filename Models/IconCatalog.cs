using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;

namespace VaultKeeper.Models;

public sealed record IconOption(string Glyph, string Name);

public sealed record ColorOption(string Hex, string Name)
{
    public SolidColorBrush Brush => new(ColorUtil.Parse(Hex));
}

/// <summary>Built-in icons (Segoe Fluent Icons glyphs) and background colors for entries.</summary>
public static class IconCatalog
{
    public const string DefaultGlyph = "\uE8D7"; // key
    public const string DefaultColor = "#0067C0";

    public static IReadOnlyList<IconOption> Glyphs { get; } = new List<IconOption>
    {
        new("\uE8D7", "Key"),
        new("\uE72E", "Lock"),
        new("\uE77B", "Person"),
        new("\uE715", "Email"),
        new("\uE774", "Website"),
        new("\uE8BD", "Messaging"),
        new("\uE717", "Phone"),
        new("\uE8C7", "Card"),
        new("\uE825", "Bank"),
        new("\uE719", "Shopping"),
        new("\uE7BF", "Cart"),
        new("\uE821", "Work"),
        new("\uE80F", "Home"),
        new("\uE7BE", "School"),
        new("\uE95E", "Health"),
        new("\uE7FC", "Gaming"),
        new("\uE714", "Video"),
        new("\uE8D6", "Music"),
        new("\uE753", "Cloud"),
        new("\uE701", "Wi-Fi"),
        new("\uE7F8", "Computer"),
        new("\uE943", "Code"),
        new("\uE713", "Settings"),
        new("\uE804", "Car"),
        new("\uE709", "Travel"),
        new("\uE8B7", "Folder"),
        new("\uE8A5", "Document"),
        new("\uE8EC", "Tag"),
        new("\uE734", "Star"),
        new("\uEB51", "Heart"),
    };

    public static IReadOnlyList<ColorOption> Colors { get; } = new List<ColorOption>
    {
        new("#0067C0", "Blue"),
        new("#5C2E91", "Purple"),
        new("#B4009E", "Magenta"),
        new("#C42B1C", "Red"),
        new("#CA5010", "Orange"),
        new("#9D5D00", "Amber"),
        new("#107C10", "Green"),
        new("#00796B", "Teal"),
        new("#038387", "Cyan"),
        new("#4A5459", "Slate"),
        new("#2D2D2D", "Charcoal"),
        new("#8E562E", "Brown"),
    };
}
