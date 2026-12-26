using Microsoft.Extensions.Logging;
using TinyBattery.Abstractions.Devices;
using TinyBattery.Abstractions.Protocols;
using TinyBattery.Abstractions.State;
using TinyBattery.Abstractions.Transports;

namespace TinyBattery.Core.Monitoring;

internal sealed class DeviceSession : IAsyncDisposable
{
    private readonly IDeviceTransport _transport;
    private readonly IProtocolRegistry _protocols;
    private readonly IBatteryStateStore _state;
    private readonly IBatteryReadingCache _cache;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _refreshSignal = new(0, 1);
    private readonly Dictionary<string, ProtocolReading> _lastReadings =
        new(StringComparer.OrdinalIgnoreCase);

    private Task? _loop;
    private bool _placeholder;
    private int _failureCount;

    public DeviceSession(
        IDeviceTransport transport,
        DeviceCandidate candidate,
        DeviceDefinition definition,
        IProtocolRegistry protocols,
        IBatteryStateStore state,
        IBatteryReadingCache cache,
        ILogger logger)
    {
        _transport = transport;
        Candidate = candidate;
        Definition = definition;
        _protocols = protocols;
        _state = state;
        _cache = cache;
        _logger = logger;
    }

    public DeviceCandidate Candidate { get; }

    public DeviceDefinition Definition { get; }

    public string StableId => Candidate.StableId;

    public string DefinitionId => Definition.Id;

    public void Start()
    {
        SeedFromCache();
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    private void SeedFromCache()
    {
        var cached = _cache.GetReadings(Candidate.StableId);
        if (cached.Count == 0)
        {
            return;
        }

        foreach (var reading in cached)
        {
            _lastReadings[reading.LogicalDeviceId] = reading;
            _state.Update(new DeviceSnapshot(
                reading.LogicalDeviceId,
                reading.DisplayName,
                DeviceConnectionState.Discovered,
                reading.Battery,
                reading.Battery.Timestamp,
                LastError: null,
                IsStale: true));
        }

        _logger.LogInformation(
            "Restored cached battery reading for '{Device}': {Readings}.",
            Definition.DisplayName,
            string.Join(
                ", ",
                cached.Select(reading =>
                    $"{reading.Battery.Percent?.ToString() ?? "?"}%")));
    }

    public void RequestRefresh()
    {
        try
        {
            if (_refreshSignal.CurrentCount == 0)
            {
                _refreshSignal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null)
        {
            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
            }
        }

        if (_placeholder)
        {
            _state.Remove(Candidate.StableId);
            _placeholder = false;
        }

        foreach (var logicalId in _lastReadings.Keys)
        {
            _state.Remove(logicalId);
        }

        _lastReadings.Clear();
        _cts.Dispose();
        _refreshSignal.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var readings = await ReadWithRetriesAsync(ct);
                ApplyReadings(readings);
                _failureCount = 0;
                DrainRefresh();
                await DelayAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                ApplyFailure(exception);
                _failureCount = Math.Min(_failureCount + 1, 8);
                var backoffSeconds = Math.Min(
                    30,
                    5 * Math.Pow(2, _failureCount - 1));
                _logger.LogWarning(
                    exception,
                    "Battery read failed for '{Device}' ({Definition}); retrying in {Backoff}s.",
                    Definition.DisplayName,
                    Definition.Id,
                    backoffSeconds);

                try
                {
                    await _refreshSignal.WaitAsync(
                        TimeSpan.FromSeconds(backoffSeconds),
                        ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private async Task<IReadOnlyList<ProtocolReading>> ReadWithRetriesAsync(
        CancellationToken ct)
    {
        var retry = Definition.Polling.Retry ?? new RetryOptions();
        var attempts = Math.Clamp(retry.MaxAttempts, 1, 10);
        var backoff = TimeSpan.FromMilliseconds(Math.Clamp(retry.BackoffMs, 0, 60000));
        Exception? lastError = null;

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                await using var connection = await _transport.OpenAsync(Candidate, ct);
                var protocol = _protocols.Resolve(Definition.Protocol.Kind);
                return await protocol.ReadAsync(
                    new ProtocolContext(Candidate, connection, Definition),
                    ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastError = exception;
                if (attempt < attempts)
                {
                    await Task.Delay(backoff, ct);
                }
            }
        }

        throw lastError
            ?? new InvalidOperationException(
                $"Battery read for '{Definition.Id}' produced no result.");
    }

    private void ApplyReadings(IReadOnlyList<ProtocolReading> readings)
    {
        if (_placeholder)
        {
            _state.Remove(Candidate.StableId);
            _placeholder = false;
        }

        var currentIds = readings
            .Select(reading => reading.LogicalDeviceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var staleId in _lastReadings.Keys
            .Where(logicalId => !currentIds.Contains(logicalId))
            .ToArray())
        {
            _lastReadings.Remove(staleId);
            _state.Remove(staleId);
        }

        foreach (var reading in readings)
        {
            _lastReadings[reading.LogicalDeviceId] = reading;
            _state.Update(new DeviceSnapshot(
                reading.LogicalDeviceId,
                reading.DisplayName,
                DeviceConnectionState.Connected,
                reading.Battery,
                reading.Battery.Timestamp,
                null,
                IsStale: false));
        }

        _cache.Save(Candidate.StableId, readings);

        _logger.LogInformation(
            "Battery update for '{Device}': {Readings}.",
            Definition.DisplayName,
            string.Join(
                ", ",
                readings.Select(reading =>
                    $"{reading.Battery.Percent?.ToString() ?? "?"}%"
                    + (reading.Battery.VoltageMv is { } voltage
                        ? $" ({voltage:0} mV)"
                        : string.Empty))));
    }

    private void ApplyFailure(Exception exception)
    {
        var state = Classify(exception);
        if (_lastReadings.Count == 0)
        {
            _placeholder = true;
            _state.Update(new DeviceSnapshot(
                Candidate.StableId,
                Definition.DisplayName,
                state,
                Battery: null,
                LastSuccess: null,
                LastError: exception.Message,
                IsStale: false));
            return;
        }

        foreach (var (logicalId, reading) in _lastReadings)
        {
            _state.Update(new DeviceSnapshot(
                logicalId,
                reading.DisplayName,
                state,
                reading.Battery,
                reading.Battery.Timestamp,
                exception.Message,
                IsStale: true));
        }
    }

    private async Task DelayAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(
            Math.Max(5, Definition.Polling.IntervalSeconds));
        var jitterSeconds = Math.Max(0, Definition.Polling.JitterSeconds);
        var jitter = jitterSeconds == 0
            ? TimeSpan.Zero
            : TimeSpan.FromSeconds(Random.Shared.Next(0, jitterSeconds + 1));
        await _refreshSignal.WaitAsync(interval + jitter, ct);
    }

    private void DrainRefresh()
    {
        try
        {
            while (_refreshSignal.Wait(0))
            {
            }
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static DeviceConnectionState Classify(Exception exception) => exception switch
    {
        UnauthorizedAccessException => DeviceConnectionState.AccessDenied,
        IOException => DeviceConnectionState.Unreachable,
        ProtocolException => DeviceConnectionState.Asleep,
        _ => DeviceConnectionState.Faulted,
    };
}
