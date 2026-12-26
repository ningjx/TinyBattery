using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using TinyBattery.Abstractions.Devices;
using TinyBattery.Abstractions.Paths;
using TinyBattery.Abstractions.State;

namespace TinyBattery.Infrastructure.State;

public sealed class JsonBatteryReadingCache : IBatteryReadingCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<JsonBatteryReadingCache> _logger;
    private readonly object _gate = new();
    private readonly Dictionary<string, ProtocolReading> _readings =
        new(StringComparer.OrdinalIgnoreCase);

    private bool _loaded;

    public JsonBatteryReadingCache(
        IAppPaths paths,
        ILogger<JsonBatteryReadingCache> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public IReadOnlyList<ProtocolReading> GetReadings(string stableId)
    {
        if (string.IsNullOrWhiteSpace(stableId))
        {
            return [];
        }

        lock (_gate)
        {
            EnsureLoaded();
            return _readings.Values
                .Where(reading => BelongsTo(reading.LogicalDeviceId, stableId))
                .OrderBy(
                    reading => reading.LogicalDeviceId,
                    StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public void Save(string stableId, IReadOnlyList<ProtocolReading> readings)
    {
        if (string.IsNullOrWhiteSpace(stableId))
        {
            return;
        }

        lock (_gate)
        {
            EnsureLoaded();
            RemoveFor(stableId);
            foreach (var reading in readings)
            {
                if (!string.IsNullOrWhiteSpace(reading.LogicalDeviceId))
                {
                    _readings[reading.LogicalDeviceId] = reading;
                }
            }

            try
            {
                Persist();
            }
            catch (Exception exception) when (
                exception is IOException
                    or UnauthorizedAccessException
                    or NotSupportedException)
            {
                _logger.LogWarning(
                    exception,
                    "Could not persist battery readings to '{Path}'.",
                    _paths.BatteryReadingsFile);
            }
        }
    }

    private static bool BelongsTo(string logicalDeviceId, string stableId) =>
        string.Equals(logicalDeviceId, stableId, StringComparison.OrdinalIgnoreCase)
        || logicalDeviceId.StartsWith(
            stableId + "/",
            StringComparison.OrdinalIgnoreCase);

    private void RemoveFor(string stableId)
    {
        foreach (var key in _readings.Keys
            .Where(key => BelongsTo(key, stableId))
            .ToArray())
        {
            _readings.Remove(key);
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            if (!File.Exists(_paths.BatteryReadingsFile))
            {
                return;
            }

            var json = File.ReadAllText(_paths.BatteryReadingsFile);
            var document = JsonSerializer.Deserialize<CacheDocument>(json, JsonOptions);
            foreach (var reading in document?.Readings ?? [])
            {
                if (!string.IsNullOrWhiteSpace(reading.LogicalDeviceId))
                {
                    _readings[reading.LogicalDeviceId] = reading;
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or JsonException)
        {
            _readings.Clear();
            _logger.LogWarning(
                exception,
                "Could not load cached battery readings from '{Path}'.",
                _paths.BatteryReadingsFile);
        }
    }

    private void Persist()
    {
        var directory = Path.GetDirectoryName(_paths.BatteryReadingsFile);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var document = new CacheDocument
        {
            Readings = _readings.Values
                .OrderBy(
                    reading => reading.LogicalDeviceId,
                    StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
        var json = JsonSerializer.Serialize(document, JsonOptions);
        var temporaryPath = _paths.BatteryReadingsFile + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, _paths.BatteryReadingsFile, overwrite: true);
    }

    private sealed class CacheDocument
    {
        public int SchemaVersion { get; set; } = 1;

        public List<ProtocolReading> Readings { get; set; } = [];
    }
}
