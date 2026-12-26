using System.Text.Json;
using BeszelAgentManager.Core;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class PowerProfileTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Normal = ["KEY=public-key", "TOKEN=secret", "HUB_URL=https://hub.example", "LHM=true", "SMART_INTERVAL=1h", "SMART_DEVICES=/dev/sda:areca,1", "EXCLUDE_SMART=USB"];
    private static PowerProfileSettings Settings() => new()
    {
        Enabled = true, Battery = new() { ["SMART_INTERVAL"] = "4h", ["SKIP_GPU"] = "true" },
        PluggedIn = new() { ["SMART_INTERVAL"] = "30m", ["SKIP_GPU"] = "false" },
    };

    [Fact]
    public void DefaultsAreOffWithNoAutomaticOverrides()
    {
        var settings = PowerProfilePolicy.Normalize(new());
        Assert.False(settings.Enabled); Assert.Empty(settings.Battery); Assert.Empty(settings.PluggedIn);
        var baseline = PowerProfilePolicy.Collection(Normal);
        var plan = PowerProfilePolicy.Plan(Normal, baseline, baseline, settings, LaptopPowerSource.Battery, true);
        Assert.False(plan.NeedsApply); Assert.False(plan.Restart);
    }

    [Fact]
    public void BatteryAndPluggedInHaveIndependentValuesAndLeaveBaseUntouched()
    {
        var settings = Settings(); var baseline = PowerProfilePolicy.Collection(Normal);
        var battery = PowerProfilePolicy.Plan(Normal, baseline, baseline, settings, LaptopPowerSource.Battery, true);
        Assert.True(battery.NeedsApply); Assert.True(battery.Restart); Assert.False(battery.ExternalChange);
        Assert.Contains("SMART_INTERVAL=4h", battery.Environment);
        Assert.Contains("SKIP_GPU=true", battery.Environment);
        Assert.Contains("SMART_INTERVAL=1h", Normal);
        Assert.Contains("SMART_DEVICES=/dev/sda:areca,1", battery.Environment);
        Assert.Contains("EXCLUDE_SMART=USB", battery.Environment);
        Assert.Contains("TOKEN=secret", battery.Environment);
        var ac = PowerProfilePolicy.Plan(battery.Environment, baseline, PowerProfilePolicy.Collection(battery.Environment), settings, LaptopPowerSource.PluggedIn, true);
        Assert.Contains("SMART_INTERVAL=30m", ac.Environment); Assert.Contains("SKIP_GPU=false", ac.Environment);
    }

    [Fact]
    public void RemovingOverrideOrDisablingRestoresExactNormalValues()
    {
        var settings = Settings(); var baseline = PowerProfilePolicy.Collection(Normal);
        var battery = PowerProfilePolicy.Compose(Normal, baseline, settings, LaptopPowerSource.Battery);
        var written = PowerProfilePolicy.Collection(battery);
        settings.Battery.Clear();
        var inherited = PowerProfilePolicy.Plan(battery, baseline, written, settings, LaptopPowerSource.Battery, true);
        Assert.Equal(Normal.Order(StringComparer.OrdinalIgnoreCase), inherited.Environment);
        settings = Settings(); settings.Enabled = false;
        var restored = PowerProfilePolicy.Plan(battery, baseline, written, settings, LaptopPowerSource.Unknown, true);
        Assert.True(restored.Restart);
        Assert.Equal(Normal.Order(StringComparer.OrdinalIgnoreCase), restored.Environment);
    }

    [Fact]
    public void StoppedAgentGetsStagedValuesWithoutStartOrRestart()
    {
        var baseline = PowerProfilePolicy.Collection(Normal);
        var plan = PowerProfilePolicy.Plan(Normal, baseline, baseline, Settings(), LaptopPowerSource.Battery, false);
        Assert.True(plan.NeedsApply); Assert.False(plan.Restart);
    }

    [Fact]
    public void IdenticalEffectiveSettingsDoNotRestartEvenIfSourceChanges()
    {
        var settings = Settings(); settings.PluggedIn = new(settings.Battery);
        var baseline = PowerProfilePolicy.Collection(Normal);
        var actual = PowerProfilePolicy.Compose(Normal, baseline, settings, LaptopPowerSource.Battery);
        var plan = PowerProfilePolicy.Plan(actual, baseline, PowerProfilePolicy.Collection(actual), settings, LaptopPowerSource.PluggedIn, true);
        Assert.False(plan.NeedsApply); Assert.False(plan.Restart);
    }

    [Fact]
    public void UnknownPowerKeepsCurrentAppliedEnvironment()
    {
        var settings = Settings(); var baseline = PowerProfilePolicy.Collection(Normal);
        var actual = PowerProfilePolicy.Compose(Normal, baseline, settings, LaptopPowerSource.Battery);
        var plan = PowerProfilePolicy.Plan(actual, baseline, PowerProfilePolicy.Collection(actual), settings, LaptopPowerSource.Unknown, true);
        Assert.Equal(actual, plan.Environment); Assert.False(plan.NeedsApply); Assert.False(plan.Restart);
    }

    [Fact]
    public void ExternalChangesPauseInsteadOfOverwritingOrRecapturingBase()
    {
        var baseline = PowerProfilePolicy.Collection(Normal);
        var changed = Normal.Where(s => !s.StartsWith("LHM=")).Append("LHM=false").ToArray();
        var plan = PowerProfilePolicy.Plan(changed, baseline, baseline, Settings(), LaptopPowerSource.Battery, true);
        Assert.True(plan.ExternalChange); Assert.False(plan.NeedsApply); Assert.False(plan.Restart);
        Assert.Equal(changed, plan.Environment);
    }

    [Fact]
    public void NewNormalApplyCanUpdateBaselineWhileRetainingActiveOverrides()
    {
        var newer = Normal.Where(s => !s.StartsWith("LHM=")).Append("LHM=false").ToArray();
        var result = PowerProfilePolicy.Compose(newer, PowerProfilePolicy.Collection(newer), Settings(), LaptopPowerSource.Battery);
        Assert.Contains("LHM=false", result); Assert.Contains("SMART_INTERVAL=4h", result);
        var stored = PowerProfilePolicy.Collection(newer);
        Assert.DoesNotContain("KEY", stored.Keys); Assert.DoesNotContain("TOKEN", stored.Keys); Assert.DoesNotContain("HUB_URL", stored.Keys);
    }

    [Fact]
    public void DebounceRequiresThirtyStableSecondsAndResetsForFlappingAndUnknown()
    {
        var filter = new PowerSourceDebouncer();
        Assert.False(filter.IsStable(LaptopPowerSource.Battery, Now));
        Assert.False(filter.IsStable(LaptopPowerSource.Battery, Now.AddSeconds(29)));
        Assert.True(filter.IsStable(LaptopPowerSource.Battery, Now.AddSeconds(30)));
        Assert.False(filter.IsStable(LaptopPowerSource.PluggedIn, Now.AddSeconds(31)));
        Assert.False(filter.IsStable(LaptopPowerSource.Battery, Now.AddSeconds(32)));
        Assert.False(filter.IsStable(LaptopPowerSource.Unknown, Now.AddSeconds(90)));
        Assert.False(filter.IsStable(LaptopPowerSource.Battery, Now.AddSeconds(91)));
        Assert.True(filter.IsStable(LaptopPowerSource.Battery, Now.AddSeconds(121)));
        filter.Reset(); Assert.False(filter.IsStable(LaptopPowerSource.Battery, Now.AddHours(1)));
        Assert.False(filter.IsStable(LaptopPowerSource.Battery, Now));
    }

    [Theory]
    [InlineData("PATH")][InlineData("TEMP")][InlineData("KEY")][InlineData("TOKEN")][InlineData("HUB_URL")]
    [InlineData("LISTEN")][InlineData("CA_CERT_FILE")][InlineData("DATA_DIR")][InlineData("DISABLE_SSH")]
    public void ReservedConnectionsAndPathVariablesCannotBeProfileOverrides(string name) =>
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.Normalize(new() { Battery = new() { [name] = "value" } }));

    [Theory]
    [InlineData("LHM", "true\nPATH=C:\\evil")][InlineData("LHM", "True")][InlineData("NVML", "")]
    [InlineData("SMART_INTERVAL", "1s")][InlineData("SMART_INTERVAL", "-1h")][InlineData("SMART_INTERVAL", "0")]
    [InlineData("SMART_INTERVAL", "junk")][InlineData("SMART_INTERVAL", "999999999999999999999999999999h")]
    [InlineData("SENSORS_TIMEOUT", "garbage")][InlineData("LOG_LEVEL", "verbose")][InlineData("GPU_COLLECTOR", "cmd.exe")]
    public void InvalidValuesAreRejectedBeforeAnyServiceMutation(string name, string value) =>
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.Normalize(new() { PluggedIn = new() { [name] = value } }));

    [Theory]
    [InlineData("SMART_INTERVAL", "4h")][InlineData("SMART_INTERVAL", "1h30m")][InlineData("SMART_INTERVAL", "720h")]
    [InlineData("DOCKER_TIMEOUT", "2100ms")][InlineData("DISK_USAGE_CACHE", "0")][InlineData("SENSORS_TIMEOUT", "0.5s")]
    [InlineData("SMART_DEVICES", "")][InlineData("NICS", "")][InlineData("GPU_COLLECTOR", "nvml,nvtop")]
    public void SupportedValuesAndExplicitCollectorDisablesArePreserved(string name, string value)
    {
        var settings = PowerProfilePolicy.Normalize(new() { Battery = new() { [name.ToLowerInvariant()] = value } });
        Assert.Equal(value, settings.Battery[name]);
    }

    [Fact]
    public void RejectsDuplicateNamesOversizedProfilesAndCommandShapedJson()
    {
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.Normalize(new() { Battery = new() { ["lhm"] = "true", ["LHM"] = "false" } }));
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.Normalize(new() { Battery = PowerProfilePolicy.Names.Take(13).ToDictionary(n => n, _ => "x") }));
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.Normalize(new() { Battery = new() { ["SENSORS"] = new('x', 257) } }));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PowerProfileSettings>("{\"enabled\":true,\"command\":\"cmd.exe\"}"));
    }

    [Theory]
    [InlineData("PATH=C:\\evil")][InlineData("SYSTEM_NAME=x\nPATH=C:\\evil")][InlineData("SMART_INTERVAL=4h\r\nTEMP=C:\\evil")]
    public void UnsafeAppliedEnvironmentIsNotRewritten(string entry) =>
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.ValidateAppliedEnvironment([entry]));

    [Fact]
    public void ProtectedStateRoundtripRetainsProfileSettings()
    {
        var original = PowerProfilePolicy.Normalize(Settings());
        var result = PowerProfilePolicy.Normalize(JsonSerializer.Deserialize<PowerProfileSettings>(JsonSerializer.Serialize(original))!);
        Assert.True(result.Enabled); Assert.Equal(original.Battery, result.Battery); Assert.Equal(original.PluggedIn, result.PluggedIn);
    }

    [Fact]
    public void LargeEscapedUnicodePayloadIsRejectedBeforePipeRequest()
    {
        var values = new Dictionary<string, string> { ["SENSORS"] = new('温', 256), ["NICS"] = new('网', 256), ["PRIMARY_SENSOR"] = new('温', 256) };
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.Normalize(new() { Battery = values, PluggedIn = values }));
    }

    [Fact]
    public void EmptyNssmMultiStringTerminatorsAreNotUnsafeVariables()
    {
        string[] registry = [.. Normal, "SMART_DEVICES=", "", ""];
        var normalized = PowerProfilePolicy.NormalizeAppliedEnvironment(registry);
        Assert.DoesNotContain("", normalized);
        Assert.Contains("SMART_DEVICES=", normalized);
        var baseline = PowerProfilePolicy.Collection(normalized);
        var plan = PowerProfilePolicy.Plan(registry, baseline, baseline, Settings(), LaptopPowerSource.Battery, true);
        Assert.True(plan.NeedsApply);
        Assert.DoesNotContain("", plan.Environment);
        Assert.Contains("SMART_DEVICES=", plan.Environment);
        Assert.Contains("TOKEN=secret", plan.Environment);
    }

    [Theory]
    [InlineData(" ")][InlineData("\0")][InlineData("not-a-variable")][InlineData("PATH=C:\\evil")]
    [InlineData("LHM=false\nPATH=C:\\evil")][InlineData("LHM=false\r")]
    public void TerminatorNormalizationDoesNotAllowMalformedOrInjectedEntries(string value) =>
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.NormalizeAppliedEnvironment(["", value, ""]));

    [Fact]
    public void InternalTerminatorsDoNotActivateLaterVariables()
    {
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.NormalizeAppliedEnvironment(["LHM=false", "", "LHM=true"]));
        Assert.Empty(PowerProfilePolicy.NormalizeAppliedEnvironment(["", ""]));
        Assert.Throws<InvalidDataException>(() => PowerProfilePolicy.NormalizeAppliedEnvironment([null!]));
    }
}
