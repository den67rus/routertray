using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using X = Microsoft.UI.Xaml.Controls;
using Button = Microsoft.UI.Xaml.Controls.Button;
using TextBlock = Microsoft.UI.Xaml.Controls.TextBlock;

namespace RouterTray;

internal sealed partial class TrayMenuView
{
    private TrayMenuState? _deviceState;
    private bool _resettingSearch;
    private Button? _homeSource;
    private Button? _listSource;

    private void InitializeDevices()
    {
        Find<TextBlock>("AllLabel").Text = UiText.TrayAllDevices;
        Find<TextBlock>("HintTitle").Text = UiText.TrayPinHintTitle;
        Find<TextBlock>("HintText").Text = UiText.TrayPinHintText;
        Wire(Find<Button>("DismissPinHint"), new(TrayCommand.DismissPinHint, UiText.AboutOk));
        Wire(Find<Button>("AllDevices"), new(TrayCommand.AllDevices, UiText.TrayAllDevices));
        Wire(Find<Button>("Back"), new(TrayCommand.Back, UiText.TrayBack));
        Wire(Find<Button>("RefreshDevices"), new(TrayCommand.RefreshDevices, UiText.TrayRefresh));
        Find<Button>("PagePin").Click += DeviceClick;
        var search = Find<X.TextBox>("Query");
        search.PlaceholderText = UiText.TraySearchDevices;
        AutomationProperties.SetName(search, UiText.TraySearchDevices);
        search.TextChanged += (_, _) =>
        {
            if (!_resettingSearch && _layout?.Page is { Target: null } page && _deviceState != null)
            {
                ShowPage(_deviceState, page);
                Find<X.ScrollViewer>("DeviceScroll").ChangeView(null, 0, null, true);
            }
        };
    }

    private void Wire(Button button, TrayItem command)
    {
        if (button.Tag == null) button.Click += DeviceClick;
        button.Tag = command;
        button.IsEnabled = command.Enabled;
        AutomationProperties.SetName(button, command.Caption);
        X.ToolTipService.SetToolTip(button, command.Caption);
    }

    private void DeviceClick(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: TrayItem item } source) return;
        if (item.Command == TrayCommand.DismissPinHint)
            Find<Button>("AllDevices").Focus(source.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Pointer);
        if (item.Command is TrayCommand.AllDevices or TrayCommand.Device)
        {
            if (_layout?.Page == null) _homeSource = source;
            else _listSource = source;
        }
        Invoked?.Invoke(item);
    }

    private T Template<T>(string key) where T : FrameworkElement =>
        (T)((DataTemplate)Root.Resources[key]).LoadContent();

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void SetHintLayout(bool compact)
    {
        var hint = Find<X.Grid>("PinHint");
        hint.Margin = compact ? new Thickness(12, 0, 12, 0) : new Thickness(12, 4, 12, 4);
        hint.Padding = compact ? new Thickness(9, 0, 4, 0) : new Thickness(9, 8, 4, 9);
        Find<TextBlock>("HintTitle").Visibility = VisibleIf(!compact);
        var pin = Find<X.FontIcon>("HintPin");
        var close = Find<Button>("DismissPinHint");
        pin.VerticalAlignment = close.VerticalAlignment = compact ? VerticalAlignment.Center : VerticalAlignment.Top;
        pin.Margin = compact ? new Thickness(0) : new Thickness(0, 2, 0, 0);
        close.Margin = compact ? new Thickness(0) : new Thickness(0, -4, 0, 0);
    }

    // Rebind existing containers in place. Clearing a scrollable panel resets its extent
    // and can move focus to a different control while an async refresh is completing.
    private T RowAt<T>(X.StackPanel host, int index, string template) where T : FrameworkElement
    {
        if (index < host.Children.Count) return (T)host.Children[index];
        var row = Template<T>(template);
        host.Children.Add(row);
        return row;
    }

    private static void TrimRows(X.StackPanel host, int count)
    {
        while (host.Children.Count > count) host.Children.RemoveAt(host.Children.Count - 1);
    }

    private void UpdateDevices(TrayMenuState state, TrayMenuLayout layout, TrayMenuLayout? previous, bool opening)
    {
        var page = layout.Page;
        bool navigation = opening || page != previous?.Page;
        var oldState = _deviceState;
        _deviceState = state;
        var home = Find<X.ScrollViewer>("Home");
        var query = Find<X.TextBox>("Query");
        home.Visibility = VisibleIf(page == null);
        Find<X.Grid>("DevicePage").Visibility = VisibleIf(page != null);
        Find<X.Grid>("DeviceSection").Visibility = VisibleIf(state.ShowDeviceSection);
        Find<Button>("AllDevices").IsEnabled = state.CanBrowse;
        if (opening || layout.CompactPinHint != previous?.CompactPinHint)
            SetHintLayout(layout.CompactPinHint);
        Find<X.Grid>("PinHint").Visibility = VisibleIf(layout.ShowPinHint);
        if (opening || oldState?.ProfileId != state.ProfileId || oldState?.ShowDeviceSection != state.ShowDeviceSection)
        {
            _homeSource = _listSource = null;
            home.ChangeView(null, 0, null, true);
        }
        if (navigation && (opening || page == null || previous?.Page == null))
        {
            _resettingSearch = true;
            query.Text = "";
            _resettingSearch = false;
        }
        if (page != null)
        {
            if (navigation || oldState != state)
            {
                ShowPage(state, page);
                if (navigation)
                {
                    if (page.Target == null && previous?.Page?.Target != null)
                    {
                        (_listSource ?? Find<Button>("Back")).Focus(FocusState.Pointer);
                        _listSource = null;
                    }
                    else
                    {
                        Find<X.ScrollViewer>(page.Target == null ? "DeviceScroll" : "PolicyScroll")
                            .ChangeView(null, 0, null, true);
                        Find<Button>("Back").Focus(FocusState.Pointer);
                    }
                }
            }
            return;
        }

        if (navigation || previous == null || !layout.Pinned.SequenceEqual(previous.Pinned) ||
            state.CanBrowse != oldState?.CanBrowse)
        {
            var host = Find<X.StackPanel>("Pinned");
            for (int index = 0; index < layout.Pinned.Count; index++)
            {
                var row = layout.Pinned[index];
                var button = RowAt<Button>(host, index, "PinnedDevice");
                var command = new TrayItem(TrayCommand.Device, row.Name, Value: row.Policy,
                    Enabled: state.CanBrowse, Target: row.Target);
                if (button.Tag is TrayItem existing && existing == command) continue;
                button.TabIndex = 9 + index;
                ((X.FontIcon)button.FindName("Kind")).Glyph = row.Icon;
                ((TextBlock)button.FindName("NameLabel")).Text = row.Name;
                ((TextBlock)button.FindName("Value")).Text = row.Policy;
                Wire(button, command);
                if (button.ContextFlyout == null)
                {
                    var menu = new X.MenuFlyout { ShouldConstrainToRootBounds = false };
                    var unpin = new X.MenuFlyoutItem { Text = UiText.TrayUnpin };
                    unpin.Click += (_, _) =>
                    {
                        if (button.Tag is TrayItem { Target: { } target })
                            Invoked?.Invoke(new TrayItem(TrayCommand.Unpin, UiText.TrayUnpin, Target: target));
                    };
                    menu.Items.Add(unpin);
                    button.ContextFlyout = menu;
                }
            }
            TrimRows(host, layout.Pinned.Count);
            if (!opening && navigation)
            {
                if (_homeSource?.Focus(FocusState.Pointer) != true) FocusHeader();
                _homeSource = _listSource = null;
            }
        }
    }

    private void ShowPage(TrayMenuState state, TrayItem page)
    {
        bool listing = page.Target == null;
        var rows = Find<X.StackPanel>(listing ? "DeviceRows" : "PolicyRows");
        var query = Find<X.TextBox>("Query");
        var title = Find<TextBlock>("DeviceTitle");
        var address = Find<TextBlock>("DeviceAddress");
        var pin = Find<Button>("PagePin");
        var devices = state.Devices;
        bool busy = devices == null || devices.Loading || devices.ApplyingMac != null;
        bool failed = devices?.Failed == true;
        var progress = Find<X.ProgressBar>("Activity");
        var refresh = Find<Button>("RefreshDevices");
        int count = 0;
        query.Visibility = Find<X.ScrollViewer>("DeviceScroll").Visibility = VisibleIf(listing);
        address.Visibility = Find<X.ScrollViewer>("PolicyScroll").Visibility = VisibleIf(!listing);
        var message = failed ? UiText.TrayDevicesFailed : null;
        if (page.Target is { } target)
        {
            var row = state.DeviceRows().FirstOrDefault(r => r.Target == target);
            var device = state.FindDevice(target);
            title.Text = row?.Name ?? page.Text;
            address.Text = row?.Address ?? target.MacAddress;
            X.ToolTipService.SetToolTip(address, address.Text);
            pin.Visibility = VisibleIf(row != null);
            if (row != null)
            {
                SetPin(pin, row);
            }
            if (devices?.ApplyingMac != null) message = UiText.TrayApplying;
            else if (devices?.FailedMac == target.MacAddress) message = UiText.TrayDevicePolicyFailed;
            else if (device?.Permitted == false) message = UiText.TrayDeviceBlocked;
            else if (!failed && !busy)
            {
                if (device == null) message = UiText.TrayDeviceMissing;
                else if (devices?.PolicyLoadFailed == true || state.Policies.State == PolicyMenuLoadState.Failed)
                    message = UiText.PoliciesLoadFailedMenu;
                else if (state.Policies.State == PolicyMenuLoadState.Loading)
                {
                    message = UiText.Loading;
                    busy = true;
                }
                else if (device.PolicyId == null) message = UiText.TrayPolicyUnknown;
            }
            foreach (var policy in state.DevicePolicies(target, includeDisabled: true))
            {
                var button = RowAt<Button>(rows, count++, "DevicePolicy");
                if (button.Tag is TrayItem existing && existing == policy) continue;
                var label = (TextBlock)button.FindName("Label");
                label.Text = policy.Text;
                label.FontWeight = policy.Selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
                ((X.FontIcon)button.FindName("Check")).Visibility = VisibleIf(policy.Selected);
                button.TabIndex = 3 + count;
                Wire(button, policy);
                button.IsTabStop = !policy.Selected;
            }
        }
        else
        {
            pin.Visibility = Visibility.Collapsed;
            title.Text = UiText.TrayAllDevices;
            // Pinning a device must not move the next row underneath the pointer.
            var visibleRows = busy && devices?.Items.Count is null or 0 ? [] : state.DeviceRows();
            foreach (var row in visibleRows.Where(r => r.Matches(query.Text))
                         .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Target.MacAddress))
            {
                var control = RowAt<X.Grid>(rows, count++, "DeviceRow");
                var open = (Button)control.FindName("Open");
                if (control.Tag is DeviceRow previous && previous == row) continue;
                control.Tag = row;
                ((X.Border)control.FindName("PinnedMarker")).Visibility = VisibleIf(row.Pinned);
                var toggle = (Button)control.FindName("TogglePin");
                open.TabIndex = 4 + 2 * (count - 1);
                toggle.TabIndex = open.TabIndex + 1;
                ((X.FontIcon)control.FindName("Kind")).Glyph = row.Icon;
                ((TextBlock)control.FindName("NameLabel")).Text = row.Name;
                var details = (TextBlock)control.FindName("Detail");
                details.Text = row.IpAddress ?? row.Target.MacAddress;
                ((TextBlock)control.FindName("Value")).Text = row.Policy;
                Wire(open, new(TrayCommand.Device, row.Name, Target: row.Target));
                var caption = $"{row.Name} — {row.Address} — {row.Policy}";
                X.ToolTipService.SetToolTip(open, caption);
                AutomationProperties.SetName(open, caption);
                if (toggle.Tag == null) toggle.Click += DeviceClick;
                SetPin(toggle, row);
            }
            if (count == 0 && !busy && !failed)
                message = string.IsNullOrWhiteSpace(query.Text) ? UiText.TrayDevicesEmpty : UiText.TrayNoMatches;
        }
        TrimRows(rows, count);
        if (busy && count == 0) message ??= UiText.Loading;
        X.ToolTipService.SetToolTip(title, title.Text);
        refresh.IsEnabled = !busy;
        var refreshText = failed || devices?.FailedMac != null ? UiText.TrayRetry : UiText.TrayRefresh;
        X.ToolTipService.SetToolTip(refresh, refreshText);
        AutomationProperties.SetName(refresh, refreshText);
        progress.IsIndeterminate = busy;
        progress.Visibility = VisibleIf(busy);
        var status = Find<TextBlock>("DeviceMessage");
        status.Text = message ?? "";
        status.Visibility = VisibleIf(status.Text.Length != 0);
    }

    private void SetPin(Button button, DeviceRow row)
    {
        var command = row.PinCommand;
        AutomationProperties.SetName(button, $"{command.Text} — {row.Name}");
        if (command.Equals(button.Tag)) return;
        button.Tag = command;
        button.Content = row.Pinned ? Template<X.FontIcon>("ActivePin") : new X.FontIcon { Glyph = "\uE718", FontSize = 16 };
        X.ToolTipService.SetToolTip(button, command.Text);
    }
}
