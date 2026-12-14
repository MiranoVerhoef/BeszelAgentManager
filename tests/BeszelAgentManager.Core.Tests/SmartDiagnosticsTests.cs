using System.Text.Json;
using BeszelAgentManager.Core;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public sealed class SmartDiagnosticsTests
{
    // Synthetic representative smartctl JSON, not proof of hardware compatibility.
    [Fact]
    public void ScanDeduplicatesStandardTargetsAndLeavesRaidUnverified()
    {
        var report = SmartDiagnostics.ParseScan("""
            {"devices":[{"name":"/dev/sda","type":"sat"},{"name":"/dev/sda","type":"sat"},
            {"name":"/dev/nvme0","type":"nvme"},{"name":"/dev/sdb","type":"areca,1"},
            {"name":"/dev/csmi0,0","type":"ata"}]}
            """, 0);
        Assert.Equal(4, report.Devices.Count);
        Assert.True(SmartDiagnostics.CanRead(report.Devices[0]));
        Assert.True(SmartDiagnostics.CanRead(report.Devices[1]));
        Assert.All(report.Devices.Skip(2), d => Assert.Equal("Unverified", d.State));
    }

    [Theory]
    [InlineData("/dev/sda", "sat")]
    [InlineData("/dev/pd0", "ata")]
    [InlineData("/dev/nvme0", "nvme")]
    [InlineData("/dev/sdz", "scsi")]
    public void ReadCommandsAreFixedAndNeverChangeDriveSettings(string name, string type)
    {
        Assert.Equal(new[] { "--all", "--json", "--nocheck=standby,3", "--device", type, name },
            SmartDiagnostics.ReadArguments(new() { Name = name, Type = type }));
    }

    [Theory]
    [InlineData("/dev/sda\n--set=foo", "ata")]
    [InlineData("/dev/sd\na", "ata")]
    [InlineData("--test=long", "ata")]
    [InlineData("C:\\file", "ata")]
    [InlineData("\\\\server\\disk", "ata")]
    [InlineData("/dev/sda", "ata --test=long")]
    [InlineData("/dev/sda", "aacraid,0,0,0")]
    [InlineData("/dev/sda", "megaraid,0")]
    [InlineData("/dev/../sda", "ata")]
    public void UntrustedScanValuesCannotBecomeArguments(string name, string type)
    {
        var json = JsonSerializer.Serialize(new { devices = new[] { new { name, type } } });
        var device = Assert.Single(SmartDiagnostics.ParseScan(json, 0).Devices);
        Assert.Equal("Unverified", device.State);
        Assert.Throws<ArgumentException>(() => SmartDiagnostics.ReadArguments(device));
    }

    [Fact]
    public void BrokerAcceptsNoCallerArguments()
    {
        Assert.True(SmartDiagnostics.AcceptsRequest(new() { Action = "smart.diagnose" }));
        Assert.False(SmartDiagnostics.AcceptsRequest(new() { Action = "smart.diagnose", Arguments = new() { ["device"] = "/dev/sda" } }));
        Assert.False(SmartDiagnostics.AcceptsRequest(new() { Action = "smart.run" }));
    }

    [Theory]
    [InlineData("{\"smart_status\":{\"passed\":true}}", 0, "Passed")]
    [InlineData("{\"nvme_smart_health_information_log\":{\"critical_warning\":0},\"smart_status\":{\"passed\":true}}", 0, "Passed")]
    [InlineData("{\"smart_status\":{\"passed\":false}}", 8, "Health warning")]
    [InlineData("{\"smart_status\":{\"passed\":true}}", 64, "Recorded errors")]
    [InlineData("{\"smart_status\":{\"passed\":true}}", 2, "Unavailable")]
    [InlineData("{\"smart_support\":{\"available\":false}}", 0, "Unavailable")]
    [InlineData("{}", 0, "Unavailable")]
    [InlineData("{\"smartctl\":[]}", 3, "Unavailable")]
    [InlineData("{\"smart_status\":{\"passed\":\"yes\"}}", 0, "Unavailable")]
    [InlineData("{\"power_mode\":\"STANDBY\"}", 3, "Sleeping")]
    [InlineData("{\"power_mode\":{\"ata_value\":0,\"name\":\"STANDBY\"}}", 3, "Sleeping")]
    [InlineData("{\"power_mode\":{\"name\":\"SLEEP\"}}", 3, "Sleeping")]
    [InlineData("{\"smartctl\":{\"messages\":[{\"string\":\"Device is in SLEEP mode, exit(3)\"}]}}", 3, "Sleeping")]
    [InlineData("{\"vendor\":\"QEMU\",\"product\":\"HARDDISK\",\"smart_status\":{\"passed\":true}}", 0, "Virtual disk")]
    public void ResultDoesNotConfuseWarningsMissingDataOrSleepWithHealthy(string json, int exitCode, string expected)
    {
        var device = new SmartDeviceDiagnostic();
        SmartDiagnostics.ReadResult(device, json, exitCode);
        Assert.Equal(expected, device.State);
    }

    [Fact]
    public void NegativeLegacyMetadataDoesNotDiscardValidHealth()
    {
        var device = new SmartDeviceDiagnostic();
        SmartDiagnostics.ReadResult(device, """
            {"model_name":"TOSHIBA legacy ATA","smart_status":{"passed":true},
             "ata_device_statistics":{"pages":[{"table":[{"name":"Power-on Hours","value":-1}]}]}}
            """, 0);
        Assert.Equal("Passed", device.State);
        Assert.DoesNotContain("hours", device.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{", 0)]
    [InlineData("[]", 0)]
    [InlineData("{}", 0)]
    [InlineData("{\"smartctl\":{\"exit_status\":\"bad\"}}", 0)]
    [InlineData("{\"devices\":[]}", 2)]
    public void InvalidScanIsNotSuccessful(string json, int exitCode) =>
        Assert.ThrowsAny<Exception>(() => SmartDiagnostics.ParseScan(json, exitCode));

    [Fact]
    public void ScanIsBoundedAndReportsEmptyOrTruncated()
    {
        Assert.Contains("No SMART devices", SmartDiagnostics.ParseScan("{\"devices\":[]}", 0).Message);
        var json = JsonSerializer.Serialize(new { devices = Enumerable.Range(0, 100).Select(i => new { name = $"/dev/pd{i}", type = "ata" }) });
        var report = SmartDiagnostics.ParseScan(json, 0);
        Assert.Equal(16, report.Devices.Count);
        Assert.True(report.Truncated);
        Assert.Throws<InvalidDataException>(() => SmartDiagnostics.ParseScan(new string(' ', SmartDiagnostics.MaximumJsonCharacters + 1), 0));
    }

    [Fact]
    public void MissingListWithToolMetadataIsNotClaimedHealthyOrNoPhysicalDrives()
    {
        var report = SmartDiagnostics.ParseScan("{\"smartctl\":{\"exit_status\":0,\"version\":[7,5]}}", 0);
        Assert.Empty(report.Devices);
        Assert.Contains("No drive health is available", report.Message);
    }
}
