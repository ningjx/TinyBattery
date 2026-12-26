using TinyBattery.App.Hosting;

namespace TinyBattery.App.Tests;

public sealed class RestartArgumentsTests
{
    [Fact]
    public void Build_SkipsSettingsAndInternalArgs_AndAppendsRestartArguments()
    {
        var result = RestartArguments.Build(
            ["--background", "--settings", "--foo", "bar"],
            waitForProcessId: 1234,
            openSettings: true);

        Assert.Equal(
            ["--background", "--foo", "bar", "--settings", "--restart-pid", "1234"],
            result);
    }

    [Fact]
    public void Build_WithoutOpeningSettings_DoesNotAddSettingsOption()
    {
        var result = RestartArguments.Build(
            ["--settings"],
            waitForProcessId: 42,
            openSettings: false);

        Assert.Equal(["--restart-pid", "42"], result);
    }

    [Fact]
    public void Build_RemovesExistingRestartPidOptionAndValue()
    {
        var result = RestartArguments.Build(
            ["--restart-pid", "99", "--foo"],
            waitForProcessId: 7,
            openSettings: false);

        Assert.Equal(["--foo", "--restart-pid", "7"], result);
    }

    [Fact]
    public void ExtractWaitForProcessId_RemovesOptionAndReturnsPid()
    {
        var args = new List<string> { "--settings", "--restart-pid", "321", "--foo" };

        var processId = RestartArguments.ExtractWaitForProcessId(args);

        Assert.Equal(321, processId);
        Assert.Equal(["--settings", "--foo"], args);
    }

    [Fact]
    public void ExtractWaitForProcessId_WithoutOption_ReturnsNullAndKeepsArgs()
    {
        var args = new List<string> { "--settings", "--foo" };

        var processId = RestartArguments.ExtractWaitForProcessId(args);

        Assert.Null(processId);
        Assert.Equal(["--settings", "--foo"], args);
    }

    [Fact]
    public void ExtractWaitForProcessId_WithInvalidValue_RemovesOptionOnly()
    {
        var args = new List<string> { "--restart-pid", "not-a-pid" };

        var processId = RestartArguments.ExtractWaitForProcessId(args);

        Assert.Null(processId);
        Assert.Equal(["not-a-pid"], args);
    }
}
