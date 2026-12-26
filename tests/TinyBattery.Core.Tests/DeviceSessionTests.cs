using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TinyBattery.Abstractions.Devices;
using TinyBattery.Abstractions.Protocols;
using TinyBattery.Abstractions.State;
using TinyBattery.Abstractions.Transports;
using TinyBattery.Core.Monitoring;
using TinyBattery.Core.State;

namespace TinyBattery.Core.Tests;

public sealed class DeviceSessionTests
{
    [Fact]
    public async Task CachedReading_IsRestoredWhenDeviceIsAsleep()
    {
        var stableId = "stable-device";
        var timestamp = new DateTimeOffset(
            2026,
            12,
            26,
            12,
            0,
            0,
            TimeSpan.FromHours(8));
        var cache = new FakeReadingCache();
        cache.Save(
            stableId,
            [Reading(stableId, "Test Device", 95, timestamp)]);
        var state = new InMemoryBatteryStateStore();
        var protocol = new FakeProtocol(
            _ => throw new ProtocolException("Timed out waiting for device."));
        var session = CreateSession(stableId, protocol, state, cache);
        var asleep = WaitForSnapshot(
            state,
            snapshot => snapshot.State == DeviceConnectionState.Asleep
                && snapshot.IsStale);

        session.Start();
        var snapshot = await asleep.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(stableId, snapshot.LogicalDeviceId);
        Assert.Equal("Test Device", snapshot.DisplayName);
        Assert.Equal(95, snapshot.Battery?.Percent);
        Assert.Equal(timestamp, snapshot.Battery?.Timestamp);
        Assert.Equal(timestamp, snapshot.LastSuccess);
        Assert.True(snapshot.IsStale);
        Assert.Equal("Timed out waiting for device.", snapshot.LastError);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task SuccessfulRead_PersistsReadingAndRetainsItWhenSleeping()
    {
        var stableId = "stable-device";
        var timestamp = new DateTimeOffset(
            2026,
            12,
            26,
            12,
            0,
            0,
            TimeSpan.FromHours(8));
        var cache = new FakeReadingCache();
        var state = new InMemoryBatteryStateStore();
        var attempts = 0;
        var protocol = new FakeProtocol(_ =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                return [Reading(stableId, "Test Device", 67, timestamp)];
            }

            throw new ProtocolException("Device is asleep.");
        });
        var session = CreateSession(stableId, protocol, state, cache);
        var connected = WaitForSnapshot(
            state,
            snapshot => snapshot.State == DeviceConnectionState.Connected
                && !snapshot.IsStale);

        session.Start();
        var fresh = await connected.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(67, fresh.Battery?.Percent);
        Assert.Equal(
            67,
            Assert.Single(cache.GetReadings(stableId)).Battery.Percent);

        await Task.Delay(100);
        var asleep = WaitForSnapshot(
            state,
            snapshot => snapshot.State == DeviceConnectionState.Asleep
                && snapshot.IsStale);
        session.RequestRefresh();
        var stale = await asleep.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(67, stale.Battery?.Percent);
        Assert.Equal(timestamp, stale.Battery?.Timestamp);
        Assert.Equal("Device is asleep.", stale.LastError);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task SuccessfulRead_ReplacesStaleIndexedCacheEntries()
    {
        var stableId = "stable-device";
        var cache = new FakeReadingCache();
        cache.Save(
            stableId,
            [
                Reading($"{stableId}/0", "Devices #0", 90, DateTimeOffset.UtcNow),
                Reading($"{stableId}/1", "Devices #1", 50, DateTimeOffset.UtcNow),
            ]);
        var state = new InMemoryBatteryStateStore();
        var protocol = new FakeProtocol(
            _ =>
            [
                Reading(
                    $"{stableId}/1",
                    "Devices #1",
                    49,
                    DateTimeOffset.UtcNow),
            ]);
        var session = CreateSession(stableId, protocol, state, cache);
        var connected = WaitForSnapshot(
            state,
            snapshot => snapshot.State == DeviceConnectionState.Connected
                && snapshot.LogicalDeviceId == $"{stableId}/1"
                && !snapshot.IsStale);

        session.Start();
        await connected.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(
            $"{stableId}/1",
            Assert.Single(state.Snapshot()).LogicalDeviceId);
        var cached = Assert.Single(cache.GetReadings(stableId));
        Assert.Equal($"{stableId}/1", cached.LogicalDeviceId);
        Assert.Equal(49, cached.Battery.Percent);
        await session.DisposeAsync();
    }

    private static DeviceSession CreateSession(
        string stableId,
        FakeProtocol protocol,
        IBatteryStateStore state,
        IBatteryReadingCache cache)
    {
        var candidate = new DeviceCandidate(
            stableId,
            TransportKind.Hid,
            ProductName: "Test Device");
        var definition = new DeviceDefinition(
            2,
            "test.device",
            "Test Device",
            null,
            null,
            new ProtocolDefinition(
                protocol.Kind,
                JsonDocument.Parse("{}").RootElement),
            new PollingOptions
            {
                IntervalSeconds = 60,
                JitterSeconds = 0,
                Retry = new RetryOptions
                {
                    MaxAttempts = 1,
                    BackoffMs = 0,
                },
            });
        return new DeviceSession(
            new FakeTransport(candidate),
            candidate,
            definition,
            new SingleProtocolRegistry(protocol),
            state,
            cache,
            NullLogger.Instance);
    }

    private static Task<DeviceSnapshot> WaitForSnapshot(
        IBatteryStateStore state,
        Func<DeviceSnapshot, bool> predicate)
    {
        var completion = new TaskCompletionSource<DeviceSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        state.Updated += (_, snapshot) =>
        {
            if (predicate(snapshot))
            {
                completion.TrySetResult(snapshot);
            }
        };
        return completion.Task;
    }

    private static ProtocolReading Reading(
        string id,
        string displayName,
        int percent,
        DateTimeOffset timestamp) =>
        new(
            id,
            displayName,
            new BatteryReading(
                percent,
                null,
                ChargingState.Discharging,
                timestamp));

    private sealed class FakeReadingCache : IBatteryReadingCache
    {
        private readonly Dictionary<string, ProtocolReading> _readings =
            new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<ProtocolReading> GetReadings(string stableId)
        {
            var prefix = stableId + "/";
            return _readings.Values
                .Where(reading =>
                    string.Equals(
                        reading.LogicalDeviceId,
                        stableId,
                        StringComparison.OrdinalIgnoreCase)
                    || reading.LogicalDeviceId.StartsWith(
                        prefix,
                        StringComparison.OrdinalIgnoreCase))
                .ToArray();
        }

        public void Save(string stableId, IReadOnlyList<ProtocolReading> readings)
        {
            var prefix = stableId + "/";
            foreach (var key in _readings.Keys
                .Where(key =>
                    string.Equals(key, stableId, StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToArray())
            {
                _readings.Remove(key);
            }

            foreach (var reading in readings)
            {
                _readings[reading.LogicalDeviceId] = reading;
            }
        }
    }

    private sealed class FakeProtocol : IBatteryProtocol
    {
        private readonly Func<ProtocolContext, IReadOnlyList<ProtocolReading>> _read;

        public FakeProtocol(
            Func<ProtocolContext, IReadOnlyList<ProtocolReading>> read)
        {
            _read = read;
        }

        public string Kind => "test.protocol";

        public Task<IReadOnlyList<ProtocolReading>> ReadAsync(
            ProtocolContext context,
            CancellationToken ct) =>
            Task.FromResult(_read(context));
    }

    private sealed class SingleProtocolRegistry : IProtocolRegistry
    {
        private readonly IBatteryProtocol _protocol;

        public SingleProtocolRegistry(IBatteryProtocol protocol)
        {
            _protocol = protocol;
        }

        public IBatteryProtocol Resolve(string kind) =>
            string.Equals(kind, _protocol.Kind, StringComparison.OrdinalIgnoreCase)
                ? _protocol
                : throw new ProtocolException($"No protocol for '{kind}'.");

        public bool TryResolve(string kind, out IBatteryProtocol? protocol)
        {
            if (string.Equals(kind, _protocol.Kind, StringComparison.OrdinalIgnoreCase))
            {
                protocol = _protocol;
                return true;
            }

            protocol = null;
            return false;
        }

        public void Register(IBatteryProtocol protocol)
        {
        }
    }

    private sealed class FakeTransport : IDeviceTransport
    {
        private readonly DeviceCandidate _candidate;

        public FakeTransport(DeviceCandidate candidate)
        {
            _candidate = candidate;
        }

        public TransportKind Kind => TransportKind.Hid;

        public Task<IReadOnlyList<DeviceCandidate>> DiscoverAsync(
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DeviceCandidate>>([_candidate]);

        public Task<IDeviceConnection> OpenAsync(
            DeviceCandidate candidate,
            CancellationToken ct) =>
            Task.FromResult<IDeviceConnection>(
                new FakeConnection(candidate));
    }

    private sealed class FakeConnection : IDeviceConnection
    {
        public FakeConnection(DeviceCandidate candidate)
        {
            Candidate = candidate;
        }

        public DeviceCandidate Candidate { get; }

        public bool IsOpen => true;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
