using BeszelAgentManager.Core;
using BeszelAgentManager.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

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
            PowerProfileSummaryText.Text = !status.Available ? "Unavailable" : status.Settings.Enabled ? $"On · {status.ActiveProfile}" : "Off";
            ToolTipService.SetToolTip(PowerProfileSummaryText, $"Power: {status.PowerSource}\n{status.Message}");
            PowerProfileMessageText.Text = status.Available ? "" : status.Message;
            PowerProfileMessageText.Visibility = status.Available ? Visibility.Collapsed : Visibility.Visible;
            ConfigurePowerProfilesButton.IsEnabled = status.Available && !_busy;
        }
        catch
        {
            PowerProfileSummaryText.Text = "Background service unavailable";
            PowerProfileMessageText.Text = "Repair the background service in Extra.";
            PowerProfileMessageText.Visibility = Visibility.Visible;
            ToolTipService.SetToolTip(PowerProfileSummaryText, null);
            ToolTipService.SetToolTip(PowerProfileMessageText, PowerProfileMessageText.Text);
            ConfigurePowerProfilesButton.IsEnabled = false;
        }
        finally { _readingPower = false; }
    }

    private async void ConfigurePowerProfilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = _editingPower = true;
        SetupProxmoxButton.IsEnabled = ConfigurePowerProfilesButton.IsEnabled = SetupTemperaturesButton.IsEnabled = SetupSmartButton.IsEnabled = false;
        try
        {
            var status = await _powerClient.GetPowerProfileStatusAsync();
            var draft = PowerProfilePolicy.Normalize(status.Settings);
            var enabled = new ToggleSwitch { IsOn = draft.Enabled, OnContent = "", OffContent = "", HorizontalAlignment = HorizontalAlignment.Right };
            AutomationProperties.SetName(enabled, "Automatic power profile switching");
            var heading = new Grid { ColumnSpacing = 12, MinWidth = 560 };
            heading.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            heading.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            heading.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            heading.Children.Add(new TextBlock { Text = "Power profiles", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(enabled, 1); heading.Children.Add(enabled);
            var help = new Button { Content = "?", MinWidth = 28, MinHeight = 28, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(help, "Power profile help");
            ToolTipService.SetToolTip(help, "Power profile help");
            help.Flyout = new Flyout
            {
                Content = new TextBlock
                {
                    FontSize = 12, MaxWidth = 360, TextWrapping = TextWrapping.Wrap,
                    Text = "Use normal (or blank) inherits your usual value. true/false are literal, including SKIP_* flags. Removing a row resets both columns.\n\n"
                        + "New rows have editable suggestions. Each profile allows 12 overrides. For SMART_DEVICES and NICS, Disabled stores an empty value. Durations use 4h or 10m.\n\n"
                        + "Changes wait for 30 seconds of stable power and may restart a running agent. Stopped agents stay stopped; other pending settings are not applied. Turning profiles off restores normal values.",
                },
            };
            Grid.SetColumn(help, 2); heading.Children.Add(help);
            var error = new InfoBar { Severity = InfoBarSeverity.Error, IsOpen = false, IsClosable = false };
            var pawnIoLink = new HyperlinkButton { Content = "Get PawnIO", NavigateUri = new Uri("https://pawnio.eu/"), Visibility = Visibility.Collapsed };
            var editor = BuildPowerProfileEditor(draft);
            var content = new StackPanel { Spacing = 8, MinWidth = 560 };
            content.Children.Add(error);
            content.Children.Add(editor.Content);
            content.Children.Add(pawnIoLink);
            var scroll = new ScrollViewer { Content = content, MaxHeight = 490, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = heading, PrimaryButtonText = "Save", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.None,
                Content = scroll,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 760d;
            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accent) && accent is Style accentStyle) dialog.PrimaryButtonStyle = accentStyle;
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                var deferral = args.GetDeferral();
                try
                {
                    draft.Enabled = enabled.IsOn;
                    if (editor.Validate() is { } validationError) throw new InvalidOperationException(validationError);
                    var validated = PowerProfilePolicy.Normalize(draft);
                    if (validated.Enabled && validated.Battery.Concat(validated.PluggedIn).Any(p => p.Key == "LHM" && p.Value == "true") && !PawnIoPrerequisite.IsInstalled())
                    {
                        pawnIoLink.Visibility = Visibility.Visible;
                        throw new InvalidOperationException("LHM requires PawnIO 2.0 or newer. Install the official signed driver, restart Windows if requested, then save again.");
                    }
                    App.Logger.Info("Power-profile settings save requested");
                    var saved = await _powerClient.ConfigurePowerProfilesAsync(validated, status.Revision);
                    ShowStatus(InfoBarSeverity.Informational, "Power profiles saved", saved.Message);
                }
                catch (Exception ex)
                {
                    App.Logger.Warning("Power-profile settings were not saved. Review the error in the editor.");
                    args.Cancel = true; error.Message = ex.Message; error.IsOpen = true;
                    scroll.ChangeView(null, 0, null);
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

    private sealed record PowerProfileForm(UIElement Content, Func<string?> Validate);

    private static PowerProfileForm BuildPowerProfileEditor(PowerProfileSettings settings)
    {
        var panel = new StackPanel { Spacing = 8 };
        var names = settings.Battery.Keys.Union(settings.PluggedIn.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        var validations = new List<Func<string?>>();
        var header = RowGrid();
        AddHeader("Variable", 0); AddHeader("On battery", 1); AddHeader("Plugged in", 2);
        void AddHeader(string text, int column)
        {
            var label = new TextBlock { Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            Grid.SetColumn(label, column); header.Children.Add(label);
        }
        var add = new Grid { ColumnSpacing = 8, Visibility = Visibility.Collapsed };
        add.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        add.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        add.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var picker = new ComboBox { PlaceholderText = "Choose an environment variable...", HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 300 };
        AutomationProperties.SetName(picker, "Environment variable to add to both power profiles");
        var button = new Button { Content = "Add", IsEnabled = false, MinHeight = 30, Padding = new Thickness(12, 3, 12, 3) };
        Grid.SetColumn(button, 1); add.Children.Add(picker); add.Children.Add(button);
        var addLauncher = new Button { Content = "+ Add variable", MinHeight = 30, Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left };
        var cancelAdd = new Button { Content = "×", Width = 30, MinWidth = 30, MinHeight = 30, Padding = new Thickness(4) };
        AutomationProperties.SetName(cancelAdd, "Cancel adding a variable"); ToolTipService.SetToolTip(cancelAdd, "Cancel adding a variable");
        Grid.SetColumn(cancelAdd, 2); add.Children.Add(cancelAdd);
        void ShowAdd(bool show)
        {
            add.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            addLauncher.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            if (show) { picker.Focus(FocusState.Programmatic); picker.IsDropDownOpen = true; }
            else addLauncher.Focus(FocusState.Programmatic);
        }
        addLauncher.Click += (_, _) => ShowAdd(true);
        cancelAdd.Click += (_, _) => ShowAdd(false);
        picker.SelectionChanged += (_, _) => button.IsEnabled = picker.SelectedItem is ComboBoxItem && names.Count < 24;
        var rows = new StackPanel { Spacing = 6 };
        var empty = new TextBlock { Text = "No overrides — normal settings are used.", FontSize = 13, Margin = new Thickness(0, 8, 0, 8) };
        panel.Children.Add(header);
        panel.Children.Add(empty);
        panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 260, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        panel.Children.Add(addLauncher);
        panel.Children.Add(add);
        button.Click += (_, _) =>
        {
            if (picker.SelectedItem is not ComboBoxItem { Tag: string name } || names.Contains(name, StringComparer.OrdinalIgnoreCase) || names.Count >= 24) return;
            names.Add(name); PowerProfilePresentation.AddSuggestions(settings, name);
            Render(); ShowAdd(false);
        };
        void Render()
        {
            rows.Children.Clear(); validations.Clear();
            empty.Visibility = names.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            header.Visibility = names.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var name in names.OrderBy(name => name, StringComparer.Ordinal).ToArray())
            {
                var row = RowGrid();
                var label = new TextBlock { Text = name, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(label);
                var battery = ValueEditor(name, settings.Battery, "On battery"); Grid.SetColumn(battery, 1); row.Children.Add(battery);
                var plugged = ValueEditor(name, settings.PluggedIn, "Plugged in"); Grid.SetColumn(plugged, 2); row.Children.Add(plugged);
                var remove = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 }, Width = 30, MinWidth = 30, MinHeight = 30, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
                var removeLabel = "Remove " + name + " from both profiles";
                ToolTipService.SetToolTip(remove, removeLabel); AutomationProperties.SetName(remove, removeLabel);
                remove.Click += (_, _) => { settings.Battery.Remove(name); settings.PluggedIn.Remove(name); names.Remove(name); Render(); };
                Grid.SetColumn(remove, 3); row.Children.Add(remove); rows.Children.Add(row);
            }
            picker.Items.Clear();
            foreach (var name in PowerProfilePresentation.Available(names))
            {
                var item = new ComboBoxItem { Content = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 }, Tag = name };
                picker.Items.Add(item);
            }
            picker.SelectedIndex = -1; button.IsEnabled = false;
            addLauncher.IsEnabled = picker.Items.Count > 0 && names.Count < 24;
        }

        FrameworkElement ValueEditor(string name, Dictionary<string, string> values, string source)
        {
            values.TryGetValue(name, out var value);
            var accessibleName = name + " — " + source;
            if (PowerProfilePresentation.IsBoolean(name) || name == "LOG_LEVEL")
            {
                var choices = PowerProfilePresentation.IsBoolean(name) ? new[] { PowerProfilePresentation.Normal, PowerProfilePresentation.True, PowerProfilePresentation.False }
                    : new[] { PowerProfilePresentation.Normal, "debug", "info", "warn", "error" };
                var selected = PowerProfilePresentation.IsBoolean(name) ? PowerProfilePresentation.BooleanChoice(value) : value ?? PowerProfilePresentation.Normal;
                var select = Choice(choices, selected); AutomationProperties.SetName(select, accessibleName);
                select.SelectionChanged += (_, _) =>
                {
                    if (select.SelectedItem is not string choice) return;
                    var raw = PowerProfilePresentation.IsBoolean(name) ? PowerProfilePresentation.BooleanValue(choice) : choice == PowerProfilePresentation.Normal ? null : choice;
                    if (raw is null) values.Remove(name); else values[name] = raw;
                };
                return select;
            }
            var text = new TextBox { Text = value ?? "", MaxLength = 256, FontSize = 13, MinWidth = 0, MinHeight = 30, Padding = new Thickness(6, 3, 6, 3), PlaceholderText = "Use normal" };
            AutomationProperties.SetName(text, accessibleName);
            if (name is "SMART_DEVICES" or "NICS")
            {
                var mode = Choice([PowerProfilePresentation.Normal, "Disabled", "Custom"], value is null ? PowerProfilePresentation.Normal : value.Length == 0 ? "Disabled" : "Custom");
                AutomationProperties.SetName(mode, accessibleName + " mode");
                text.PlaceholderText = name == "NICS" ? "Interface names" : "Device list";
                var cell = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                cell.Children.Add(mode); cell.Children.Add(text);
                void Update()
                {
                    text.Visibility = mode.SelectedItem as string == "Custom" ? Visibility.Visible : Visibility.Collapsed;
                    switch (mode.SelectedItem as string)
                    {
                        case "Disabled": values[name] = ""; break;
                        case "Custom" when !string.IsNullOrWhiteSpace(text.Text): values[name] = text.Text; break;
                        default: values.Remove(name); break;
                    }
                }
                mode.SelectionChanged += (_, _) => Update(); text.TextChanged += (_, _) => Update();
                text.Visibility = value is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
                validations.Add(() => mode.SelectedItem as string == "Custom" && string.IsNullOrWhiteSpace(text.Text) ? $"Enter a custom value for {name} ({source}), or choose Disabled / Use normal." : null);
                return cell;
            }
            text.TextChanged += (_, _) => { if (string.IsNullOrWhiteSpace(text.Text)) values.Remove(name); else values[name] = text.Text; };
            ToolTipService.SetToolTip(text, "Blank uses normal settings. Durations can use values such as 4h or 10m.");
            return text;
        }

        Render(); return new(panel, () => validations.Select(validate => validate()).FirstOrDefault(error => error is not null));

        static Grid RowGrid()
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1.6, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(30) });
            return row;
        }
        static ComboBox Choice(string[] choices, string selected) => new()
        {
            ItemsSource = choices, SelectedIndex = Array.IndexOf(choices, selected), MinWidth = 0, MinHeight = 30, FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
