using System.Text.Json;
using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class FeatureConfigurationTests
{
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
}
