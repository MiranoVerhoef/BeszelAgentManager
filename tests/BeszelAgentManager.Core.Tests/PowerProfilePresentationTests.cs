using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class PowerProfilePresentationTests
{
    [Theory]
    [InlineData("LHM", "true")][InlineData("LHM", "false")]
    [InlineData("NVML", "true")][InlineData("DOCKER_IMAGE_CHECK", "false")]
    [InlineData("SKIP_GPU", "true")][InlineData("SKIP_GPU", "false")]
    [InlineData("SKIP_WIFI", "true")][InlineData("SKIP_WIFI", "false")]
    public void RawChoicesNeverInvertSkipOrEnableFlags(string name, string raw)
    {
        Assert.True(PowerProfilePresentation.IsBoolean(name));
        Assert.Equal(raw, PowerProfilePresentation.BooleanChoice(raw));
        Assert.Equal(raw, PowerProfilePresentation.BooleanValue(raw));
        Assert.Equal(PowerProfilePresentation.Normal, PowerProfilePresentation.BooleanChoice(null));
        Assert.Null(PowerProfilePresentation.BooleanValue(PowerProfilePresentation.Normal));
    }

    [Theory]
    [InlineData("Yes")][InlineData("No")][InlineData("invalid")]
    public void UnknownOrOldFriendlyChoicesCannotSilentlyChangeSavedValues(string choice) =>
        Assert.Throws<ArgumentException>(() => PowerProfilePresentation.BooleanValue(choice));

    [Fact]
    public void PickerUsesAlphabeticalRawEnvironmentNames()
    {
        var names = PowerProfilePresentation.Available([]);
        Assert.Equal(PowerProfilePolicy.Names.OrderBy(name => name, StringComparer.Ordinal), names);
        Assert.Contains("LHM", names);
        Assert.Contains("SKIP_GPU", names);
        Assert.DoesNotContain("Temperature monitoring", names);
        Assert.DoesNotContain("GPU monitoring", names);
    }

    [Fact]
    public void DisplayingExistingRawValuesDoesNotModifyEitherProfile()
    {
        var original = new PowerProfileSettings { Enabled = true, Battery = new() { ["SKIP_GPU"] = "true", ["LHM"] = "false" },
            PluggedIn = new() { ["SKIP_GPU"] = "false", ["LHM"] = "true" } };
        var loaded = PowerProfilePolicy.Normalize(original);
        foreach (var values in new[] { loaded.Battery, loaded.PluggedIn })
            foreach (var (name, value) in values)
                Assert.Equal(value, PowerProfilePresentation.BooleanValue(PowerProfilePresentation.BooleanChoice(value)));
        Assert.Equal(original.Battery, loaded.Battery);
        Assert.Equal(original.PluggedIn, loaded.PluggedIn);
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
