namespace BeszelAgentManager.WinUI.Services;

internal static class FeaturePresentation
{
    // Only an explicitly passed assessment is collapsed. Unknown, unsupported,
    // sleeping/virtual and warning results keep their explanation visible.
    public static bool ExpandSmartDetails(string? state) => !string.Equals(state, "Passed", StringComparison.Ordinal);
}
