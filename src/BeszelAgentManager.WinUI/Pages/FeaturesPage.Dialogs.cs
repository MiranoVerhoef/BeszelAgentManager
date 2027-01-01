using BeszelAgentManager.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BeszelAgentManager.WinUI.Pages;

public sealed partial class FeaturesPage
{
    private async Task<AgentConfig> LoadFeatureConfigurationAsync()
    {
        if (File.Exists(ManagerPaths.ConfigPath)) await _configService.ValidateSavedConfigurationAsync();
        return await _configService.LoadAsync();
    }

    private static Grid FeatureHeading(string text, string helpText)
    {
        var title = new Grid { ColumnSpacing = 12, MinWidth = 440 };
        title.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        title.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        title.Children.Add(new TextBlock
        {
            Text = text, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        });
        var help = new Button { Content = "?", MinWidth = 28, MinHeight = 28, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(help, text + " help");
        ToolTipService.SetToolTip(help, "Help");
        help.Flyout = new Flyout { Content = new TextBlock { Text = helpText, FontSize = 12, MaxWidth = 360, TextWrapping = TextWrapping.Wrap } };
        Grid.SetColumn(help, 1); title.Children.Add(help);
        return title;
    }

    private static Grid FeatureValueRow(string label, string value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        var status = new TextBlock { Text = value, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(status, 1); row.Children.Add(status);
        return row;
    }

    private static TextBlock FeatureNote(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
}
