using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>The icons are files Windows picks a size from: each has to be there and hold the sizes it is drawn at.</summary>
public class IconTests
{
    [AvaloniaFact]
    public void The_tray_icon_loads_and_has_the_sizes_of_the_tray_at_every_display_scaling()
    {
        Assert.NotNull(new WindowIcon(AssetLoader.Open(Tray.IconUri)));
        // 16 px at 100 %, 20 at 125 %, 24 at 150 %, 32 at 200 %.
        Assert.Superset(new HashSet<int> { 16, 20, 24, 32 }, Sizes(Tray.IconUri));
    }

    [AvaloniaFact]
    public void The_app_icon_loads_and_goes_up_to_the_size_of_large_icons()
    {
        var app = new Uri("avares://ElementIV/Assets/app.ico");
        Assert.NotNull(new WindowIcon(AssetLoader.Open(app)));
        Assert.Superset(new HashSet<int> { 16, 24, 32, 48, 256 }, Sizes(app));
    }

    /// <summary>The sizes in an icon file's directory: a count after four bytes, then sixteen bytes per picture.</summary>
    private static HashSet<int> Sizes(Uri icon)
    {
        using var stream = AssetLoader.Open(icon);
        using var reader = new BinaryReader(stream);
        Assert.Equal(0, reader.ReadUInt16());
        Assert.Equal(1, reader.ReadUInt16());
        var count = reader.ReadUInt16();
        var sizes = new HashSet<int>();
        for (var i = 0; i < count; i++)
        {
            var width = reader.ReadByte();
            sizes.Add(width == 0 ? 256 : width);
            reader.ReadBytes(15);
        }
        return sizes;
    }
}
