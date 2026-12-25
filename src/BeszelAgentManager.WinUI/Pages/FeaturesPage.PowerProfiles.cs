using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BeszelAgentManager.WinUI.Pages;

public sealed partial class FeaturesPage
{
    private readonly BackgroundBrokerClient _powerClient = new();
    private readonly DispatcherTimer _powerTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _readingPower;
    private bool _editingPower;

    private void InitializePowerProfiles()
    {
        _powerTimer.Tick += async (_, _) => await RefreshPowerProfilesAsync();
        Loaded += async (_, _) => { await RefreshPowerProfilesAsync(); if (IsLoaded) _powerTimer.Start(); };
        Unloaded += (_, _) => _powerTimer.Stop();
    }

    private async Task RefreshPowerProfilesAsync()
    {
        if (_readingPower || _editingPower) return;
        _readingPower = true;
        try
        {
            var status = await _powerClient.GetPowerProfileStatusAsync();
            PowerProfileSummaryText.Text = $"{(status.Settings.Enabled ? "On" : "Off")} · Power: {status.PowerSource} · Active: {status.ActiveProfile}";
            PowerProfileMessageText.Text = status.Message;
            ConfigurePowerProfilesButton.IsEnabled = status.Available && !_busy;
        }
        catch
        {
            PowerProfileSummaryText.Text = "Background service unavailable";
            PowerProfileMessageText.Text = "Install this test build's background service to configure power profiles.";
            ConfigurePowerProfilesButton.IsEnabled = false;
        }
        finally { _readingPower = false; }
    }

    private async void ConfigurePowerProfilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = _editingPower = true;
        ConfigurePowerProfilesButton.IsEnabled = SetupTemperaturesButton.IsEnabled = SetupSmartButton.IsEnabled = false;
        try
        {
            var status = await _powerClient.GetPowerProfileStatusAsync();
            var draft = PowerProfilePolicy.Normalize(status.Settings);
            var enabled = new ToggleSwitch { Header = "Switch profiles automatically", IsOn = draft.Enabled };
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            var pawnIoLink = new HyperlinkButton { Content = "Get PawnIO", NavigateUri = new Uri("https://pawnio.eu/"), Visibility = Visibility.Collapsed };
            var profiles = new Pivot();
            profiles.Items.Add(new PivotItem { Header = "On battery", Content = BuildPowerProfileEditor(draft.Battery, "4h") });
            profiles.Items.Add(new PivotItem { Header = "Plugged in", Content = BuildPowerProfileEditor(draft.PluggedIn, "1h") });
            var content = new StackPanel { Spacing = 10, MinWidth = 440 };
            content.Children.Add(enabled);
            content.Children.Add(new TextBlock
            {
                Text = "Only listed values override normal settings. Remove an entry to inherit its normal value. Each profile may contain up to 12 overrides.",
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(profiles);
            content.Children.Add(new TextBlock
            {
                Text = "Switching waits for 30 seconds of stable power. A running agent restarts only when values change; a stopped agent stays stopped. Other pending configuration edits are not applied. Turning profiles off restores normal collection values.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(error); content.Children.Add(pawnIoLink);
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Power profiles", PrimaryButtonText = "Save profiles", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                Content = new ScrollViewer { Content = content, MaxHeight = 510, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            };
            dialog.Resources["ContentDialogMaxWidth"] = 760d;
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                var deferral = args.GetDeferral();
                try
                {
                    draft.Enabled = enabled.IsOn;
                    var validated = PowerProfilePolicy.Normalize(draft);
                    if (validated.Enabled && validated.Battery.Concat(validated.PluggedIn).Any(p => p.Key == "LHM" && p.Value == "true") && !PawnIoPrerequisite.IsInstalled())
                    {
                        pawnIoLink.Visibility = Visibility.Visible;
                        throw new InvalidOperationException("LHM requires PawnIO 2.0 or newer. Install the official signed driver, restart Windows if requested, then save again.");
                    }
                    var saved = await _powerClient.ConfigurePowerProfilesAsync(validated, status.Revision);
                    ShowStatus(InfoBarSeverity.Informational, "Power profiles saved", saved.Message);
                }
                catch (Exception ex)
                {
                    args.Cancel = true; error.Text = ex.Message; error.Visibility = Visibility.Visible;
                }
                finally { deferral.Complete(); }
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Power-profile editor failed: {ex}");
            ShowStatus(InfoBarSeverity.Error, "Power profiles unavailable", "Check the background service and manager log, then try again.");
        }
        finally
        {
            _busy = _editingPower = false;
            await RefreshSafelyAsync(); await RefreshPowerProfilesAsync();
        }
    }

    private static UIElement BuildPowerProfileEditor(Dictionary<string, string> values, string intervalExample)
    {
        var panel = new StackPanel { Spacing = 8 };
        var add = new Grid { ColumnSpacing = 8 };
        add.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        add.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var picker = new ComboBox { ItemsSource = PowerProfilePolicy.Names, SelectedItem = "SMART_INTERVAL", HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 200 };
        var button = new Button { Content = "Add override", MinHeight = 28, Padding = new Thickness(10, 3, 10, 3) };
        Grid.SetColumn(button, 1); add.Children.Add(picker); add.Children.Add(button);
        var rows = new StackPanel { Spacing = 6 };
        var note = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(add);
        panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 230, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        panel.Children.Add(note);
        panel.Children.Add(new TextBlock { Text = "Use true / false for switches, durations such as 4h or 10m for intervals. An explicitly empty SMART_DEVICES or NICS disables that collector.", FontSize = 12, TextWrapping = TextWrapping.Wrap });
        button.Click += (_, _) =>
        {
            if (picker.SelectedItem is not string name || values.ContainsKey(name)) { note.Text = "That environment value is already listed."; return; }
            if (values.Count == 12) { note.Text = "Remove an override before adding another (maximum 12)."; return; }
            values[name] = name switch { "SMART_INTERVAL" => intervalExample, "LHM" or "NVML" or "SKIP_GPU" or "SKIP_WIFI" or "DOCKER_IMAGE_CHECK" => "true", _ => "" };
            Render();
        };
        void Render()
        {
            rows.Children.Clear(); note.Text = values.Count == 0 ? "No overrides — normal settings are used." : "";
            foreach (var name in values.Keys.Order().ToArray())
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new() { Width = new GridLength(155) });
                row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
                var text = new TextBox { Text = values[name], MaxLength = 256, MinHeight = 28, Padding = new Thickness(6, 3, 6, 3), PlaceholderText = "Value" };
                text.TextChanged += (_, _) => values[name] = text.Text;
                Grid.SetColumn(text, 1); row.Children.Add(text);
                var remove = new Button { Content = "×", MinWidth = 28, MinHeight = 28, Padding = new Thickness(5, 2, 5, 2) };
                ToolTipService.SetToolTip(remove, "Use normal settings for " + name);
                remove.Click += (_, _) => { values.Remove(name); Render(); };
                Grid.SetColumn(remove, 2); row.Children.Add(remove); rows.Children.Add(row);
            }
        }
        Render(); return panel;
    }
}
