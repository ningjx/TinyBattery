using TinyBattery.Abstractions.Devices;

namespace TinyBattery.Abstractions.State;

public interface IBatteryReadingCache
{
    IReadOnlyList<ProtocolReading> GetReadings(string stableId);

    void Save(string stableId, IReadOnlyList<ProtocolReading> readings);
}
