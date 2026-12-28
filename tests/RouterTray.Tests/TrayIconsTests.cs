namespace RouterTray.Tests;

public sealed class TrayIconsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IconChangesAtLocalMidnightAndReturnsToNormalEveryYear(bool active)
    {
        using var icons = new TrayIcons();
        var start = new DateTime(2026, 12, 20);
        var end = new DateTime(2027, 1, 11);

        var regular = icons.Get(start.AddTicks(-1), active);
        var festive = icons.Get(start, active);
        Assert.NotSame(regular, festive);
        Assert.Same(festive, icons.Get(new DateTime(2027, 1, 1), active));
        Assert.Same(festive, icons.Get(end.AddTicks(-1), active));
        Assert.Same(regular, icons.Get(end, active));
        Assert.Same(regular, icons.Get(new DateTime(2027, 7, 1), active));
        Assert.Same(festive, icons.Get(start.AddYears(1), active));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void InactiveProfileIconPreservesTransparencyAndRemovesColor(int month)
    {
        using var icons = new TrayIcons();
        var date = new DateTime(2027, month, 10);
        using var active = icons.Get(date, active: true).ToBitmap();
        using var inactive = icons.Get(date, active: false).ToBitmap();

        Assert.Equal(active.Size, inactive.Size);
        var hasColor = false;
        var hasRed = false;
        for (int y = 0; y < active.Height; y++)
        for (int x = 0; x < active.Width; x++)
        {
            var color = active.GetPixel(x, y);
            var gray = inactive.GetPixel(x, y);
            Assert.Equal(color.A, gray.A);
            if (gray.A == 0) continue;
            hasColor |= color.R != color.B;
            hasRed |= color.R > color.G && color.R > color.B;
            Assert.Equal(gray.R, gray.G);
            Assert.Equal(gray.G, gray.B);
        }
        Assert.True(hasColor);
        if (month == 1) Assert.True(hasRed, "The New Year icon fell back to the standard icon.");
    }
}
