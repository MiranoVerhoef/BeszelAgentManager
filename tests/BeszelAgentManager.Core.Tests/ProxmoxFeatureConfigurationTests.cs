using System.Text.Json;
using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class ProxmoxFeatureConfigurationTests
{
    [Theory]
    [InlineData("https://pve.example.test", "false", "Certificate checks: On")]
    [InlineData("pve.example.test:8006", "false", "Certificate checks: On")]
    [InlineData("https://pve.example.test", "true", "Certificate checks: Off")]
    [InlineData("https://pve.example.test", "", "Certificate checks: Off (agent default)")]
    [InlineData("https://pve.example.test", null, "Certificate checks: Off (agent default)")]
    [InlineData("http://pve.example.test", "false", "Certificate checks: Off (HTTP)")]
    public void CollapsedAdvancedSettingsStillExposeCertificateCheckConfiguration(string url, string? tls, string expected) =>
        Assert.Equal(expected, FeatureConfiguration.ProxmoxCertificateCheckSummary(url, tls));

    [Theory]
    [InlineData("user@pve!monitor=secret", "https://pve.example.test", "false", false)]
    [InlineData("user@pve!monitor=secret", "pve.example.test:8006", "false", false)]
    [InlineData("user@pve!monitor=secret", "https://pve.example.test", "true", true)]
    [InlineData("user@pve!monitor=secret", "https://pve.example.test", "", true)]
    [InlineData("user@pve!monitor=secret", "http://pve.example.test", "false", true)]
    [InlineData("", "http://pve.example.test", "true", false)]
    public void InsecureDefaultsAndPlainHttpNeedExplicitConsent(string token, string url, string tls, bool expected) =>
        Assert.Equal(expected, FeatureConfiguration.ProxmoxNeedsTlsConsent(token, url, tls));

    [Fact]
    public void GuideUsesCanonicalEnvironmentSettingsAndPreservesUnrelatedPendingValues()
    {
        var config = new AgentConfig { Key = "public", Token = "hub-token", LastAppliedFingerprint = "previous", AutoUpdateEnabled = false };
        config.EnvActiveNames.Add("LHM");
        config.ExtraFields["lhm"] = JsonSerializer.SerializeToElement("false");
        config.EnvCustom.Add(new() { Name = "SMART_INTERVAL", Value = "3h" });
        FeatureConfiguration.ConfigureProxmox(config, new("user@pve!monitor=secret", "https://pve.example.test:8006", "pve1", "false"));
        var environment = AgentEnvironmentBuilder.Build(JsonSerializer.SerializeToElement(config));
        Assert.Contains("PROXMOX_TOKEN=user@pve!monitor=secret", environment);
        Assert.Contains("PROXMOX_URL=https://pve.example.test:8006", environment);
        Assert.Contains("PROXMOX_NODE=pve1", environment);
        Assert.Contains("PROXMOX_INSECURE_TLS=false", environment);
        Assert.Contains("LHM=false", environment);
        Assert.Contains("SMART_INTERVAL=3h", environment);
        Assert.Equal("hub-token", config.Token);
        Assert.False(config.AutoUpdateEnabled);
        Assert.Equal("previous", config.LastAppliedFingerprint);
        Assert.DoesNotContain("secret", FeatureConfiguration.GetProxmoxSetup(config).ToString());
    }

    [Fact]
    public void ExistingCustomSetupLoadsUsingServicePrecedenceAndCanonicalizesOnlyProxmox()
    {
        var config = new AgentConfig();
        config.EnvCustom.AddRange([new() { Name = "PROXMOX_TOKEN", Value = "user@pve!monitor=secret" },
            new() { Name = "PROXMOX_NODE", Value = "custom-node" }, new() { Name = "NICS", Value = "Ethernet" }]);
        config.EnvActiveNames.Add("proxmox_node");
        config.ExtraFields["proxmox_node"] = JsonSerializer.SerializeToElement("active-node");
        var loaded = FeatureConfiguration.GetProxmoxSetup(config);
        Assert.Equal("active-node", loaded.Node);
        Assert.Equal("user@pve!monitor=secret", loaded.Token);
        Assert.Equal("", loaded.InsecureTls); // Existing upstream default is not silently overridden.
        FeatureConfiguration.ConfigureProxmox(config, loaded);
        Assert.Equal("NICS", Assert.Single(config.EnvCustom).Name);
        Assert.Single(config.EnvActiveNames, n => n == "PROXMOX_NODE");
        Assert.DoesNotContain("PROXMOX_INSECURE_TLS", config.EnvActiveNames);
        var fingerprint = config.ApplyFingerprint();
        FeatureConfiguration.ConfigureProxmox(config, loaded);
        Assert.Equal(fingerprint, config.ApplyFingerprint());
    }

    [Fact]
    public void InvalidInputCannotPartiallyReplaceSavedSetup()
    {
        var config = new AgentConfig();
        FeatureConfiguration.ConfigureProxmox(config, new("user@pve!monitor=original", "", "", "false"));
        var fingerprint = config.ApplyFingerprint();
        Assert.Throws<AgentConfigurationException>(() => FeatureConfiguration.ConfigureProxmox(config,
            new("user@pve!monitor=replacement", "file:///C:/Windows", "pve1", "true")));
        Assert.Equal(fingerprint, config.ApplyFingerprint());
        Assert.Equal("user@pve!monitor=original", FeatureConfiguration.GetProxmoxSetup(config).Token);
    }

    [Fact]
    public void ClearingTokenRemovesOnlyProxmoxSettingsWithoutMarkingApplied()
    {
        var config = new AgentConfig { Token = "hub-token", LastAppliedFingerprint = "old-applied" };
        FeatureConfiguration.ConfigureProxmox(config, new("user@pve!monitor=secret", "https://pve.example.test", "node1", "true"));
        config.EnvCustom.Add(new() { Name = "proxmox_token", Value = "stale-secret" });
        config.EnvActiveNames.Add("DOCKER_STOPPED_CONTAINERS");
        config.ExtraFields["docker_stopped_containers"] = JsonSerializer.SerializeToElement("true");
        FeatureConfiguration.ConfigureProxmox(config, new("", "ignored", "ignored", "true"));
        Assert.Equal("", FeatureConfiguration.GetProxmoxSetup(config).Token);
        Assert.DoesNotContain(config.EnvCustom, v => v.Name.StartsWith("proxmox_", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(config.EnvActiveNames, n => n.StartsWith("PROXMOX_", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(config.ExtraFields.Keys, n => n.StartsWith("proxmox_", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("DOCKER_STOPPED_CONTAINERS", config.EnvActiveNames);
        Assert.Equal("hub-token", config.Token);
        Assert.Equal("old-applied", config.LastAppliedFingerprint);
    }
}
