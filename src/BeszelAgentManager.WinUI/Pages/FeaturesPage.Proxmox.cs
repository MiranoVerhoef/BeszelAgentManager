using BeszelAgentManager.WinUI.Services;
using BeszelAgentManager.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BeszelAgentManager.WinUI.Pages;

public sealed partial class FeaturesPage
{
    private async void SetupProxmoxButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        SetupProxmoxButton.IsEnabled = ConfigurePowerProfilesButton.IsEnabled = SetupSmartButton.IsEnabled = SetupTemperaturesButton.IsEnabled = false;
        FeatureInfoBar.IsOpen = false;
        try
        {
            if (File.Exists(ManagerPaths.ConfigPath)) await _configService.ValidateSavedConfigurationAsync();
            var config = await _configService.LoadAsync();
            var fingerprint = config.ApplyFingerprint();
            var original = FeatureConfiguration.GetProxmoxSetup(config);
            var canApply = false;
            try
            {
                var agent = await _statusService.GetAgentStatusAsync();
                canApply = agent.ServiceExists && agent.AgentExeExists && VersionComparer.CompareCore(agent.AgentVersion, "0.22.0") >= 0;
            }
            catch { /* Saving setup must still work before the service is available. */ }

            var token = new PasswordBox { Password = original.Token, PasswordRevealMode = PasswordRevealMode.Hidden, MaxLength = 16 * 1024, MinHeight = 30 };
            var url = new TextBox { Text = original.Url, PlaceholderText = "https://localhost:8006", MaxLength = 2048, MinHeight = 30 };
            var node = new TextBox { Text = original.Node, PlaceholderText = "Auto-detected", MaxLength = 253, MinHeight = 30 };
            var tls = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 30 };
            tls.Items.Add(new ComboBoxItem { Content = "false — verify certificates (recommended)", Tag = "false" });
            tls.Items.Add(new ComboBoxItem { Content = "true — skip verification", Tag = "true" });
            tls.Items.Add(new ComboBoxItem { Content = "Agent default (true — skips verification)", Tag = "" });
            tls.SelectedIndex = original.InsecureTls switch { "false" => 0, "true" => 1, _ => original.Token.Length == 0 ? 0 : 2 };
            var risk = new CheckBox { Content = new TextBlock { Text = "I accept sending the API token without verified TLS.", FontSize = 12, TextWrapping = TextWrapping.Wrap }, Visibility = Visibility.Collapsed };
            var warning = new TextBlock { Text = "Without verified TLS, an intercepted connection could expose the API token.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            var error = new InfoBar { IsOpen = false, IsClosable = false, Severity = InfoBarSeverity.Error };
            string TlsValue() => (tls.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            bool NeedsConsent() => FeatureConfiguration.ProxmoxNeedsTlsConsent(token.Password, url.Text, TlsValue());
            void ShowRisk()
            {
                var visible = NeedsConsent() ? Visibility.Visible : Visibility.Collapsed;
                risk.Visibility = warning.Visibility = visible;
                risk.IsChecked = false;
            }
            token.PasswordChanged += (_, _) => ShowRisk();
            url.TextChanged += (_, _) => ShowRisk();
            tls.SelectionChanged += (_, _) => ShowRisk();
            ShowRisk();
            var panel = new StackPanel { Spacing = 10, MinWidth = 440 };
            panel.Children.Add(new TextBlock
            {
                Text = "This agent reads the Proxmox API. Guests appear under this existing system in Beszel, not as new hosts. For node metrics and guests together, run an agent on the Proxmox node.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap,
            });
            AddField("PROXMOX_TOKEN", token, "Use a read-only PVEAuditor token: USER@REALM!TOKENID=SECRET. Clearing it removes this Proxmox setup.");
            AddField("PROXMOX_URL", url, "On this Windows machine, use the remote node's HTTPS address. Blank uses localhost:8006.");
            AddField("PROXMOX_NODE", node);
            AddField("PROXMOX_INSECURE_TLS", tls, "Verified TLS requires a certificate trusted by Windows. CA_CERT_FILE only affects the Hub connection.");
            panel.Children.Add(warning); panel.Children.Add(risk);
            panel.Children.Add(new HyperlinkButton { Content = "Proxmox setup guide", NavigateUri = new Uri("https://beszel.dev/guide/proxmox"), Padding = new Thickness(0) });
            panel.Children.Add(new TextBlock
            {
                Text = canApply ? "Save and apply restarts the agent and applies all saved pending settings. Hub and agent 0.22+ are required."
                    : "Save setup now, then install/update the agent to 0.22+ and use Apply settings. The Hub must also be 0.22+.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Insert(1, error);
            var scroll = new ScrollViewer { Content = panel, MaxHeight = 460, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Proxmox monitoring", PrimaryButtonText = "Save setup",
                SecondaryButtonText = canApply ? "Save and apply" : "", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.None,
                Content = scroll,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 660d;
            async Task SaveAsync(ContentDialogButtonClickEventArgs args)
            {
                var deferral = args.GetDeferral();
                try
                {
                    if (NeedsConsent() && risk.IsChecked != true)
                        throw new InvalidOperationException("Choose false for verified HTTPS, or explicitly accept the TLS risk.");
                    if (File.Exists(ManagerPaths.ConfigPath)) await _configService.ValidateSavedConfigurationAsync();
                    var current = await _configService.LoadAsync();
                    if (!string.Equals(current.ApplyFingerprint(), fingerprint, StringComparison.Ordinal))
                        throw new InvalidOperationException("Settings changed while setup was open. Cancel and reopen to review the latest values.");
                    FeatureConfiguration.ConfigureProxmox(current, new(token.Password, url.Text, node.Text, TlsValue()));
                    await _configService.SaveAsync(current);
                    App.Logger.Info("Guided Proxmox setup saved (credentials redacted)");
                }
                catch (Exception ex)
                {
                    args.Cancel = true; error.Message = ex.Message; error.IsOpen = true;
                    scroll.ChangeView(null, 0, null);
                    App.Logger.Error($"Proxmox setup save failed: {ex.GetType().Name}");
                }
                finally { deferral.Complete(); }
            }
            dialog.PrimaryButtonClick += async (_, args) => await SaveAsync(args);
            dialog.SecondaryButtonClick += async (_, args) => await SaveAsync(args);
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None) return;
            var applySucceeded = result == ContentDialogResult.Secondary && await App.MainWindow.ApplySettingsWithResultAsync();
            var saved = await _configService.LoadAsync();
            var applied = applySucceeded && saved.LastAppliedFingerprint == saved.ApplyFingerprint();
            ShowStatus(applied ? InfoBarSeverity.Success : result == ContentDialogResult.Secondary ? InfoBarSeverity.Warning : InfoBarSeverity.Informational,
                applied ? "Proxmox settings applied" : "Proxmox setup saved, not applied",
                applied ? "Check the existing system's page in Beszel Hub for guest data. No new hosts were created or API connectivity verified."
                    : "Use Apply settings after agent setup/update. Collection has not been verified.");

            void AddField(string name, FrameworkElement editor, string? hint = null)
            {
                var field = new StackPanel { Spacing = 4 };
                field.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(editor, name);
                field.Children.Add(editor);
                if (hint is not null) field.Children.Add(new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(field);
            }
        }
        catch (Exception ex)
        {
            App.Logger.Error($"Proxmox setup failed: {ex.GetType().Name}");
            ShowStatus(InfoBarSeverity.Error, "Proxmox setup could not be completed", ex is AgentConfigurationException ? ex.Message
                : "Check the manager log. Saved changes may still need Apply settings.");
        }
        finally { _busy = false; await RefreshSafelyAsync(); await RefreshPowerProfilesAsync(); }
    }
}
