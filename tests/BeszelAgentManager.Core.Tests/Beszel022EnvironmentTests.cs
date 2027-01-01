using System.Text.Json;
using BeszelAgentManager.Core;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class Beszel022EnvironmentTests
{
    public static TheoryData<string, string> Variables => new()
    {
        { "DOCKER_STOPPED_CONTAINERS", "false" },
        { "PROXMOX_TOKEN", "beszel@pve!monitor=dummy-secret=extra" },
        { "PROXMOX_URL", "https://pve.example.test:8006" },
        { "PROXMOX_NODE", "pve-node-1" },
        { "PROXMOX_INSECURE_TLS", "false" },
    };

    private static JsonElement Config(string name, object value, bool custom) => JsonSerializer.SerializeToElement(custom
        ? new Dictionary<string, object> { ["env_custom"] = new[] { new { name, value } } }
        : new Dictionary<string, object> { ["env_active_names"] = new[] { name }, [name.ToLowerInvariant()] = value });

    [Theory]
    [MemberData(nameof(Variables))]
    public void MappedAndCustomEntriesReachTheSharedServiceBuilder(string name, string value)
    {
        foreach (var custom in new[] { false, true })
        {
            var config = Config(name, value, custom);
            Assert.True(PrivilegedConfigurationValidator.Validate(config).Success);
            Assert.Equal(new[] { $"{name}={value}" }, AgentEnvironmentBuilder.Build(config));
        }
    }

    [Theory]
    [MemberData(nameof(Variables))]
    public void UnsetEntriesNeverInjectAgentDefaultsOrEnableMonitoring(string name, string _)
    {
        Assert.Empty(AgentEnvironmentBuilder.Build(Config(name, "", false)));
        Assert.Empty(AgentEnvironmentBuilder.Build(Config(name, "", true)));
        Assert.Empty(AgentEnvironmentBuilder.Build(JsonSerializer.SerializeToElement(new Dictionary<string, object> { [name.ToLowerInvariant()] = "not-active" })));
    }

    [Theory]
    [MemberData(nameof(Variables))]
    public void NewFieldsCannotCarryEnvironmentEntryInjection(string name, string value)
    {
        foreach (var control in new[] { "\r", "\n", "\0" })
        foreach (var custom in new[] { false, true })
        {
            var config = Config(name, value + control + "PATH=invalid", custom);
            Assert.False(PrivilegedConfigurationValidator.Validate(config).Success);
            Assert.Throws<AgentConfigurationException>(() => AgentEnvironmentBuilder.Build(config));
        }
    }

    [Theory]
    [InlineData("DOCKER_STOPPED_CONTAINERS")]
    [InlineData("PROXMOX_INSECURE_TLS")]
    public void NativeBooleansRemainLiteral(string name)
    {
        Assert.Equal(new[] { $"{name}=false" }, AgentEnvironmentBuilder.Build(Config(name, false, false)));
        Assert.Equal(new[] { $"{name}=true" }, AgentEnvironmentBuilder.Build(Config(name, true, true)));
        Assert.False(PrivilegedConfigurationValidator.Validate(Config(name, "yes", false)).Success);
    }

    [Theory]
    [InlineData("https://pve.example.test:8006", true)]
    [InlineData("pve.example.test:8006", true)]
    [InlineData("https://[2001:db8::1]:8006/api2/json", true)]
    [InlineData("http://pve.example.test:8006", true)]
    [InlineData("https://user:password@pve.example.test:8006", false)]
    [InlineData("https://pve.example.test/?token=hidden", false)]
    [InlineData("https://pve.example.test/#hidden", false)]
    [InlineData("file:///C:/Windows", false)]
    [InlineData("ws://pve.example.test", false)]
    [InlineData("https:///", false)]
    public void ProxmoxUrlIsAnApiAddressNotAFileOrCredentialContainer(string value, bool expected) =>
        Assert.Equal(expected, PrivilegedConfigurationValidator.Validate(Config("PROXMOX_URL", value, false)).Success);

    [Theory]
    [InlineData("beszel@pve!monitor=private-api-secret", true)]
    [InlineData("PVEAPIToken=beszel@pve!monitor=private-api-secret", true)]
    [InlineData("beszel@pve!monitor=private-api-secret=extra", true)]
    [InlineData("private-api-secret", false)]
    [InlineData("beszel@pve!1bad=private-api-secret", false)]
    [InlineData("beszel@pve!monitor=private api secret", false)]
    public void TokenValidationMatchesUpstreamFormatWithoutEchoingTheSecret(string value, bool expected)
    {
        var result = PrivilegedConfigurationValidator.Validate(Config("PROXMOX_TOKEN", value, true));
        Assert.Equal(expected, result.Success);
        Assert.DoesNotContain("private-api-secret", result.Message);
        Assert.DoesNotContain("private api secret", result.Message);
    }

    [Theory]
    [InlineData("pve-node-1", true)]
    [InlineData("pve.example.test", true)]
    [InlineData("../node", false)]
    [InlineData("node/path", false)]
    [InlineData("node name", false)]
    public void NodeNamesCannotBecomeApiPaths(string value, bool expected) =>
        Assert.Equal(expected, PrivilegedConfigurationValidator.Validate(Config("PROXMOX_NODE", value, false)).Success);

    [Fact]
    public void TokenStaysSecretInConfigurationAndLogExports()
    {
        const string token = "beszel@pve!monitor=private-api-secret";
        var config = Config("PROXMOX_TOKEN", token, false);
        Assert.True(AgentEnvironmentValue.IsSensitive("proxmox_token"));
        Assert.DoesNotContain(token, DiagnosticRedactor.Configuration(config));
        Assert.DoesNotContain(token, DiagnosticRedactor.Configuration(Config("PROXMOX_TOKEN", token, true)));
        foreach (var text in new[] { "PROXMOX_TOKEN=" + token, "PVEAPIToken=" + token })
            Assert.DoesNotContain(token, DiagnosticRedactor.Text(text));
        foreach (var name in new[] { "PROXMOX_TOKEN", "PROXMOX_URL", "PROXMOX_NODE", "PROXMOX_INSECURE_TLS" })
            Assert.False(PowerProfilePolicy.IsAllowed(name));
    }

    [Fact]
    public void ActiveValuesStillWinAndExplicitSmartDisableSurvives()
    {
        using var config = JsonDocument.Parse("""
            {"key":"public","token":"hub-secret","listen":45876,
             "env_active_names":["PROXMOX_NODE","SMART_DEVICES"],"proxmox_node":"active-node","smart_devices":"",
             "env_custom":[{"name":"PROXMOX_NODE","value":"custom-node"},{"name":"SMART_DEVICES","value":"/dev/sda"}]}
            """);
        var environment = AgentEnvironmentBuilder.Build(config.RootElement);
        Assert.Contains("PROXMOX_NODE=active-node", environment);
        Assert.Contains("SMART_DEVICES=", environment);
        Assert.Contains("TOKEN=hub-secret", environment);
        Assert.DoesNotContain("PROXMOX_NODE=custom-node", environment);
        Assert.DoesNotContain("SMART_DEVICES=/dev/sda", environment);
    }

    [Theory]
    [InlineData("PATH")][InlineData("TEMP")][InlineData("DATA_DIR")][InlineData("KEY_FILE")]
    public void ConsolidatedBuilderDoesNotExpandPrivilegedProcessAccess(string name) =>
        Assert.Throws<AgentConfigurationException>(() => AgentEnvironmentBuilder.Build(Config(name, "not-allowed", true)));
}
