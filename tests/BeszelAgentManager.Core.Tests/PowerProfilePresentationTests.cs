using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class PowerProfilePresentationTests
{
    [Theory]
    [InlineData("LHM", "true", "Yes")][InlineData("LHM", "false", "No")]
    [InlineData("NVML", "true", "Yes")][InlineData("DOCKER_IMAGE_CHECK", "false", "No")]
    [InlineData("SKIP_GPU", "true", "No")][InlineData("SKIP_GPU", "false", "Yes")]
    [InlineData("SKIP_WIFI", "true", "No")][InlineData("SKIP_WIFI", "false", "Yes")]
    public void PositiveFeatureLabelsRoundtripRawSkipAndEnableFlags(string name, string raw, string choice)
    {
        Assert.True(PowerProfilePresentation.IsBoolean(name));
        Assert.Equal(choice, PowerProfilePresentation.BooleanChoice(name, raw));
        Assert.Equal(raw, PowerProfilePresentation.BooleanValue(name, choice));
        Assert.Equal(PowerProfilePresentation.Normal, PowerProfilePresentation.BooleanChoice(name, null));
        Assert.Null(PowerProfilePresentation.BooleanValue(name, PowerProfilePresentation.Normal));
    }

    [Fact]
    public void AddingOneSwitchCreatesAnEditableBatteryAndPluggedPair()
    {
        var settings = new PowerProfileSettings();
        PowerProfilePresentation.AddSuggestions(settings, "LHM");
        PowerProfilePresentation.AddSuggestions(settings, "SKIP_GPU");
        Assert.Equal("false", settings.Battery["LHM"]); Assert.Equal("true", settings.PluggedIn["LHM"]);
        Assert.Equal("true", settings.Battery["SKIP_GPU"]); Assert.Equal("false", settings.PluggedIn["SKIP_GPU"]);
        Assert.False(settings.Enabled);
        PowerProfilePolicy.Normalize(settings);
    }

    [Fact]
    public void SuggestionsDoNotReplaceExistingIndependentChoices()
    {
        var settings = new PowerProfileSettings { Battery = new() { ["LHM"] = "true" }, PluggedIn = new() { ["LHM"] = "false" } };
        PowerProfilePresentation.AddSuggestions(settings, "LHM");
        Assert.Equal("true", settings.Battery["LHM"]); Assert.Equal("false", settings.PluggedIn["LHM"]);
    }

    [Fact]
    public void ExistingRowsAreExcludedFromTheSharedPicker()
    {
        Assert.DoesNotContain("LHM", PowerProfilePresentation.Available(["lhm", "SMART_INTERVAL"]));
        Assert.DoesNotContain("SMART_INTERVAL", PowerProfilePresentation.Available(["lhm", "SMART_INTERVAL"]));
        Assert.Contains("SKIP_GPU", PowerProfilePresentation.Available(["lhm"]));
    }

    [Fact]
    public void DurationSuggestionsArePairedButCustomFieldsDoNotGainInventedValues()
    {
        var settings = new PowerProfileSettings();
        PowerProfilePresentation.AddSuggestions(settings, "SMART_INTERVAL");
        PowerProfilePresentation.AddSuggestions(settings, "SMART_DEVICES");
        Assert.Equal("4h", settings.Battery["SMART_INTERVAL"]); Assert.Equal("1h", settings.PluggedIn["SMART_INTERVAL"]);
        Assert.DoesNotContain("SMART_DEVICES", settings.Battery.Keys);
        Assert.DoesNotContain("SMART_DEVICES", settings.PluggedIn.Keys);
    }

    [Fact]
    public void SuggestedValuesRespectEachProfilesIndependentLimit()
    {
        var full = PowerProfilePolicy.Names.Where(n => n != "SMART_INTERVAL").Take(12).ToDictionary(n => n, _ => "existing");
        var settings = new PowerProfileSettings { Battery = full };
        PowerProfilePresentation.AddSuggestions(settings, "SMART_INTERVAL");
        Assert.Equal(12, settings.Battery.Count);
        Assert.DoesNotContain("SMART_INTERVAL", settings.Battery.Keys);
        Assert.Equal("1h", settings.PluggedIn["SMART_INTERVAL"]);
    }
}
