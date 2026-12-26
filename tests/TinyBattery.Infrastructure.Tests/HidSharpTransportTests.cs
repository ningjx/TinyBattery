using TinyBattery.Infrastructure.Hid;

namespace TinyBattery.Infrastructure.Tests;

public sealed class HidSharpTransportTests
{
    private const string MchoseColPath =
        @"\\?\hid#vid_3837&pid_1018&mi_02&col01#9&1ab1bf34&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string MchoseControlPath =
        @"\\?\hid#vid_3837&pid_1018&mi_02&col02#9&1ab1bf34&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    [Fact]
    public void CollectionsOnSameInterfaceWithSharedSerial_GetDistinctStableIds()
    {
        var col = HidSharpTransport.BuildStableId(
            0x3837,
            0x1018,
            "MI_02",
            "0123456789",
            MchoseColPath,
            usagePage: 0xFF0B,
            usage: 0x00C4);
        var control = HidSharpTransport.BuildStableId(
            0x3837,
            0x1018,
            "MI_02",
            "0123456789",
            MchoseControlPath,
            usagePage: 0xFF01,
            usage: 0x0001);

        Assert.NotEqual(col, control);
    }

    [Fact]
    public void SameCollectionInAnotherPort_KeepsStableId()
    {
        const string otherPortPath =
            @"\\?\hid#vid_3837&pid_1018&mi_02&col02#9&77aa11bb&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var original = HidSharpTransport.BuildStableId(
            0x3837,
            0x1018,
            "MI_02",
            "0123456789",
            MchoseControlPath,
            usagePage: 0xFF01,
            usage: 0x0001);
        var moved = HidSharpTransport.BuildStableId(
            0x3837,
            0x1018,
            "MI_02",
            "0123456789",
            otherPortPath,
            usagePage: 0xFF01,
            usage: 0x0001);

        Assert.Equal(original, moved);
    }

    [Fact]
    public void MissingSerial_FallsBackToDevicePath()
    {
        var first = HidSharpTransport.BuildStableId(
            0x05AC,
            0x024F,
            "MI_01",
            serial: null,
            MchoseColPath,
            usagePage: 0xFF02,
            usage: 0x0002);
        var other = HidSharpTransport.BuildStableId(
            0x05AC,
            0x024F,
            "MI_01",
            serial: null,
            MchoseControlPath,
            usagePage: 0xFF02,
            usage: 0x0002);

        Assert.NotEqual(first, other);
    }
}
