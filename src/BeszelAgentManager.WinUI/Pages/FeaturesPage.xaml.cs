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
        Loaded += async (_, _) => await RefreshSafelyAsync();
    }

    private async Task RefreshSafelyAsync()
    {
        try
        {
            var config = await _configService.LoadAsync();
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
        finally { SetupTemperaturesButton.IsEnabled = !_busy; }
    }

    private async void SetupTemperaturesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        SetupTemperaturesButton.IsEnabled = false;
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
            await App.MainWindow.ApplySettingsAsync();
            current = await _configService.LoadAsync();
            var applied = string.Equals(current.LastAppliedFingerprint, current.ApplyFingerprint(), StringComparison.OrdinalIgnoreCase);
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
