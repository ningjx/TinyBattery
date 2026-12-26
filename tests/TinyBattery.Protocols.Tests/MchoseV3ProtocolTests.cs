using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using TinyBattery.Abstractions.Devices;
using TinyBattery.Abstractions.Protocols;
using TinyBattery.Abstractions.Transports;
using TinyBattery.Protocols.Hid;
using TinyBattery.Protocols.Serialization;

namespace TinyBattery.Protocols.Tests;

public sealed class MchoseV3ProtocolTests
{
    [Fact]
    public async Task HardwareReply_ReturnsPercentAndExpectedRequestFrame()
    {
        var definition = LoadMchose();
        var reply = MchoseReply(0x44);
        Assert.Equal(
            "4D01011000090000373826400400000000100200440008E4CF",
            Convert.ToHexString(reply[..25]));
        var connection = new FakeHidConnection(Candidate(), reply);
        var protocol = new RequestResponseProtocol(
            NullLogger<RequestResponseProtocol>.Instance);

        var readings = await protocol.ReadAsync(
            new ProtocolContext(Candidate(), connection, definition),
            CancellationToken.None);

        var reading = Assert.Single(readings);
        Assert.Equal(68, reading.Battery.Percent);
        Assert.Equal(ChargingState.Discharging, reading.Battery.Charging);
        Assert.Null(reading.Battery.VoltageMv);

        var request = Assert.Single(connection.Writes);
        Assert.Equal(64, request.Length);
        Assert.Equal("4D0101000009000008", Convert.ToHexString(request[..9]));
        Assert.All(request[9..], value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task ChargingFlag_ReturnsCharging()
    {
        var definition = LoadMchose();
        var connection = new FakeHidConnection(Candidate(), MchoseReply(0x55, charging: 1));
        var protocol = new RequestResponseProtocol(
            NullLogger<RequestResponseProtocol>.Instance);

        var readings = await protocol.ReadAsync(
            new ProtocolContext(Candidate(), connection, definition),
            CancellationToken.None);

        var reading = Assert.Single(readings);
        Assert.Equal(85, reading.Battery.Percent);
        Assert.Equal(ChargingState.Charging, reading.Battery.Charging);
    }

    [Fact]
    public async Task BusyReply_IsIgnored()
    {
        var definition = LoadMchose(timeoutMs: 100);
        var reply = MchoseReply(0x55);
        reply[8] = 0xFF;
        var connection = new FakeHidConnection(Candidate(), reply);
        var protocol = new RequestResponseProtocol(
            NullLogger<RequestResponseProtocol>.Instance);

        await Assert.ThrowsAsync<ProtocolException>(() =>
            protocol.ReadAsync(
                new ProtocolContext(Candidate(), connection, definition),
                CancellationToken.None));
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)101)]
    public async Task OutOfRangePercent_Throws(byte percent)
    {
        var definition = LoadMchose();
        var connection = new FakeHidConnection(Candidate(), MchoseReply(percent));
        var protocol = new RequestResponseProtocol(
            NullLogger<RequestResponseProtocol>.Instance);

        await Assert.ThrowsAsync<ProtocolException>(() =>
            protocol.ReadAsync(
                new ProtocolContext(Candidate(), connection, definition),
                CancellationToken.None));
    }

    private static DeviceDefinition LoadMchose(int timeoutMs = 3000)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "mchose.a7-v3-pro.json");
        var json = File.ReadAllText(path);
        var node = JsonNode.Parse(json)
            ?? throw new InvalidOperationException("Fixture produced an empty JSON node.");
        node["protocol"]!["options"]!["timeoutMs"] = timeoutMs;

        return JsonSerializer.Deserialize<DeviceDefinition>(
            node.ToJsonString(),
            ProtocolJson.Options)
            ?? throw new InvalidOperationException("Fixture could not be deserialized.");
    }

    private static DeviceCandidate Candidate() => new(
        "mchose-test",
        TransportKind.Hid,
        VendorId: 0x3837,
        ProductId: 0x1018,
        ProductName: "MCHOSE A7 V3 Pro",
        UsagePage: 0xFF01,
        Usage: 0x0001,
        Interface: "MI_02",
        InputReportLength: 64,
        OutputReportLength: 64);

    private static byte[] MchoseReply(byte percent, byte charging = 0)
    {
        var frame = new byte[64];
        byte[] prefix =
        [
            0x4D, 0x01, 0x01, 0x10, 0x00, 0x09, 0x00, 0x00,
            0x37, 0x38, 0x26, 0x40, 0x04, 0x00, 0x00, 0x00,
            0x00, 0x10, 0x02, charging, percent, 0x00, 0x08, 0xE4,
        ];
        prefix.CopyTo(frame, 0);
        byte checksum = 0;
        for (var index = 2; index < 24; index++)
        {
            checksum ^= frame[index];
        }

        frame[24] = checksum;
        return frame;
    }

    private sealed class FakeHidConnection : IHidConnection
    {
        private readonly Queue<byte[]?> _responses;

        public FakeHidConnection(DeviceCandidate candidate, params byte[]?[] responses)
        {
            Candidate = candidate;
            _responses = new Queue<byte[]?>(responses);
        }

        public DeviceCandidate Candidate { get; }

        public bool IsOpen => true;

        public List<byte[]> Writes { get; } = [];

        public Task WriteAsync(ReadOnlyMemory<byte> report, CancellationToken ct)
        {
            Writes.Add(report.ToArray());
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReadAsync(TimeSpan timeout, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(
                _responses.Count > 0 ? _responses.Dequeue() : null);
        }

        public Task<byte[]> GetFeatureAsync(
            byte reportId,
            int length,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task SetFeatureAsync(
            ReadOnlyMemory<byte> report,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
