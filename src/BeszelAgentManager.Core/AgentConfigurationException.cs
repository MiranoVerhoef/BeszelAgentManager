namespace BeszelAgentManager.Core;

public sealed class AgentConfigurationException : InvalidOperationException
{
    public AgentConfigurationException(string safeReason) : base(safeReason.StartsWith("Configuration needs attention:", StringComparison.Ordinal)
        ? safeReason : "Configuration needs attention: " + safeReason) { }
}
