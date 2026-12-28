using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class SettingsView
{
    private void InitializeApplication()
    {
        var settings = _session.Settings;
        Label("ApplicationTitle", UiText.SettingsApplicationTab);
        Label("AutomaticTitle", UiText.SettingsProfilesTab);
        InitializeSwitch("AutoStart", UiText.SettingsAutoStart, UiText.SettingsAutoStartHint, settings.AutoStart);
        InitializeSwitch("ShowDevices", UiText.SettingsShowDevicesInTray, UiText.SettingsShowDevicesInTrayHint,
            settings.ShowDevicesInTray);
        InitializeSwitch("AutoSelect", UiText.SettingsAutoProfile, UiText.SettingsAutoProfileHint,
            settings.AutomaticProfileSelection);
        Find<X.ToggleSwitch>("AutoSelect").Toggled += (_, _) => RefreshApplication();
        RefreshApplication();

        if (_updatesManagedByPackage)
        {
            return;
        }

        Label("UpdatesTitle", UiText.SettingsUpdatesTab);
        Label("UpdateTitle", UiText.SettingsUpdateOptions);
        InitializeSwitch("AutoCheck", UiText.SettingsCheckForUpdates, UiText.SettingsUpdateScheduleDescription,
            settings.CheckForUpdatesAutomatically);
        Label("ChannelLabel", UiText.SettingsUpdateChannel);
        Label("ChannelHint", UiText.SettingsChannelHint);
        var channel = Find<X.ComboBox>("Channel");
        AutomationProperties.SetName(channel, UiText.SettingsUpdateChannel);
        AutomationProperties.SetHelpText(channel, UiText.SettingsChannelHint);
        channel.Items.Add(UiText.SettingsUpdateChannelStable);
        channel.Items.Add(UiText.SettingsUpdateChannelPreview);
        channel.SelectedIndex = settings.UpdateChannel == ApplicationUpdateChannel.Preview ? 1 : 0;

        var check = Find<X.Button>("CheckUpdates");
        check.Content = UiText.SettingsCheckForUpdatesNow;
        AutomationProperties.SetName(check, UiText.SettingsCheckForUpdatesNow);
        AutomationProperties.SetLiveSetting(Find<X.TextBlock>("UpdateStatus"), AutomationLiveSetting.Polite);
        check.Click += async (_, _) => await CheckForUpdatesAsync();
        channel.SelectionChanged += (_, _) =>
        {
            if (!_disposed && check.IsEnabled)
            {
                Show("UpdateStatus", false);
                Show("UpToDate", false);
            }
        };
    }

    private void InitializeSwitch(string name, string label, string hint, bool value)
    {
        Label(name + "Label", label);
        Label(name + "Hint", hint);
        var toggle = Find<X.ToggleSwitch>(name);
        AutomationProperties.SetName(toggle, label);
        AutomationProperties.SetHelpText(toggle, hint);
        toggle.IsOn = value;
    }

    private void RefreshApplication()
    {
        var automatic = Find<X.ToggleSwitch>("AutoSelect").IsOn;
        Show("AutoNote", automatic);
        if (!automatic)
        {
            return;
        }

        var network = _session.CurrentNetwork;
        if (network is null || !Guid.TryParse(network.NetworkId, out _))
        {
            Label("AutoNote", UiText.SettingsCurrentNetworkUnavailable);
            return;
        }

        var name = string.IsNullOrWhiteSpace(network.NetworkName) ? UiText.SettingsCurrent : network.NetworkName;
        var profile = _session.Settings.FindProfileForNetwork(network.NetworkId);
        Label("AutoNote", $"{name} → {profile?.Name ?? UiText.SettingsNoBinding}");
    }

    private void CommitApplication()
    {
        var settings = _session.Settings;
        settings.AutoStart = Find<X.ToggleSwitch>("AutoStart").IsOn;
        settings.ShowDevicesInTray = Find<X.ToggleSwitch>("ShowDevices").IsOn;
        settings.AutomaticProfileSelection = Find<X.ToggleSwitch>("AutoSelect").IsOn;
        if (!_updatesManagedByPackage)
        {
            settings.CheckForUpdatesAutomatically = Find<X.ToggleSwitch>("AutoCheck").IsOn;
            settings.UpdateChannel = SelectedUpdateChannel;
        }
    }

    private ApplicationUpdateChannel SelectedUpdateChannel =>
        Find<X.ComboBox>("Channel").SelectedIndex == 1
            ? ApplicationUpdateChannel.Preview
            : ApplicationUpdateChannel.Stable;

    private async Task CheckForUpdatesAsync()
    {
        var check = Find<X.Button>("CheckUpdates");
        var channel = Find<X.ComboBox>("Channel");
        if (!check.IsEnabled || channel.SelectedIndex < 0)
        {
            return;
        }

        var cancellation = _updateCheckCancellation.Token;
        check.IsEnabled = false;
        channel.IsEnabled = false;
        Label("UpdateStatus", UiText.SettingsUpdateCheckInProgress);
        Show("UpToDate", false);
        Show("UpdateStatus", true);

        ApplicationUpdateCheckResult result;
        try
        {
            result = await _checkForUpdates(SelectedUpdateChannel, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            result = ApplicationUpdateCheckResult.Failed;
        }

        if (cancellation.IsCancellationRequested) return;
        OnUiThread(() =>
        {
            Show("UpToDate", result == ApplicationUpdateCheckResult.UpToDate);
            Label("UpdateStatus", result switch
            {
                ApplicationUpdateCheckResult.UpToDate => UiText.SettingsUpdateUpToDate,
                ApplicationUpdateCheckResult.UpdateScheduled => UiText.SettingsUpdateReady,
                ApplicationUpdateCheckResult.ManagedByPackage => UiText.SettingsStoreUpdatesDescription,
                ApplicationUpdateCheckResult.NotPackaged => UiText.SettingsUpdateCheckUnavailable,
                _ => UiText.SettingsUpdateCheckFailed
            });
            channel.IsEnabled = true;
            check.IsEnabled = result != ApplicationUpdateCheckResult.UpdateScheduled;
        });
    }
}
