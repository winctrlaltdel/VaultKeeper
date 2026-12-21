using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;

namespace VaultKeeper.Models;

// Windows (WinUI) display properties for the shared models. The models themselves live in the shared core.

public sealed partial class VaultEntry
{
    private ImageSource? _customIconSource;

    public SolidColorBrush IconBrush => new(ColorUtil.Parse(Data.IconColor));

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

    public SolidColorBrush BadgeBrush => new(ColorUtil.Parse(BadgeColor));
}

public sealed partial record ColorOption
{
    public SolidColorBrush Brush => new(ColorUtil.Parse(Hex));
}

public sealed partial class FolderNavItem
{
    /// <summary>Left margin that shows how deep a subfolder is.</summary>
    public Microsoft.UI.Xaml.Thickness Indent => new(Depth * 16, 0, 0, 0);
}
