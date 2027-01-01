using BeszelAgentManager.WinUI.Services;
using Xunit;

namespace BeszelAgentManager.Core.Tests;

public class LogTimelineTests
{
    [Fact]
    public void MergeOrdersBothSourcesAndMarksTheirOrigin()
    {
        var text = LogTimeline.Merge([
            ("App", "2027/01/01 12:00:00 INFO Save requested\n2027/01/01 12:00:35 INFO Opened Logging\n"),
            ("Service", "2027/01/01 12:00:01 INFO Profiles saved\n2027/01/01 12:00:31 INFO Battery applied\n"),
        ]);
        Assert.Equal(new[] {
            "2027/01/01 12:00:00 [App] INFO Save requested",
            "2027/01/01 12:00:01 [Service] INFO Profiles saved",
            "2027/01/01 12:00:31 [Service] INFO Battery applied",
            "2027/01/01 12:00:35 [App] INFO Opened Logging",
        }, text.Split(Environment.NewLine));
    }

    [Fact]
    public void MultilineFailureStaysAttachedToItsTimestamp()
    {
        var text = LogTimeline.Merge([
            ("App", "2027/01/01 12:00:02 INFO Other action"),
            ("Service", "2027/01/01 12:00:01 ERROR Profile failed\r\nSystem.IO.IOException\r\n   at Apply()\r\n"),
        ]);
        Assert.Contains($"ERROR Profile failed{Environment.NewLine}System.IO.IOException{Environment.NewLine}   at Apply()", text);
        Assert.True(text.IndexOf("at Apply()", StringComparison.Ordinal) < text.IndexOf("Other action", StringComparison.Ordinal));
    }

    [Fact]
    public void OldTimestampFormatSortsWithCurrentFormat()
    {
        var text = LogTimeline.Merge([
            ("App", "2027-01-01 11:59:59 INFO Older entry"),
            ("Service", "2027/01/01 12:00:00 INFO Newer entry"),
        ]);
        Assert.StartsWith("2027-01-01 11:59:59 [App]", text);
    }

    [Fact]
    public void SameSecondEntriesAreStableWithoutDroppingDistinctEvents()
    {
        var text = LogTimeline.Merge([
            ("App", "2027/01/01 12:00:00 INFO First\n2027/01/01 12:00:00 INFO Second"),
            ("Service", "2027/01/01 12:00:00 INFO Third"),
        ]);
        Assert.Equal(3, text.Split(Environment.NewLine).Length);
        Assert.True(text.IndexOf("First", StringComparison.Ordinal) < text.IndexOf("Second", StringComparison.Ordinal));
    }

    [Fact]
    public void EntryLimitKeepsNewestWholeEvents()
    {
        var text = LogTimeline.Merge([
            ("App", "2027/01/01 12:00:00 INFO Old"),
            ("Service", "2027/01/01 12:00:01 ERROR New\n   at Apply()"),
        ], maxEntries: 1);
        Assert.DoesNotContain("Old", text);
        Assert.Contains("at Apply()", text);
    }

    [Fact]
    public void MissingOrEmptySourcesDoNotHideExistingServiceEvents()
    {
        Assert.Empty(LogTimeline.Merge([]));
        Assert.Empty(LogTimeline.Merge([("App", "")]));
        Assert.Contains("Battery", LogTimeline.Merge([("App", ""), ("Service", "2027/01/01 12:00:00 INFO Battery")]));
    }

    [Fact]
    public void ReadDiagnosticsWithoutTimestampRemainVisible() =>
        Assert.Contains("Could not read log", LogTimeline.Merge([("Service", "Could not read log: access denied")]));

    [Fact]
    public void CombinedSelectionWatchesBothFilesButIndividualSelectionOnlyWatchesItsFile()
    {
        Assert.Equal(new[] { "app.log", "service.log" }, new LogFileItem("Current", "app.log", "service.log").Paths);
        Assert.Equal(new[] { "service.log" }, new LogFileItem("Service", "service.log").Paths);
    }
}
