using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BeszelAgentManager.WinUI.Pages;

public sealed partial class FeaturesPage : Page
{
    private readonly ConfigService _configService = new();
    private readonly SystemStatusService _statusService = new();
    private bool _busy;

    public FeaturesPage()
    {
        InitializeComponent();
        InitializePowerProfiles();
        Loaded += async (_, _) => await RefreshSafelyAsync();
    }

    private async Task RefreshSafelyAsync()
    {
        try
        {
            var config = await _configService.LoadAsync();
            ProxmoxStatusText.Text = FeatureConfiguration.GetProxmoxSetup(config).Token.Length == 0 ? "Not configured"
                : config.LastAppliedFingerprint == config.ApplyFingerprint() ? "Configured" : "Pending changes";
            SmartStatusText.Text = FeatureConfiguration.IsSmartDisabled(config) ? "Disabled"
                : FeatureConfiguration.HasManualSmartDevices(config) ? "Automatic + manual" : "Automatic";
            var installed = PawnIoPrerequisite.IsInstalled();
            TemperatureStatusText.Text = !FeatureConfiguration.IsLhmEnabled(config)
                ? "Disabled"
                : !installed ? "PawnIO required"
                : config.LastAppliedFingerprint == config.ApplyFingerprint()
                    ? "Enabled" : "Pending changes";
            ToolTipService.SetToolTip(TemperatureStatusText, installed ? "PawnIO installed" : "PawnIO is required for LHM");
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Features status could not be loaded: {ex}");
            ShowStatus(InfoBarSeverity.Warning, "Status unavailable", "Check the log and try again.");
        }
        finally
        {
            SetupTemperaturesButton.IsEnabled = !_busy;
            SetupSmartButton.IsEnabled = !_busy;
            SetupProxmoxButton.IsEnabled = !_busy;
        }
    }

    private async void SetupSmartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ConfigurePowerProfilesButton.IsEnabled = SetupProxmoxButton.IsEnabled = SetupSmartButton.IsEnabled = SetupTemperaturesButton.IsEnabled = false;
        FeatureInfoBar.IsOpen = false;
        try
        {
            var config = await LoadFeatureConfigurationAsync();
            var fingerprint = config.ApplyFingerprint();
            var status = await _statusService.GetAgentStatusAsync();
            var installed = status.AgentExeExists && status.ServiceExists;
            var disabled = FeatureConfiguration.IsSmartDisabled(config);
            var pending = !string.Equals(config.LastAppliedFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase);
            var panel = new StackPanel { Spacing = 10, MinWidth = 440 };
            panel.Children.Add(FeatureValueRow("Discovery", disabled ? "Disabled" : FeatureConfiguration.HasManualSmartDevices(config) ? "Automatic + manual" : "Automatic"));
            panel.Children.Add(FeatureValueRow("Check drives", "Read-only"));
            if (!installed) panel.Children.Add(FeatureNote("Install the agent after saving setup."));
            else if (disabled || pending) panel.Children.Add(FeatureNote(pending ? "Apply includes all saved pending settings and may restart the agent." : "Applying may restart the agent."));
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = FeatureHeading("SMART monitoring", "The agent discovers supported drives using bundled smartctl; PawnIO is not needed. Manual devices, exclusions and intervals are kept.\n\nCheck drives is read-only: no repairs, self-tests or forced controller probes. Standby skipping is best effort. Some USB/RAID controllers and virtual disks cannot expose physical-drive health. Check Beszel Hub for its own collected metrics."),
                Content = panel,
                PrimaryButtonText = disabled || pending ? installed ? disabled ? "Enable and apply" : "Apply" : "Save" : "",
                SecondaryButtonText = "Check drives", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Close,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 620d;
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Secondary)
            {
                SmartStatusText.Text = "Checking drives...";
                var report = await new BackgroundBrokerClient().DiagnoseSmartAsync();
                var content = new StackPanel { Spacing = 8, MinWidth = 440 };
                content.Children.Add(FeatureNote(report.Message));
                foreach (var device in report.Devices)
                {
                    var details = new StackPanel { Spacing = 4 };
                    if (device.Model.Length > 0) details.Children.Add(FeatureNote(device.Model));
                    details.Children.Add(FeatureNote("Type: " + device.Type));
                    details.Children.Add(FeatureNote(device.Message));
                    content.Children.Add(new Expander
                    {
                        Header = FeatureValueRow(device.Name, device.State), Content = details,
                        IsExpanded = FeaturePresentation.ExpandSmartDetails(device.State),
                        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    });
                }
                if (report.Truncated) content.Children.Add(FeatureNote("Showing the first 16 devices."));
                var results = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = FeatureHeading("SMART diagnostics", "Read-only results are cached for one minute. Expand a drive for details. Warnings and unavailable results start expanded.\n\nA passed assessment is not a guarantee of drive or RAID-array health, or proof of collection by the agent/Hub. No raw output or serial numbers are shown."),
                    CloseButtonText = "Close",
                    Content = new ScrollViewer { Content = content, MaxHeight = 440, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                };
                results.Resources["ContentDialogMaxWidth"] = 660d;
                await results.ShowAsync();
                return;
            }
            if (choice != ContentDialogResult.Primary) return;
            var current = await LoadFeatureConfigurationAsync();
            if (!string.Equals(current.ApplyFingerprint(), fingerprint, StringComparison.Ordinal))
            {
                ShowStatus(InfoBarSeverity.Warning, "Settings changed", "Reopen setup to review the latest values.");
                return;
            }
            FeatureConfiguration.EnableSmartDiscovery(current);
            await _configService.SaveAsync(current);
            if (!installed)
            {
                ShowStatus(InfoBarSeverity.Informational, "SMART setup saved", "Install the agent from Connection.");
                return;
            }
            var applySucceeded = await App.MainWindow.ApplySettingsWithResultAsync();
            current = await _configService.LoadAsync();
            var applied = applySucceeded && string.Equals(current.LastAppliedFingerprint, current.ApplyFingerprint(), StringComparison.OrdinalIgnoreCase);
            ShowStatus(applied ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                applied ? "SMART discovery enabled" : "SMART setup saved, not applied",
                applied ? "Check Beszel Hub for drive data." : "Use Apply settings or check Logging.");
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Guided SMART setup failed: {ex}");
            ShowStatus(InfoBarSeverity.Error, "SMART setup failed", ex is AgentConfigurationException ? ex.Message : "Check the background service and Logging.");
        }
        finally { _busy = false; await RefreshSafelyAsync(); await RefreshPowerProfilesAsync(); }
    }

    private async void SetupTemperaturesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ConfigurePowerProfilesButton.IsEnabled = SetupProxmoxButton.IsEnabled = SetupTemperaturesButton.IsEnabled = SetupSmartButton.IsEnabled = false;
        FeatureInfoBar.IsOpen = false;
        try
        {
            if (!await App.MainWindow.EnsurePawnIoForEnvironmentAsync(new[] { "LHM=true" })) return;
            var config = await LoadFeatureConfigurationAsync();
            var status = await _statusService.GetAgentStatusAsync();
            var installed = status.AgentExeExists && status.ServiceExists;
            var fingerprint = config.ApplyFingerprint();
            var pending = !string.Equals(config.LastAppliedFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase);
            var enabled = FeatureConfiguration.IsLhmEnabled(config);
            var panel = new StackPanel { Spacing = 10, MinWidth = 440 };
            panel.Children.Add(FeatureValueRow("LHM", enabled ? "true" : "false"));
            panel.Children.Add(FeatureValueRow("PawnIO", "Installed"));
            if (!installed) panel.Children.Add(FeatureNote("Install the agent after saving setup."));
            else if (!enabled || pending) panel.Children.Add(FeatureNote(pending ? "Apply includes all saved pending settings and may restart the agent." : "Applying may restart the agent."));
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = FeatureHeading("Temperature monitoring", "LHM uses LibreHardwareMonitor and requires PawnIO 2.0+. Available temperatures and fans depend on hardware and Windows security settings.\n\nCheck Beszel Hub for collected readings. Enabling LHM preserves other environment settings. Applying may restart the agent and includes other saved pending changes."),
                Content = panel,
                PrimaryButtonText = !installed ? "Save" : !enabled ? "Enable and apply" : pending ? "Apply" : "",
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 620d;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            // Reload after consent; do not overwrite changes made while setup was open.
            var current = await LoadFeatureConfigurationAsync();
            if (!string.Equals(current.ApplyFingerprint(), fingerprint, StringComparison.Ordinal))
            {
                ShowStatus(InfoBarSeverity.Warning, "Settings changed", "Reopen setup to review the latest values.");
                return;
            }
            FeatureConfiguration.EnableLhm(current);
            await _configService.SaveAsync(current);
            App.Logger.Info("Guided hardware monitoring setup enabled LHM");
            if (!installed)
            {
                ShowStatus(InfoBarSeverity.Informational, "Temperature setup saved", "Install the agent from Connection.");
                return;
            }
            var applySucceeded = await App.MainWindow.ApplySettingsWithResultAsync();
            current = await _configService.LoadAsync();
            var applied = applySucceeded && string.Equals(current.LastAppliedFingerprint, current.ApplyFingerprint(), StringComparison.OrdinalIgnoreCase);
            ShowStatus(applied ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                applied ? "Temperature monitoring enabled" : "Temperature setup saved, not applied",
                applied ? "Check Beszel Hub for sensor data." : "Use Apply settings or check Logging.");
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Guided hardware monitoring setup failed: {ex}");
            ShowStatus(InfoBarSeverity.Error, "Temperature setup failed", ex is AgentConfigurationException ? ex.Message : "Check Logging. Saved changes may still need Apply settings.");
        }
        finally
        {
            _busy = false;
            await RefreshSafelyAsync();
            await RefreshPowerProfilesAsync();
        }
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        FeatureInfoBar.Severity = severity;
        FeatureInfoBar.Title = title;
        FeatureInfoBar.Message = message;
        FeatureInfoBar.IsOpen = true;
    }
}
