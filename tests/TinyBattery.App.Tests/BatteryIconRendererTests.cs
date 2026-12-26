using TinyBattery.Abstractions.Themes;
using TinyBattery.App.Rendering;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;

namespace TinyBattery.App.Tests;

public sealed class ClassicBatteryIconRendererTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    public void Render_Produces32By32Icon(int? percent)
    {
        var renderer = new ClassicBatteryIconRenderer();
        using var icon = renderer.Render(new BatteryIconState(percent), 32);

        Assert.Equal(32, icon.Width);
        Assert.Equal(32, icon.Height);
    }

    [Fact]
    public void RenderBitmap_Produces32By32Bitmap()
    {
        var renderer = new ClassicBatteryIconRenderer();
        using var bitmap = renderer.RenderBitmap(new BatteryIconState(75), 32);

        Assert.Equal(32, bitmap.Width);
        Assert.Equal(32, bitmap.Height);
    }

    [Fact]
    public void RenderBitmap_At16_Produces16By16Bitmap()
    {
        var renderer = new ClassicBatteryIconRenderer();
        using var bitmap = renderer.RenderBitmap(new BatteryIconState(80), 16);

        Assert.Equal(16, bitmap.Width);
        Assert.Equal(16, bitmap.Height);
    }

    [Fact]
    public void Cache_ReturnsSameInstanceForSameState()
    {
        using var cache = new BatteryIconCache(new ClassicBatteryIconRenderer());
        var state = new BatteryIconState(50);

        var first = cache.Get(state, 32);
        var second = cache.Get(state, 32);

        Assert.Same(first, second);
    }

    [Fact]
    public void CustomClassicTheme_UsesConfiguredColor()
    {
        var renderer = new ClassicBatteryIconRenderer(
            new TinyBattery.Abstractions.Themes.ClassicIconThemeOptions(
                HealthyColor: "#2F80ED"));
        using var bitmap = renderer.RenderBitmap(new BatteryIconState(95), 32);

        Assert.Equal(
            System.Drawing.Color.FromArgb(0x2F, 0x80, 0xED).ToArgb(),
            bitmap.GetPixel(10, 16).ToArgb());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-10)]
    [InlineData(0)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(59)]
    [InlineData(60)]
    [InlineData(100)]
    [InlineData(150)]
    public void RenderBitmap_At32_MatchesLofreeLockerIcon(int? percent)
    {
        var renderer = new ClassicBatteryIconRenderer();
        using var actual = renderer.RenderBitmap(new BatteryIconState(percent), 32);
        using var expected = ReferenceLofreeLockerIcon(percent);

        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                Assert.Equal(
                    expected.GetPixel(x, y).ToArgb(),
                    actual.GetPixel(x, y).ToArgb());
            }
        }
    }

    [Fact]
    public void TrayIconSize_MatchesLofreeLocker()
    {
        Assert.Equal(32, new TrayIconSizeProvider().GetSize());
    }

    private static Drawing.Bitmap ReferenceLofreeLockerIcon(int? battery)
    {
        var bmp = new Drawing.Bitmap(
            32,
            32,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Drawing.Graphics.FromImage(bmp);
        graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = Drawing2D.CompositingQuality.HighQuality;
        graphics.Clear(Drawing.Color.Transparent);

        var bodyRect = new Drawing.RectangleF(1.5f, 7.5f, 26.5f, 17f);
        var cavityRect = new Drawing.RectangleF(3.8f, 9.8f, 21.9f, 12.4f);
        using var outer = RoundedRect(bodyRect, 4.5f);
        using var inner = RoundedRect(cavityRect, 2.2f);
        using var shell = new Drawing2D.GraphicsPath(Drawing2D.FillMode.Alternate);
        shell.AddPath(outer, connect: false);
        shell.AddPath(inner, connect: false);
        using var shellBrush = new Drawing.SolidBrush(Drawing.Color.Black);
        graphics.FillPath(shellBrush, shell);

        using var terminal = RoundedRect(
            new Drawing.RectangleF(27.5f, 12.5f, 3.5f, 7f),
            1.75f);
        graphics.FillPath(shellBrush, terminal);

        var normalized = battery is int value
            ? Math.Clamp(value, 0, 100) / 100f
            : 0.35f;
        if (normalized > 0f)
        {
            var fillColor = battery switch
            {
                >= 60 => Drawing.Color.FromArgb(0x45, 0xC9, 0x6B),
                >= 20 => Drawing.Color.FromArgb(0xD9, 0x77, 0x06),
                >= 0 => Drawing.Color.FromArgb(0xC4, 0x2B, 0x1C),
                _ => Drawing.Color.FromArgb(0x7A, 0x7A, 0x7A),
            };
            var fillRect = new Drawing.RectangleF(
                cavityRect.X,
                cavityRect.Y,
                cavityRect.Width * normalized,
                cavityRect.Height);
            using var fill = RoundedRect(fillRect, 2.2f);
            using var fillBrush = new Drawing.SolidBrush(fillColor);
            graphics.FillPath(fillBrush, fill);
        }

        return bmp;
    }

    private static Drawing2D.GraphicsPath RoundedRect(
        Drawing.RectangleF rectangle,
        float radius)
    {
        radius = Math.Min(radius, Math.Min(rectangle.Width, rectangle.Height) / 2f);
        var diameter = radius * 2;
        var path = new Drawing2D.GraphicsPath();
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(
            rectangle.Right - diameter,
            rectangle.Bottom - diameter,
            diameter,
            diameter,
            0,
            90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
