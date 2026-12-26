using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using TinyBattery.Abstractions.Devices;
using TinyBattery.Infrastructure.Paths;
using TinyBattery.Infrastructure.State;

namespace TinyBattery.Infrastructure.Tests;

public sealed class JsonBatteryReadingCacheTests
{
    [Fact]
    public void MissingFile_ReturnsNothing()
    {
        var root = CreateRoot();
        try
        {
            var cache = CreateCache(root);

            Assert.Empty(cache.GetReadings("device"));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void SaveAndReload_RestoresBatteryReading()
    {
        var root = CreateRoot();
        try
        {
            var timestamp = new DateTimeOffset(
                2026,
                12,
                26,
                12,
                0,
                0,
                TimeSpan.FromHours(8));
            var cache = CreateCache(root);
            cache.Save(
                "lofree",
                [
                    new ProtocolReading(
                        "lofree",
                        "Lofree Flow Lite",
                        new BatteryReading(
                            95,
                            4258,
                            ChargingState.Discharging,
                            timestamp)),
                ]);

            var readings = CreateCache(root).GetReadings("lofree");

            var reading = Assert.Single(readings);
            Assert.Equal("lofree", reading.LogicalDeviceId);
            Assert.Equal("Lofree Flow Lite", reading.DisplayName);
            Assert.Equal(95, reading.Battery.Percent);
            Assert.Equal(4258, reading.Battery.VoltageMv);
            Assert.Equal(ChargingState.Discharging, reading.Battery.Charging);
            Assert.Equal(timestamp, reading.Battery.Timestamp);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void SaveForAnotherDevice_PreservesExistingReadings()
    {
        var root = CreateRoot();
        try
        {
            CreateCache(root).Save(
                "lofree",
                [Reading("lofree", "Lofree Flow Lite", 95)]);
            CreateCache(root).Save(
                "mchose",
                [Reading("mchose", "MCHOSE A7 V3 Pro", 67)]);

            var reloaded = CreateCache(root);

            Assert.Equal(95, Assert.Single(reloaded.GetReadings("lofree")).Battery.Percent);
            Assert.Equal(67, Assert.Single(reloaded.GetReadings("mchose")).Battery.Percent);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void IndexedReadings_AreMatchedByPrefixAndReplacedTogether()
    {
        var root = CreateRoot();
        try
        {
            CreateCache(root).Save(
                "stable",
                [
                    Reading("stable/0", "Device #0", 90),
                    Reading("stable/1", "Device #1", 50),
                ]);

            Assert.Equal(2, CreateCache(root).GetReadings("stable").Count);
            Assert.Empty(CreateCache(root).GetReadings("stable-extra"));

            CreateCache(root).Save(
                "stable",
                [Reading("stable/1", "Device #1", 49)]);

            var reading = Assert.Single(CreateCache(root).GetReadings("stable"));
            Assert.Equal("stable/1", reading.LogicalDeviceId);
            Assert.Equal(49, reading.Battery.Percent);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void CorruptFile_IsReplacedOnNextSave()
    {
        var root = CreateRoot();
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(
                Path.Combine(root, "battery-readings.json"),
                "{ not valid json");
            var cache = CreateCache(root);

            Assert.Empty(cache.GetReadings("device"));

            cache.Save("device", [Reading("device", "Device", 50)]);

            Assert.Equal(
                50,
                Assert.Single(CreateCache(root).GetReadings("device")).Battery.Percent);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static JsonBatteryReadingCache CreateCache(string root) =>
        new(
            new AppPaths(root),
            NullLogger<JsonBatteryReadingCache>.Instance);

    private static ProtocolReading Reading(
        string id,
        string displayName,
        int percent) =>
        new(
            id,
            displayName,
            new BatteryReading(
                percent,
                null,
                ChargingState.Discharging,
                DateTimeOffset.UtcNow));

    private static string CreateRoot() =>
        Path.Combine(Path.GetTempPath(), "TinyBattery.Tests", Guid.NewGuid().ToString("N"));

    private static void DeleteRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
