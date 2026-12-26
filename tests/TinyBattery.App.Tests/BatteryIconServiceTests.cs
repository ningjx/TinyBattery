using Microsoft.Extensions.Logging.Abstractions;
using TinyBattery.Abstractions.Themes;
using TinyBattery.App.Rendering;

namespace TinyBattery.App.Tests;

public sealed class BatteryIconServiceTests
{
    [Fact]
    public void DisposingReturnedIcons_DoesNotBreakSubsequentRequests()
    {
        using var service = new BatteryIconService(
            new FakeThemeStore(),
            new FakeRendererFactory(),
            new FixedSizeProvider(32),
            new DefaultTrayIconProvider(),
            NullLogger<BatteryIconService>.Instance);

        var first = service.GetIcon(new BatteryIconState(80), 32);
        Assert.NotEqual(IntPtr.Zero, first.Handle);
        first.Dispose();

        var firstDefault = service.GetDefaultIcon(32);
        Assert.NotEqual(IntPtr.Zero, firstDefault.Handle);
        firstDefault.Dispose();

        using var second = service.GetIcon(new BatteryIconState(80), 32);
        using var secondDefault = service.GetDefaultIcon(32);
        using var bitmap = second.ToBitmap();

        Assert.NotEqual(IntPtr.Zero, second.Handle);
        Assert.NotEqual(IntPtr.Zero, secondDefault.Handle);
        Assert.Equal(32, bitmap.Width);
    }

    [Fact]
    public void EachRequestReturnsAnIndependentIcon()
    {
        using var service = new BatteryIconService(
            new FakeThemeStore(),
            new FakeRendererFactory(),
            new FixedSizeProvider(32),
            new DefaultTrayIconProvider(),
            NullLogger<BatteryIconService>.Instance);

        using var first = service.GetDefaultIcon(32);
        using var second = service.GetDefaultIcon(32);

        Assert.NotSame(first, second);
    }

    private sealed class FakeThemeStore : IIconThemeStore
    {
        private readonly IconThemeDescriptor _theme = new(
            "classic",
            "Classic",
            "1.0.0",
            "Test",
            null,
            IconThemeKind.Classic,
            Classic: new ClassicIconThemeOptions());

        public IReadOnlyList<IconThemeDescriptor> Themes => [_theme];

        public IconThemeDescriptor Selected => _theme;

        public IReadOnlyList<ThemeDiagnostic> Diagnostics => [];

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public Task ReloadAsync(CancellationToken ct) => Task.CompletedTask;

        public Task SelectAsync(string themeId, CancellationToken ct) =>
            Task.CompletedTask;
    }

    private sealed class FakeRendererFactory : IBatteryIconRendererFactory
    {
        public IBatteryIconRenderer Create(IconThemeDescriptor theme) =>
            new ClassicBatteryIconRenderer(theme.Classic, theme.Id);
    }

    private sealed class FixedSizeProvider : ITrayIconSizeProvider
    {
        private readonly int _size;

        public FixedSizeProvider(int size)
        {
            _size = size;
        }

        public int GetSize() => _size;
    }
}
