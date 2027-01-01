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
            var otherPending = config.LastAppliedFingerprint != fingerprint
                || config.LastAppliedManagerTasksFingerprint != config.ManagerTasksFingerprint();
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
            tls.Items.Add(new ComboBoxItem { Content = "false — verify certificates", Tag = "false" });
            tls.Items.Add(new ComboBoxItem { Content = "true — skip verification", Tag = "true" });
            tls.Items.Add(new ComboBoxItem { Content = "Agent default (true)", Tag = "" });
            tls.SelectedIndex = original.InsecureTls switch { "false" => 0, "true" => 1, _ => original.Token.Length == 0 ? 0 : 2 };
            var risk = new CheckBox { Content = new TextBlock { Text = "I accept sending the API token without verified TLS.", FontSize = 12, TextWrapping = TextWrapping.Wrap }, Visibility = Visibility.Collapsed };
            var warning = new TextBlock { Text = "Certificate checks are off; the API token could be exposed.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            var certificateStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var error = new InfoBar { IsOpen = false, IsClosable = false, Severity = InfoBarSeverity.Error };
            string TlsValue() => (tls.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            bool NeedsConsent() => FeatureConfiguration.ProxmoxNeedsTlsConsent(token.Password, url.Text, TlsValue());
            void ShowRisk()
            {
                var visible = NeedsConsent() ? Visibility.Visible : Visibility.Collapsed;
                var clearing = original.Token.Length > 0 && string.IsNullOrWhiteSpace(token.Password);
                risk.Visibility = visible;
                warning.Visibility = clearing ? Visibility.Visible : visible;
                warning.Text = clearing ? "Saving with an empty token removes this Proxmox setup."
                    : "Certificate checks are off; the API token could be exposed.";
                risk.IsChecked = false;
                certificateStatus.Text = FeatureConfiguration.ProxmoxCertificateCheckSummary(url.Text, TlsValue());
            }
            token.PasswordChanged += (_, _) => ShowRisk();
            url.TextChanged += (_, _) => ShowRisk();
            tls.SelectionChanged += (_, _) => ShowRisk();
            ShowRisk();
            var panel = new StackPanel { Spacing = 10, MinWidth = 440 };
            panel.Children.Add(error);
            panel.Children.Add(Field("PROXMOX_URL", url));
            panel.Children.Add(Field("PROXMOX_TOKEN", token));
            panel.Children.Add(certificateStatus);
            var advanced = new StackPanel { Spacing = 10 };
            advanced.Children.Add(Field("PROXMOX_NODE", node));
            advanced.Children.Add(Field("PROXMOX_INSECURE_TLS", tls));
            panel.Children.Add(new Expander
            {
                Header = "Advanced", IsExpanded = false, Content = advanced,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            });
            // Risk and consent never live inside the collapsed Advanced section.
            panel.Children.Add(warning); panel.Children.Add(risk);
            if (!canApply) panel.Children.Add(new TextBlock
            {
                Text = "Agent 0.22+ required to apply.", FontSize = 12, TextWrapping = TextWrapping.Wrap,
            });
            var title = new Grid { ColumnSpacing = 12, MinWidth = 440 };
            title.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            title.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            title.Children.Add(new TextBlock { Text = "Proxmox", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var tutorial = new HyperlinkButton { Content = "Tutorial ↗", NavigateUri = new Uri("https://beszel.dev/guide/proxmox"), Padding = new Thickness(0), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tutorial, "Open official Proxmox tutorial");
            Grid.SetColumn(tutorial, 1); title.Children.Add(tutorial);
            var scroll = new ScrollViewer { Content = panel, MaxHeight = 460, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = title, PrimaryButtonText = "Save",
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
            var shouldApply = result == ContentDialogResult.Secondary;
            if (shouldApply && otherPending)
            {
                shouldApply = await new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "Apply all pending settings?",
                    Content = "This may restart the agent and includes other saved changes.",
                    PrimaryButtonText = "Apply", CloseButtonText = "Save only", DefaultButton = ContentDialogButton.Close,
                }.ShowAsync() == ContentDialogResult.Primary;
            }
            var applySucceeded = shouldApply && await App.MainWindow.ApplySettingsWithResultAsync();
            var saved = await _configService.LoadAsync();
            var applied = applySucceeded && saved.LastAppliedFingerprint == saved.ApplyFingerprint();
            ShowStatus(applied ? InfoBarSeverity.Success : shouldApply ? InfoBarSeverity.Warning : InfoBarSeverity.Informational,
                applied ? "Proxmox settings applied" : "Proxmox setup saved, not applied",
                applied ? "Check Beszel Hub for guest data." : "Apply when ready.");

            static StackPanel Field(string name, FrameworkElement editor)
            {
                var field = new StackPanel { Spacing = 4 };
                field.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(editor, name);
                field.Children.Add(editor);
                return field;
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
