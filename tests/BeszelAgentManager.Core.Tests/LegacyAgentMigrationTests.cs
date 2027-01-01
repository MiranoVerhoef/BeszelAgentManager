using BeszelAgentManager.Core;
using Xunit;
using BeszelAgentManager.WinUI.Services;
using System.Text.Json;

namespace BeszelAgentManager.Core.Tests;

public class LegacyAgentMigrationTests
{
    private static LegacyAgentSnapshot Snapshot(params string[] values) => new(true, @"C:\WinGet\beszel-agent.exe", "LocalSystem", values, true);

    [Fact]
    public void ReadsInlineCredentialsAndMapsPort()
    {
        var result = LegacyAgentMigration.Inspect(Snapshot("KEY=public", "TOKEN=secret", "HUB_URL=https://hub.example.test", "PORT=45876", "LHM=true", ""));
        Assert.True(result.Supported);
        Assert.Equal("45876", result.Values["LISTEN"]);
        Assert.False(result.Values.ContainsKey("PATH"));
        Assert.DoesNotContain("secret", result.Message);
    }

    [Theory]
    [InlineData("DATA_DIR=C:\\data")]
    [InlineData("TOKEN_FILE=C:\\token")]
    [InlineData("KEY_FILE=C:\\key")]
    [InlineData("KEY=x\nPATH=y")]
    [InlineData("PATH=C:\\foreign")]
    public void RequiresManualMigrationForCustomIdentityAndUnsafeEntries(string value) => Assert.False(LegacyAgentMigration.Inspect(Snapshot(value)).Supported);

    [Fact]
    public void DetectsOrphanedServiceWithoutRunningItsMissingApplication() => Assert.True(LegacyAgentMigration.Inspect(Snapshot()).Supported);

    [Theory]
    [InlineData("beszel-agent.exe")]
    [InlineData(@"\\server\share\beszel-agent.exe")]
    [InlineData(@"C:\tools\other.exe")]
    [InlineData(@"C:\tools\beszel-agent.exe --run")]
    public void RejectsUnknownOrRemoteApplication(string path) => Assert.False(LegacyAgentMigration.IsAgentApplication(path));

    [Fact]
    public void CustomAccountIsNotAutomaticallyMigrated() => Assert.False(LegacyAgentMigration.Inspect(Snapshot() with { Account = "custom-user" }).Supported);

    [Fact]
    public void CustomArgumentsOrMalformedRegistryEnvironmentNeedManualReview()
    {
        Assert.False(LegacyAgentMigration.Inspect(Snapshot() with { Arguments = "--key-file=private" }).Supported);
        Assert.False(LegacyAgentMigration.Inspect(Snapshot() with { InvalidEnvironmentType = true }).Supported);
    }

    [Fact]
    public void RemovalNeverAcceptsCallerSelectedServiceOrPaths()
    {
        Assert.True(LegacyAgentMigration.AcceptsRemoval(new() { Action = "migration.removeOriginalService" }));
        Assert.False(LegacyAgentMigration.AcceptsRemoval(new() { Action = "migration.removeOriginalService", Arguments = new() { ["service"] = "other" } }));
    }

    [Fact]
    public void ImportPreservesExistingFieldsAndOnlyFillsMissingValues()
    {
        var config = new AgentConfig { Key = "already-entered", HubUrl = "https://current.example.test", Listen = 1234,
            ExtraFields = new() { ["lhm"] = JsonSerializer.SerializeToElement(false) } };
        var imported = LegacyAgentMigration.Inspect(Snapshot("KEY=original", "TOKEN=imported", "HUB_URL=https://old.example.test", "PORT=45876", "LHM=true", "SKIP_GPU=true"));
        LegacyAgentMigrationService.ImportMissing(config, imported);
        Assert.Equal("already-entered", config.Key);
        Assert.Equal("imported", config.Token);
        Assert.Equal("https://current.example.test", config.HubUrl);
        Assert.Equal(1234, config.Listen);
        Assert.False(config.ExtraFields["lhm"].GetBoolean());
        Assert.Contains("SKIP_GPU", config.EnvActiveNames);
        Assert.Equal("true", config.ExtraFields["skip_gpu"].GetString());
    }

    [Fact]
    public void UnsafeImportCannotModifyConfiguration()
    {
        var config = new AgentConfig { Key = "preserved" };
        Assert.Throws<InvalidOperationException>(() => LegacyAgentMigrationService.ImportMissing(config,
            LegacyAgentMigration.Inspect(Snapshot("TOKEN_FILE=C:\\secret"))));
        Assert.Equal("preserved", config.Key);
        Assert.Empty(config.Token);
    }
}
