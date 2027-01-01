using System.Text.Json;
using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace BeszelAgentManager.WinUI.Pages;

public sealed partial class EnvironmentPage : Page
{
    private static readonly EnvDefinition[] Definitions =
    [
        new("ALL_PROXY", "all_proxy", "SOCKS5 or SOCKS5H proxy for the outbound Hub WebSocket, for example socks5h://proxy.example.com:1080."),
        new("CA_CERT_FILE", "ca_cert_file", "Absolute local path to a PEM certificate file used to trust a private or self-signed Hub certificate."),
        new("DOCKER_HOST", "docker_host", "Points the agent at a specific Docker daemon endpoint."),
        new("DOCKER_IMAGE_CHECK", "docker_image_check", "Set to false to disable container image update checks and registry requests. Defaults to true."),
        new("DOCKER_STOPPED_CONTAINERS", "docker_stopped_containers", "Beszel 0.22+. Include stopped, exited and paused Docker containers. Default: false."),
        new("DOCKER_TIMEOUT", "docker_timeout", "Docker API timeout in Go duration format, for example 5s or 2100ms."),
        new("EXCLUDE_CONTAINERS", "exclude_containers", "Comma-separated container names or patterns to hide from monitoring."),
        new("EXCLUDE_SMART", "exclude_smart", "Disk names or patterns to skip during S.M.A.R.T. collection."),
        new("EXTRA_FILESYSTEMS", "extra_filesystems", "Additional filesystem paths the agent should collect usage for."),
        new("FILESYSTEM", "filesystem", "Overrides the root filesystem path used for disk statistics."),
        new("EXIT_ON_DNS_ERROR", "exit_on_dns_error", "Exits the agent when Hub DNS lookup fails. Do not combine with manager WebSocket offline backoff."),
        new("INTEL_GPU_DEVICE", "intel_gpu_device", "Device path used by intel_gpu_top for Intel GPU metrics."),
        new("NVML", "nvml", "Enables NVIDIA NVML GPU monitoring when set to true."),
        new("LHM", "lhm", "Enables LibreHardwareMonitor sensor collection on Windows. Requires PawnIO 2.0 or newer."),
        new("LOG_LEVEL", "log_level", "Controls agent verbosity, for example info, warn, or debug."),
        new("MEM_CALC", "mem_calc", "Changes how memory usage is calculated."),
        new("NETWORK", "network", "Changes network collection mode."),
        new("NICS", "nics", "Limits network monitoring to specific interface names."),
        new("PACKAGE_UPDATES_INTERVAL", "package_updates_interval", "Linux only. Package update check interval, for example 1h (default). Set to 0 to disable checks."),
        new("SENSORS", "sensors", "Selects which hardware sensors the agent reads."),
        new("SENSORS_TIMEOUT", "sensors_timeout", "Maximum time allowed for sensor collection, for example 5s."),
        new("PRIMARY_SENSOR", "primary_sensor", "Selects the primary temperature sensor shown in Beszel."),
        new("PROXMOX_TOKEN", "proxmox_token", "Beszel Hub and agent 0.22+. API token USER@REALM!TOKENID=SECRET enables Proxmox guest monitoring. Default: unset. Use read-only PVEAuditor permissions; value is hidden."),
        new("PROXMOX_URL", "proxmox_url", "Proxmox API address. Default: https://localhost:8006. For a remote node, use its HTTPS address and PROXMOX_INSECURE_TLS=false."),
        new("PROXMOX_NODE", "proxmox_node", "Proxmox node name to monitor. Default: auto-detected. Set explicitly when connecting through a cluster/load balancer."),
        new("PROXMOX_INSECURE_TLS", "proxmox_insecure_tls", "Default: true (upstream). true skips Proxmox certificate verification; false verifies it. Prefer false with a certificate trusted by Windows for a remote node."),
        new("SYS_SENSORS", "sys_sensors", "Path override for system sensor data."),
        new("SERVICE_PATTERNS", "service_patterns", "Service names or patterns to monitor."),
        new("SMART_DEVICES", "smart_devices", "Specific S.M.A.R.T. devices, optionally as device:type entries such as /dev/sda:sat."),
        new("SMART_DEVICES_SEPARATOR", "smart_devices_separator", "Separator used between SMART_DEVICES entries. Defaults to a comma."),
        new("SMART_INTERVAL", "smart_interval", "How often S.M.A.R.T. data is refreshed, for example 1h."),
        new("SYSTEM_NAME", "system_name", "Overrides the system name reported by the agent."),
        new("ZFS_INTERVAL", "zfs_interval", "ZFS pool detail refresh interval (scrub, vdevs, datasets), for example 1h. Not applicable to Windows."),
        new("SKIP_GPU", "skip_gpu", "Set to true to skip GPU metrics, including GPU temperature and fan sensors."),
        new("GPU_COLLECTOR", "gpu_collector", "Ordered collectors such as nvtop, nvml, intel_sysfs, intel_gpu_top, amd_sysfs, or rocm-smi."),
        new("DISABLE_SSH", "disable_ssh", "Disables the agent SSH server when set to true."),
        new("DISK_USAGE_CACHE", "disk_usage_cache", "Caches disk usage results for a duration, for example 10m."),
        new("SKIP_SYSTEMD", "skip_systemd", "Linux only. Set to true to skip systemd integration."),
        new("SKIP_SYSTEMD_LOGS", "skip_systemd_logs", "Linux only. Set to true to disable systemd journal log collection."),
        new("SKIP_WIFI", "skip_wifi", "Set to true to skip Wi-Fi signal collection. Windows uses the native WLAN API."),
    ];

    private readonly ConfigService _configService = new();
    private AgentConfig _config = new();
    private EnvDefinition _selectedDefinition = Definitions[0];

    public EnvironmentPage()
    {
        InitializeComponent();
        Loaded += EnvironmentPage_Loaded;
    }

    private async void EnvironmentPage_Loaded(object sender, RoutedEventArgs e)
    {
        SetSelectedDefinition(Definitions[0]);
        _config = await _configService.LoadAsync();
        RenderRows();
    }

    private void SelectEnvironmentButton_Click(object sender, RoutedEventArgs e)
    {
        var flyout = BuildEnvironmentFlyout();
        flyout.ShowAt(SelectEnvironmentButton);
    }

    private async void AddEnvironmentButton_Click(object sender, RoutedEventArgs e)
    {
        var name = _selectedDefinition.Name;
        if (_config.EnvActiveNames.Any(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)))
        {
            App.MainWindow.ShowActionStatus(
                InfoBarSeverity.Informational,
                "Environment already active",
                $"{name} is already listed.");
            return;
        }

        var value = _config.GetEnvironmentValue(_selectedDefinition.ConfigKey);
        if (!await App.MainWindow.EnsurePawnIoForEnvironmentAsync(new[] { $"{name}={value}" })) return;
        _config.EnvActiveNames.Add(name);
        await SaveAndReportAsync($"Environment variable added: {name}");
        RenderRows();
    }

    private void RenderRows()
    {
        EnvironmentListView.Items.Clear();

        var searchText = EnvironmentSearchBox?.Text?.Trim() ?? string.Empty;
        var rows = _configService.GetActiveEnvironmentRows(_config)
            .Where(row => MatchesSearch(row.Name, searchText))
            .OrderBy(static row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (rows.Count == 0)
        {
            EnvironmentListView.Items.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(searchText)
                    ? "No environment variables are active."
                    : "No active environment variables match your search.",
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            return;
        }

        foreach (var row in rows)
        {
            EnvironmentListView.Items.Add(CreateEnvironmentRow(row.Name, row.ConfigKey, row.Value));
        }
    }

    private void EnvironmentSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RenderRows();
    }

    private Grid CreateEnvironmentRow(string name, string configKey, string value)
    {
        var grid = new Grid
        {
            ColumnSpacing = 8,
            Height = 64,
            Margin = new Thickness(0, 0, 0, 3),
            Padding = new Thickness(6, 4, 6, 4),
            Tag = new EnvRowState(name, configKey),
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });

        var definition = FindDefinition(name);
        var labelPanel = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        labelPanel.Children.Add(new TextBlock
        {
            Text = $"{name}:",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        labelPanel.Children.Add(new TextBlock
        {
            Text = definition?.Description ?? "Custom environment variable.",
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            MaxLines = 2,
            TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
        });
        ToolTipService.SetToolTip(labelPanel, definition?.Description);
        var editButton = new Button
        {
            Content = "Edit",
            MinHeight = 28,
            Padding = new Thickness(10, 3, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var removeButton = new Button
        {
            Content = "Remove",
            MinHeight = 28,
            Padding = new Thickness(10, 3, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };

        FrameworkElement valueEditor;
        if (IsSensitiveEnvironmentName(name))
        {
            var password = new PasswordBox
            {
                Password = value, PasswordRevealMode = PasswordRevealMode.Hidden,
                IsEnabled = false, MinHeight = 28, VerticalAlignment = VerticalAlignment.Center,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(password, name);
            editButton.Click += async (_, _) =>
            {
                if (!password.IsEnabled)
                {
                    password.IsEnabled = true; editButton.Content = "Save"; password.Focus(FocusState.Programmatic);
                }
                else if (await SaveEnvironmentValueAsync((EnvRowState)grid.Tag, password.Password.Trim()))
                {
                    password.IsEnabled = false; editButton.Content = "Edit";
                }
            };
            valueEditor = password;
        }
        else
        {
            var textBox = new TextBox { Text = value, IsReadOnly = true, MinHeight = 28, VerticalAlignment = VerticalAlignment.Center };
            editButton.Click += async (_, _) => await EditEnvironmentRowAsync(grid, textBox, editButton);
            valueEditor = textBox;
        }
        removeButton.Click += async (_, _) => await RemoveEnvironmentRowAsync(grid);

        Grid.SetColumn(valueEditor, 1);
        Grid.SetColumn(editButton, 2);
        Grid.SetColumn(removeButton, 3);
        grid.Children.Add(labelPanel);
        grid.Children.Add(valueEditor);
        grid.Children.Add(editButton);
        grid.Children.Add(removeButton);
        return grid;
    }

    private async Task EditEnvironmentRowAsync(Grid row, TextBox textBox, Button editButton)
    {
        if (row.Tag is not EnvRowState state)
        {
            return;
        }

        if (textBox.IsReadOnly)
        {
            textBox.IsReadOnly = false;
            editButton.Content = "Save";
            textBox.Focus(FocusState.Programmatic);
            textBox.SelectionStart = textBox.Text.Length;
            return;
        }

        if (!await SaveEnvironmentValueAsync(state, textBox.Text.Trim())) return;
        textBox.IsReadOnly = true;
        editButton.Content = "Edit";
    }

    private async Task<bool> SaveEnvironmentValueAsync(EnvRowState state, string value)
    {
        var validation = PrivilegedConfigurationValidator.ValidateOptionalValue(state.Name, value);
        if (!validation.Success)
        {
            App.MainWindow.ShowActionStatus(InfoBarSeverity.Warning, "Check environment value", validation.Message);
            return false;
        }
        var before = GetEnvironmentValue(state);
        if (!await App.MainWindow.EnsurePawnIoForEnvironmentAsync(new[] { $"{state.Name}={value}" })) return false;
        SetEnvironmentValue(state, value);
        await SaveAndReportAsync(IsSensitiveEnvironmentName(state.Name)
            ? $"Environment variable {state.Name} changed (value redacted)"
            : $"Environment variable {state.Name}: {Format(before)} -> {Format(value)}");
        return true;
    }

    private async Task RemoveEnvironmentRowAsync(Grid row)
    {
        if (row.Tag is not EnvRowState state)
        {
            return;
        }

        _config.EnvActiveNames.RemoveAll(name => string.Equals(name, state.Name, StringComparison.OrdinalIgnoreCase));
        _config.EnvCustom.RemoveAll(item => string.Equals(item.Name, state.Name, StringComparison.OrdinalIgnoreCase));
        await SaveAndReportAsync($"Environment variable removed: {state.Name}");
        RenderRows();
    }

    private string GetEnvironmentValue(EnvRowState state)
    {
        var custom = _config.EnvCustom.FirstOrDefault(item => string.Equals(item.Name, state.Name, StringComparison.OrdinalIgnoreCase));
        return custom?.Value ?? _config.GetEnvironmentValue(state.ConfigKey);
    }

    private void SetEnvironmentValue(EnvRowState state, string value)
    {
        var custom = _config.EnvCustom.FirstOrDefault(item => string.Equals(item.Name, state.Name, StringComparison.OrdinalIgnoreCase));
        if (custom is not null)
        {
            custom.Value = value;
            return;
        }

        _config.ExtraFields[state.ConfigKey] = JsonSerializer.SerializeToElement(value, AppJsonContext.Default.String);
    }

    private async Task SaveAndReportAsync(string logMessage)
    {
        var persisted = await _configService.LoadAsync();
        _config.LastAppliedFingerprint = persisted.LastAppliedFingerprint;
        _config.LastAppliedAt = persisted.LastAppliedAt;
        _config.LastAppliedManagerTasksFingerprint = persisted.LastAppliedManagerTasksFingerprint;
        await _configService.SaveAsync(_config);
        App.Logger.Info(logMessage);
        App.MainWindow.ShowActionStatus(
            InfoBarSeverity.Informational,
            "Environment saved",
            "Apply settings when you are ready to restart the service with these environment changes.");
    }

    private static string Format(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "(empty)" : value;
    }

    private static bool IsSensitiveEnvironmentName(string name) =>
        AgentEnvironmentValue.IsSensitive(name);

    private Flyout BuildEnvironmentFlyout()
    {
        var optionsPanel = new StackPanel
        {
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var searchBox = new TextBox
        {
            MinHeight = 32,
            PlaceholderText = "Search name or description",
        };

        void RenderOptions()
        {
            optionsPanel.Children.Clear();
            var searchText = searchBox.Text.Trim();
            var matchingDefinitions = Definitions.Where(definition => MatchesSearch(definition, searchText)).ToList();
            foreach (var definition in matchingDefinitions)
            {
                var button = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10, 7, 10, 7),
                    Content = CreateEnvironmentOptionContent(definition),
                    Tag = definition,
                };
                button.Click += (_, _) =>
                {
                    SetSelectedDefinition(definition);
                    if (SelectEnvironmentButton.Flyout is FlyoutBase attachedFlyout)
                    {
                        attachedFlyout.Hide();
                    }
                };
                optionsPanel.Children.Add(button);
            }

            if (matchingDefinitions.Count == 0)
            {
                optionsPanel.Children.Add(new TextBlock
                {
                    Padding = new Thickness(10, 8, 10, 8),
                    Text = "No environment variables match your search.",
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                });
            }
        }

        searchBox.TextChanged += (_, _) => RenderOptions();
        RenderOptions();

        var scroller = new ScrollViewer
        {
            Content = optionsPanel,
            MaxHeight = 360,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var content = new StackPanel
        {
            Spacing = 8,
            Width = 520,
        };
        content.Children.Add(searchBox);
        content.Children.Add(scroller);

        var presenterStyle = new Style(typeof(FlyoutPresenter));
        presenterStyle.Setters.Add(new Setter(ScrollViewer.HorizontalScrollModeProperty, ScrollMode.Disabled));
        presenterStyle.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));

        var flyout = new Flyout
        {
            Content = content,
            Placement = FlyoutPlacementMode.Bottom,
            FlyoutPresenterStyle = presenterStyle,
        };
        SelectEnvironmentButton.Flyout = flyout;
        return flyout;
    }

    private static StackPanel CreateEnvironmentOptionContent(EnvDefinition definition)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock
        {
            Text = definition.Name,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(new TextBlock
        {
            Text = definition.Description,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            FontSize = 12,
            MaxLines = 1,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        return panel;
    }

    private void SetSelectedDefinition(EnvDefinition definition)
    {
        _selectedDefinition = definition;
        if (SelectedEnvironmentNameText is not null)
        {
            SelectedEnvironmentNameText.Text = definition.Name;
        }
    }

    private static EnvDefinition? FindDefinition(string name)
    {
        return Definitions.FirstOrDefault(definition => string.Equals(definition.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesSearch(string name, string searchText)
    {
        var definition = FindDefinition(name);
        return string.IsNullOrEmpty(searchText) ||
            name.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
            (definition?.Description.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static bool MatchesSearch(EnvDefinition definition, string searchText) =>
        string.IsNullOrEmpty(searchText) ||
        definition.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
        definition.Description.Contains(searchText, StringComparison.OrdinalIgnoreCase);

    private sealed record EnvDefinition(string Name, string ConfigKey, string Description);

    private sealed record EnvRowState(string Name, string ConfigKey);
}
