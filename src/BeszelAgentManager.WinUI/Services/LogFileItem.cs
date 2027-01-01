namespace BeszelAgentManager.WinUI.Services;

internal sealed record LogFileItem(string Label, string Path, string? BackgroundPath = null)
{
    public IEnumerable<string> Paths => BackgroundPath is null ? [Path] : [Path, BackgroundPath];
    public override string ToString() => Label;
}
