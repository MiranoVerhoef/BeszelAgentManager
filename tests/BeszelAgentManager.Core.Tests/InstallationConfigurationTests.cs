using System.Text.Json;
using Xunit;
using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;

namespace BeszelAgentManager.Core.Tests;

public class InstallationConfigurationTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CachedBareFallbackIsOnlyUsedWhenEnabled(bool enabled, bool expected)
    {
        using var config = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            key = "ssh-ed25519 example", token = "example", hub_url = "https://hub.example.test",
            hub_url_ip_fallback = "192.0.2.10:8090", hub_url_ip_fallback_enabled = enabled,
            env_active_names = Array.Empty<string>(), env_custom = Array.Empty<object>(), listen = 45876,
        }));
        Assert.Equal(expected, PrivilegedConfigurationValidator.Validate(config.RootElement).Success);
    }

    [Theory]
    [InlineData("\"bad\\nvalue\"")]
    [InlineData("\"bad\\rvalue\"")]
    [InlineData("\"bad\\u0000value\"")]
    [InlineData("42")]
    public void DisabledFallbackStillRejectsUnsafeTextAndTypes(string value)
    {
        using var config = JsonDocument.Parse($$"""{"hub_url_ip_fallback_enabled":false,"hub_url_ip_fallback":{{value}}} """);
        Assert.False(PrivilegedConfigurationValidator.Validate(config.RootElement).Success);
    }

    [Fact]
    public void LegacyNumericStringPortDoesNotDiscardOtherSettings()
    {
        var config = JsonSerializer.Deserialize<AgentConfig>("""{"listen":"45876","key":"public","token":"secret","hub_url":"https://hub.example.test","lhm":true} """)!;
        Assert.Equal(45876, config.Listen);
        Assert.Equal("public", config.Key);
        Assert.Equal("secret", config.Token);
        Assert.True(config.ExtraFields["lhm"].GetBoolean());
        using var saved = JsonDocument.Parse(JsonSerializer.Serialize(config));
        Assert.Equal(JsonValueKind.Number, saved.RootElement.GetProperty("listen").ValueKind);
    }

    [Fact]
    public void UnknownVariableNameIsNotEchoedIntoError()
    {
        using var config = JsonDocument.Parse("""{"env_active_names":["private-sensitive-name"]} """);
        var result = PrivilegedConfigurationValidator.Validate(config.RootElement);
        Assert.False(result.Success);
        Assert.Contains("env_active_names[0]", result.Message);
        Assert.DoesNotContain("private-sensitive-name", result.Message);
    }
}
