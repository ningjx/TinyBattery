using TinyBattery.Abstractions.Devices;
using TinyBattery.Abstractions.Themes;
using TinyBattery.App.Tray;

namespace TinyBattery.App.Tests;

public sealed class TrayDisplaySelectorTests
{
    [Fact]
    public void NoSnapshots_ReturnsNull()
    {
        Assert.Null(TrayDisplaySelector.Select([], null));
    }

    [Fact]
    public void SnapshotWithoutBattery_ReturnsNull()
    {
        var snapshot = Snapshot("device", percent: null);

        Assert.Null(TrayDisplaySelector.Select([snapshot], null));
    }

    [Fact]
    public void PinnedMissing_ReturnsNull()
    {
        var snapshot = Snapshot("device", 80);

        Assert.Null(TrayDisplaySelector.Select([snapshot], "missing"));
    }

    [Fact]
    public void PinnedPresent_IsSelected()
    {
        var first = Snapshot("first", 80);
        var second = Snapshot("second", 40);

        var selected = TrayDisplaySelector.Select([first, second], "first");

        Assert.Same(first, selected);
    }

    [Fact]
    public void LowestBattery_IsSelectedByDefault()
    {
        var first = Snapshot("first", 80);
        var second = Snapshot("second", 40);

        var selected = TrayDisplaySelector.Select([first, second], null);

        Assert.Same(second, selected);
    }

    [Theory]
    [InlineData("fallback", true)]
    [InlineData("classic", false)]
    public void DefaultIconRules(string themeId, bool expectedWithDevice)
    {
        var snapshot = Snapshot("device", 80);

        Assert.Equal(
            expectedWithDevice,
            TrayDisplaySelector.ShouldUseDefaultIcon(themeId, snapshot));
        Assert.True(TrayDisplaySelector.ShouldUseDefaultIcon(themeId, null));
    }

    [Fact]
    public void SleepingSnapshotWithCachedReading_IsSelectedAndReadable()
    {
        var timestamp = DateTimeOffset.UtcNow.AddHours(-1);
        var sleeping = new DeviceSnapshot(
            "device",
            "Device",
            DeviceConnectionState.Asleep,
            new BatteryReading(
                95,
                4258,
                ChargingState.Discharging,
                timestamp),
            timestamp,
            "Timed out.",
            IsStale: true);

        var result = TrayDisplaySelector.Resolve(
            [sleeping],
            [],
            slotCount: 1,
            themeAvailable: true);

        Assert.False(result.UseDefaultIcon);
        Assert.Same(sleeping, result.Slots[0]);
        Assert.True(TrayDisplaySelector.IsReadable(sleeping));
    }

    [Fact]
    public void SleepingSnapshotWithoutReading_KeepsAssignedDeviceSelected()
    {
        var sleeping = new DeviceSnapshot(
            "device",
            "Device",
            DeviceConnectionState.Asleep,
            Battery: null,
            LastSuccess: null,
            "Timed out.",
            IsStale: false);

        var result = TrayDisplaySelector.Resolve(
            [sleeping],
            ["device"],
            slotCount: 1,
            themeAvailable: true);

        Assert.False(result.UseDefaultIcon);
        Assert.Same(sleeping, result.Slots[0]);
        Assert.False(TrayDisplaySelector.IsReadable(sleeping));
    }

    [Fact]
    public void SleepingSnapshotOnly_IsAutoSelectedInsteadOfDefaultIcon()
    {
        var sleeping = new DeviceSnapshot(
            "device",
            "Device",
            DeviceConnectionState.Asleep,
            Battery: null,
            LastSuccess: null,
            "Timed out.",
            IsStale: false);

        var result = TrayDisplaySelector.Resolve(
            [sleeping],
            [],
            slotCount: 1,
            themeAvailable: true);

        Assert.False(result.UseDefaultIcon);
        Assert.Same(sleeping, result.Slots[0]);
    }

    [Fact]
    public void NoSnapshots_UsesDefaultIcon()
    {
        var result = TrayDisplaySelector.Resolve(
            [],
            [],
            slotCount: 1,
            themeAvailable: true);

        Assert.True(result.UseDefaultIcon);
        Assert.Null(result.Slots[0]);
    }

    private static DeviceSnapshot Snapshot(string id, int? percent)
    {
        var battery = percent is null
            ? null
            : new BatteryReading(
                percent,
                null,
                ChargingState.Discharging,
                DateTimeOffset.UtcNow);

        return new DeviceSnapshot(
            id,
            "Device",
            DeviceConnectionState.Connected,
            battery,
            battery?.Timestamp,
            null,
            IsStale: false);
    }
}
