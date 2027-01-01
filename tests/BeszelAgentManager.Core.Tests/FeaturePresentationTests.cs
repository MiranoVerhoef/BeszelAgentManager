using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class FeaturePresentationTests
{
    [Theory]
    [InlineData("Passed", false)]
    [InlineData("Health warning", true)]
    [InlineData("Recorded errors", true)]
    [InlineData("Unavailable", true)]
    [InlineData("Unverified", true)]
    [InlineData("Virtual disk", true)]
    [InlineData("Sleeping", true)]
    [InlineData("Unknown", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    public void OnlyExplicitlyPassedSmartResultsHideOptionalDetails(string? state, bool expanded) =>
        Assert.Equal(expanded, FeaturePresentation.ExpandSmartDetails(state));
}
