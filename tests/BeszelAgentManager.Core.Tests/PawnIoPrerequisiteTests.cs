using BeszelAgentManager.Core;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class PawnIoPrerequisiteTests
{
    [Theory]
    [InlineData("LHM=true", true)]
    [InlineData("lhm=true", true)]
    [InlineData("LHM= true ", true)]
    [InlineData("LHM=false", false)]
    [InlineData("LHM=", false)]
    [InlineData("LHM=True", false)]
    [InlineData("SENSORS=Core (Tctl/Tdie)", false)]
    [InlineData("NVML=true", false)]
    [InlineData("SMART_DEVICES=/dev/sda", false)]
    public void OnlyEnabledLhmRequiresDriver(string value, bool required) =>
        Assert.Equal(required, PawnIoPrerequisite.IsRequired([value]));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("invalid", false)]
    [InlineData("1.9.9.9", false)]
    [InlineData("2.0", true)]
    [InlineData("2.0.0.0", true)]
    [InlineData("2.0.1", true)]
    [InlineData("3.0.0", true)]
    public void MissingMalformedOrOldVersionsAreRejected(string? version, bool supported) =>
        Assert.Equal(supported, PawnIoPrerequisite.IsSupportedVersion(version));

    [Fact]
    public void UnrelatedMetricsAndDisabledLhmRemainAvailable()
    {
        Assert.False(PawnIoPrerequisite.IsRequired([]));
        Assert.False(PawnIoPrerequisite.IsRequired(["TOKEN=example", "LHM=false", "NVML=true"]));
        Assert.True(PawnIoPrerequisite.IsRequired(["NVML=true", "LHM=true"]));
    }

    [Fact]
    public void EitherRegistryViewCanSatisfyPrerequisite()
    {
        Assert.True(PawnIoPrerequisite.IsInstalled(() => null, () => "2.0.1"));
        Assert.True(PawnIoPrerequisite.IsInstalled(() => "2.0.1", () => throw new Exception("Should not read again")));
        Assert.False(PawnIoPrerequisite.IsInstalled(() => "1.9", () => "invalid"));
    }

    [Fact]
    public void UnreadableRegistrationIsNotAssumedInstalled()
    {
        Assert.False(PawnIoPrerequisite.IsInstalled(() => throw new UnauthorizedAccessException(), () => null));
        Assert.False(PawnIoPrerequisite.IsInstalled(() => throw new IOException(), () => throw new System.Security.SecurityException()));
        Assert.True(PawnIoPrerequisite.IsInstalled(() => throw new UnauthorizedAccessException(), () => "2.0.1"));
    }
}
