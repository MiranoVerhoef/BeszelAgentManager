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
            ProxmoxStatusText.Text = FeatureConfiguration.GetProxmoxSetup(config).Token.Length == 0 ? "Setup: Not configured"
                : config.LastAppliedFingerprint == config.ApplyFingerprint() ? "Setup: Applied; check Hub" : "Setup: Pending Apply";
            SmartStatusText.Text = FeatureConfiguration.IsSmartDisabled(config) ? "Discovery: Disabled"
                : FeatureConfiguration.HasManualSmartDevices(config) ? "Discovery: Automatic + configured devices"
                : "Discovery: Automatic";
            var installed = PawnIoPrerequisite.IsInstalled();
            PawnIoStatusText.Text = installed ? "PawnIO: Installed" : "PawnIO: Installation required";
            TemperatureStatusText.Text = !FeatureConfiguration.IsLhmEnabled(config)
                ? "Status: Disabled"
                : !installed ? "Status: PawnIO required"
                : config.LastAppliedFingerprint == config.ApplyFingerprint()
                    ? "Status: Enabled"
                    : "Status: Pending setup";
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
        SetupProxmoxButton.IsEnabled = SetupSmartButton.IsEnabled = SetupTemperaturesButton.IsEnabled = false;
        FeatureInfoBar.IsOpen = false;
        try
        {
            var config = await _configService.LoadAsync();
            var fingerprint = config.ApplyFingerprint();
            var status = await _statusService.GetAgentStatusAsync();
            var installed = status.AgentExeExists && status.ServiceExists;
            var disabled = FeatureConfiguration.IsSmartDisabled(config);
            var pending = !string.Equals(config.LastAppliedFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase);
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Set up SMART monitoring",
                Content = new TextBlock
                {
                    Text = "The Windows agent includes smartctl and discovers supported drives automatically. PawnIO is not required.\n\n"
                        + (disabled ? "Enable discovery by removing the empty SMART_DEVICES setting. " : "Automatic discovery is already enabled. ")
                        + "Existing manual devices, exclusions and collection intervals will be kept.\n\n"
                        + "Check drives runs a read-only scan. It skips standby drives where supported and never runs self-tests, repairs or forced controller probes. Some USB/RAID controllers cannot expose physical-drive SMART; array health is separate.\n\n"
                        + (installed ? disabled || pending ? "Applying settings restarts the agent and includes other saved, pending changes."
                            : "Check Beszel Hub for collected metrics." : "Install the agent from Connection after saving setup."),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = disabled || pending ? installed ? disabled ? "Enable and apply" : "Apply settings" : "Save setup" : "",
                SecondaryButtonText = "Check drives", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Close,
            };
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Secondary)
            {
                SmartStatusText.Text = "Checking drives...";
                var report = await new BackgroundBrokerClient().DiagnoseSmartAsync();
                var content = new StackPanel { Spacing = 12 };
                content.Children.Add(new TextBlock { Text = report.Message, TextWrapping = TextWrapping.Wrap });
                foreach (var device in report.Devices)
                {
                    var row = new StackPanel { Spacing = 3 };
                    row.Children.Add(new TextBlock { Text = $"{device.Name} ({device.Type}) — {device.State}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                    if (device.Model.Length > 0) row.Children.Add(new TextBlock { Text = device.Model, TextWrapping = TextWrapping.Wrap });
                    row.Children.Add(new TextBlock { Text = device.Message, TextWrapping = TextWrapping.Wrap });
                    content.Children.Add(row);
                }
                if (report.Truncated) content.Children.Add(new TextBlock { Text = "Only the first 16 targets were checked.", TextWrapping = TextWrapping.Wrap });
                content.Children.Add(new TextBlock { Text = "Checks are cached for one minute. Detected health is not proof that the agent or Hub has collected the same data. RAID-specific access remains unverified.", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                await new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "SMART diagnostics", CloseButtonText = "Close",
                    Content = new ScrollViewer { Content = content, MaxHeight = 440, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                }.ShowAsync();
                return;
            }
            if (choice != ContentDialogResult.Primary) return;
            var current = await _configService.LoadAsync();
            if (!string.Equals(current.ApplyFingerprint(), fingerprint, StringComparison.Ordinal))
            {
                ShowStatus(InfoBarSeverity.Warning, "Settings changed", "Run the guide again to review the current settings.");
                return;
            }
            FeatureConfiguration.EnableSmartDiscovery(current);
            await _configService.SaveAsync(current);
            if (!installed)
            {
                ShowStatus(InfoBarSeverity.Informational, "SMART setup saved", "Install the agent from Connection to start collecting.");
                return;
            }
            var applySucceeded = await App.MainWindow.ApplySettingsWithResultAsync();
            current = await _configService.LoadAsync();
            var applied = applySucceeded && string.Equals(current.LastAppliedFingerprint, current.ApplyFingerprint(), StringComparison.OrdinalIgnoreCase);
            ShowStatus(applied ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                applied ? "SMART discovery enabled" : "SMART setup saved, not applied",
                applied ? "Check Beszel Hub for readings from supported drives. Existing device settings were preserved."
                    : "Use Apply settings or check the manager log.");
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Guided SMART setup failed: {ex}");
            ShowStatus(InfoBarSeverity.Error, "SMART setup could not be completed", "Check the background service and manager log. No drive health is being claimed.");
        }
        finally { _busy = false; await RefreshSafelyAsync(); }
    }

    private async void SetupTemperaturesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        SetupProxmoxButton.IsEnabled = SetupTemperaturesButton.IsEnabled = SetupSmartButton.IsEnabled = false;
        FeatureInfoBar.IsOpen = false;
        try
        {
            if (!await App.MainWindow.EnsurePawnIoForEnvironmentAsync(new[] { "LHM=true" })) return;
            var config = await _configService.LoadAsync();
            var status = await _statusService.GetAgentStatusAsync();
            var installed = status.AgentExeExists && status.ServiceExists;
            var fingerprint = config.ApplyFingerprint();
            var pending = !string.Equals(config.LastAppliedFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase);
            if (installed && !pending && FeatureConfiguration.IsLhmEnabled(config))
            {
                ShowStatus(InfoBarSeverity.Success, "Already enabled", "Temperature monitoring is already enabled. Check Beszel Hub for available readings.");
                return;
            }
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Set up temperatures",
                Content = new TextBlock
                {
                    Text = "Enable temperature monitoring with LibreHardwareMonitor (LHM). PawnIO is installed.\n\n"
                        + (installed ? "Your saved settings will be applied and the agent will restart."
                            : "The setting will be saved for your next agent installation.")
                        + (installed && pending ? "\n\nOther saved, pending configuration changes will also be applied." : ""),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = installed ? "Enable and apply" : "Enable",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            // Reload after consent; do not overwrite changes made while setup was open.
            var current = await _configService.LoadAsync();
            if (!string.Equals(current.ApplyFingerprint(), fingerprint, StringComparison.Ordinal))
            {
                ShowStatus(InfoBarSeverity.Warning, "Settings changed", "Run the guide again to review the current settings.");
                return;
            }
            FeatureConfiguration.EnableLhm(current);
            await _configService.SaveAsync(current);
            App.Logger.Info("Guided hardware monitoring setup enabled LHM");
            if (!installed)
            {
                ShowStatus(InfoBarSeverity.Informational, "Temperature setup saved", "Install the agent from Connection to start collecting.");
                return;
            }
            var applySucceeded = await App.MainWindow.ApplySettingsWithResultAsync();
            current = await _configService.LoadAsync();
            var applied = applySucceeded && string.Equals(current.LastAppliedFingerprint, current.ApplyFingerprint(), StringComparison.OrdinalIgnoreCase);
            ShowStatus(applied ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                applied ? "Temperature monitoring enabled" : "Temperature setup saved, not applied",
                applied ? "Check Beszel Hub for detected temperatures. Sensor availability depends on your hardware."
                    : "Use Apply settings or check the manager log. No successful application is being claimed.");
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Guided hardware monitoring setup failed: {ex}");
            ShowStatus(InfoBarSeverity.Error, "Setup could not be completed", "Check the log before trying again. Saved changes may still need Apply settings.");
        }
        finally
        {
            _busy = false;
            await RefreshSafelyAsync();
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
