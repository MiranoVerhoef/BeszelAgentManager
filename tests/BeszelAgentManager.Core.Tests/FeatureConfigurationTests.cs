using System.Text.Json;
using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class FeatureConfigurationTests
{
    [Fact]
    public void SmartDiscoveryIsDefaultAndPreservesManualRaidSettings()
    {
        var config = new AgentConfig { Token = "token", LastAppliedFingerprint = "applied" };
        Assert.False(FeatureConfiguration.IsSmartDisabled(config));
        config.EnvActiveNames.AddRange(["SMART_DEVICES", "LHM"]);
        using var devices = JsonDocument.Parse("\"/dev/sda:areca,1\"");
        config.ExtraFields["smart_devices"] = devices.RootElement.Clone();
        config.EnvCustom.Add(new() { Name = "SMART_DEVICES_SEPARATOR", Value = ";" });
        config.EnvCustom.Add(new() { Name = "SMART_INTERVAL", Value = "3h" });
        config.EnvCustom.Add(new() { Name = "EXCLUDE_SMART", Value = "USB" });
        var fingerprint = config.ApplyFingerprint();
        Assert.True(FeatureConfiguration.HasManualSmartDevices(config));
        FeatureConfiguration.EnableSmartDiscovery(config);
        Assert.Equal(fingerprint, config.ApplyFingerprint());
        Assert.Equal("token", config.Token);
        Assert.Equal("applied", config.LastAppliedFingerprint);
        Assert.Equal(3, config.EnvCustom.Count);
    }

    [Fact]
    public void SmartEnableRemovesOnlyEmptyActiveOrCustomDevices()
    {
        var config = new AgentConfig { LastAppliedFingerprint = "before" };
        config.EnvActiveNames.AddRange(["smart_devices", "LHM"]);
        config.EnvCustom.Add(new() { Name = "SMART_DEVICES", Value = " " });
        config.EnvCustom.Add(new() { Name = "SMART_INTERVAL", Value = "1h" });
        Assert.True(FeatureConfiguration.IsSmartDisabled(config));
        var fingerprint = config.ApplyFingerprint();
        FeatureConfiguration.EnableSmartDiscovery(config);
        Assert.False(FeatureConfiguration.IsSmartDisabled(config));
        Assert.NotEqual(fingerprint, config.ApplyFingerprint());
        Assert.Equal("before", config.LastAppliedFingerprint);
        Assert.Equal(new[] { "LHM" }, config.EnvActiveNames);
        Assert.Equal("SMART_INTERVAL", Assert.Single(config.EnvCustom).Name);
        fingerprint = config.ApplyFingerprint();
        FeatureConfiguration.EnableSmartDiscovery(config);
        Assert.Equal(fingerprint, config.ApplyFingerprint());
    }

    [Fact]
    public void SmartStatusMatchesActivePrecedenceAndNullIsNotExplicitDisable()
    {
        var config = new AgentConfig();
        config.EnvActiveNames.Add("SMART_DEVICES");
        Assert.False(FeatureConfiguration.IsSmartDisabled(config));
        using var empty = JsonDocument.Parse("\"\"");
        config.ExtraFields["smart_devices"] = empty.RootElement.Clone();
        Assert.True(FeatureConfiguration.IsSmartDisabled(config));
        using var manual = JsonDocument.Parse("\"/dev/sda\"");
        config.ExtraFields["smart_devices"] = manual.RootElement.Clone();
        config.EnvCustom.Add(new() { Name = "SMART_DEVICES", Value = "" });
        Assert.False(FeatureConfiguration.IsSmartDisabled(config));
        Assert.True(FeatureConfiguration.HasManualSmartDevices(config));
        using var none = JsonDocument.Parse("null");
        config.ExtraFields["smart_devices"] = none.RootElement.Clone();
        config.EnvCustom.Clear();
        Assert.False(FeatureConfiguration.IsSmartDisabled(config));
        Assert.False(BeszelAgentManager.Core.AgentEnvironmentValue.ShouldInclude("SMART_DEVICES", "", JsonValueKind.Null));
    }

    [Fact]
    public void EnableAddsTrueAndPreservesUnrelatedSettings()
    {
        var config = new AgentConfig { Key = "key", Token = "token", LastAppliedFingerprint = "previous" };
        config.EnvActiveNames.Add("NVML");
        config.EnvCustom.Add(new() { Name = "SMART_INTERVAL", Value = "1h" });
        using var value = JsonDocument.Parse("\"true\"");
        config.ExtraFields["nvml"] = value.RootElement.Clone();
        FeatureConfiguration.EnableLhm(config);
        Assert.True(FeatureConfiguration.IsLhmEnabled(config));
        Assert.Equal("true", config.GetEnvironmentValue("lhm"));
        Assert.Equal("true", config.GetEnvironmentValue("nvml"));
        Assert.Contains("NVML", config.EnvActiveNames);
        Assert.Single(config.EnvCustom);
        Assert.Equal("1h", config.EnvCustom[0].Value);
        Assert.Equal("key", config.Key);
        Assert.Equal("token", config.Token);
        Assert.Equal("previous", config.LastAppliedFingerprint);
    }

    [Fact]
    public void EnableCanonicalizesOnlyLhmAndIsIdempotent()
    {
        var config = new AgentConfig();
        config.EnvActiveNames.AddRange(["lhm", "LHM", "SENSORS"]);
        config.EnvCustom.Add(new() { Name = "lHm", Value = "false" });
        FeatureConfiguration.EnableLhm(config);
        var fingerprint = config.ApplyFingerprint();
        FeatureConfiguration.EnableLhm(config);
        Assert.Equal(fingerprint, config.ApplyFingerprint());
        Assert.Single(config.EnvActiveNames, name => name == "LHM");
        Assert.Contains("SENSORS", config.EnvActiveNames);
        Assert.Empty(config.EnvCustom);
    }

    [Fact]
    public void CustomAndCanonicalEnabledStatesAreRecognized()
    {
        var config = new AgentConfig();
        Assert.False(FeatureConfiguration.IsLhmEnabled(config));
        config.EnvCustom.Add(new() { Name = "LHM", Value = "true" });
        Assert.True(FeatureConfiguration.IsLhmEnabled(config));
        config.EnvCustom[0].Value = "false";
        Assert.False(FeatureConfiguration.IsLhmEnabled(config));
    }

    [Theory]
    [InlineData("false", "true", false)]
    [InlineData("true", "false", true)]
    [InlineData("null", "true", true)]
    public void LhmReadoutUsesTheSamePrecedenceAsTheService(string active, string custom, bool expected)
    {
        var config = new AgentConfig();
        config.EnvActiveNames.Add("LHM");
        using var document = JsonDocument.Parse(active);
        config.ExtraFields["lhm"] = document.RootElement.Clone();
        config.EnvCustom.Add(new() { Name = "LHM", Value = custom });
        Assert.Equal(expected, FeatureConfiguration.IsLhmEnabled(config));
    }

    [Fact]
    public void FirstNonemptyCustomLhmEntryWinsWithoutChangingSettings()
    {
        var config = new AgentConfig();
        config.EnvCustom.AddRange([new() { Name = "LHM", Value = "" }, new() { Name = "LHM", Value = "false" }, new() { Name = "LHM", Value = "true" }]);
        var fingerprint = config.ApplyFingerprint();
        Assert.False(FeatureConfiguration.IsLhmEnabled(config));
        Assert.Equal(fingerprint, config.ApplyFingerprint());
    }
}
