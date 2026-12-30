using System.Text.Json;
using Xunit;
using BeszelAgentManager.Core;

namespace BeszelAgentManager.Core.Tests;

public class DiagnosticRedactorTests
{
    [Fact]
    public void MasksNestedStringsAndUnknownSecretsButPreservesTypesAndKnownNames()
    {
        using var root = JsonDocument.Parse("""{"token":"secret","hub_url_ip_fallback_enabled":false,"listen":45876,"env_active_names":["LHM","private"],"env_custom":[{"name":"ALL_PROXY","value":"password"}],"future":{"credential":"hidden"}} """);
        var text = DiagnosticRedactor.Configuration(root.RootElement);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("password", text);
        Assert.DoesNotContain("hidden", text);
        Assert.DoesNotContain("private", text);
        Assert.Contains("ALL_PROXY", text);
        Assert.Contains("LHM", text);
        using var result = JsonDocument.Parse(text);
        Assert.False(result.RootElement.GetProperty("hub_url_ip_fallback_enabled").GetBoolean());
        Assert.Equal(45876, result.RootElement.GetProperty("listen").GetInt32());
    }

    [Theory]
    [InlineData("nssm --token \"a long password\" --port 123")]
    [InlineData("TOKEN=abc def")]
    [InlineData("url https://user:pass@hub.test/?token=abc")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----")]
    public void RemovesCredentialBearingText(string input)
    {
        var result = DiagnosticRedactor.Text(input);
        Assert.DoesNotContain("password", result);
        Assert.DoesNotContain("abc", result);
        Assert.DoesNotContain("user:pass", result);
        Assert.DoesNotContain("PRIVATE KEY", result);
    }

    [Fact]
    public void AlsoRedactsConfiguredSecretsWithoutLabels()
    {
        Assert.Equal("failure [redacted]", DiagnosticRedactor.Text("failure unlabeled-secret", ["unlabeled-secret"]));
    }

    [Fact]
    public void InvalidNonStringCredentialsAreNotExported()
    {
        using var root = JsonDocument.Parse("""{"token":123456789,"key":{"private":"sensitive"},"env_custom":[{"name":"LHM","value":987654321}]} """);
        var result = DiagnosticRedactor.Configuration(root.RootElement);
        Assert.DoesNotContain("123456789", result);
        Assert.DoesNotContain("987654321", result);
        Assert.DoesNotContain("sensitive", result);
    }
}
