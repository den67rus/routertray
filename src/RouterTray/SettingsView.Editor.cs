using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class SettingsView
{
    private bool _loading;
    private Uri? _setupPage;
    private int _lookupVersion;

    private void InitializeEditor()
    {
        var rename = Find<X.Button>("Rename");
        Describe(rename, UiText.SettingsRename);
        rename.Click += (_, _) => EditName();
        var more = Find<X.Button>("More");
        Describe(more, UiText.SettingsMore);
        var options = new X.MenuFlyout();
        _remove.Click += (_, _) => Post(RemoveProfile);
        options.Items.Add(_remove);
        more.Flyout = options;
        Describe(Find<X.HyperlinkButton>("Wizard"), UiText.SettingsOpenWizard);
        Label("WizardLabel", UiText.SettingsOpenWizard);
        Find<X.HyperlinkButton>("Wizard").Click += (_, _) => Post(OpenWizard);

        var name = Find<X.TextBox>("ProfileName");
        name.Header = UiText.SettingsProfileName;
        name.TextChanging += (_, _) =>
        {
            if (_loading) return;
            _session.Editing.Name = name.Text;
            UpdateHeading();
            if (_profiles.SelectedItem is X.Grid row) RefreshRow(row);
        };

        var endpoint = Find<X.TextBox>("Endpoint");
        endpoint.Header = UiText.SetupReviewAddress;
        endpoint.TextChanging += (_, _) =>
        {
            if (_loading) return;
            CommitAddress(endpoint.Text);
            CancelLookup();
            UpdateAddressHint();
        };
        var retry = Find<X.HyperlinkButton>("Retry");
        retry.Click += (_, _) => StartLookup();
        var configure = Find<X.HyperlinkButton>("Configure");
        configure.Content = UiText.TokenHttpsConfigure;
        configure.Click += (_, _) => TokenHttpsActions.OpenSettings(_owner, _setupPage);

        Label("AuthTitle", UiText.SettingsAuthMode);
        Label("TokenLabel", UiText.SettingsAuthModeAccessToken);
        Label("PasswordLabel", UiText.SettingsAuthModePassword);
        Label("TokenHint", UiText.SetupTokenStored);
        Find<ToggleButton>("TokenMode").Click += (_, _) => SelectMode(RouterAuthMode.AccessToken);
        Find<ToggleButton>("PasswordMode").Click += (_, _) => SelectMode(RouterAuthMode.Password);
        Find<X.TextBox>("Login").Header = UiText.SettingsLogin;
        Find<X.PasswordBox>("Password").Header = UiText.SettingsPassword;
        var token = Find<X.PasswordBox>("Token");
        token.Header = UiText.SetupTokenLabel;
        Label("PasteLabel", UiText.SetupPaste);
        Find<X.Button>("Paste").Click += (_, _) =>
        {
            token.Focus(FocusState.Programmatic);
            token.SelectAll();
            token.PasteFromClipboard();
        };
        Label("NetworksTitle", UiText.SettingsNetworks);
    }

    // PasswordChanged may arrive after a profile switch. Read the editor synchronously
    // before validating or leaving the profile instead of routing queued secret changes.
    private void CommitEditor()
    {
        var profile = _session.Editing;
        profile.Name = Find<X.TextBox>("ProfileName").Text;
        CommitAddress(Find<X.TextBox>("Endpoint").Text);
        profile.Login = Find<X.TextBox>("Login").Text;
        profile.Password = Find<X.PasswordBox>("Password").Password;
    }

    private void CommitAddress(string address)
    {
        var editor = Find<X.PasswordBox>("Token");
        var pending = editor.Password;
        _session.EditRouterAddress(address, pending);
        if (_session.Editing.AccessToken != pending)
        {
            editor.Password = string.Empty;
        }
    }

    private void LoadEditor()
    {
        _loading = true;
        try
        {
            var profile = _session.Editing;
            var draft = _session.IsDraft;
            _notice.IsOpen = false;
            _save.Content = draft ? UiText.SettingsAdd : UiText.SettingsSave;
            _remove.IsEnabled = _session.Settings.Profiles.Count > 1;
            Show("Wizard", draft);
            Show("More", !draft);
            Show("Rename", !draft);
            Show("ProfileName", draft);
            UpdateHeading();
            Find<X.TextBox>("ProfileName").Text = profile.Name;
            Find<X.TextBox>("Endpoint").Text = profile.RouterUrl;
            Find<X.TextBox>("Login").Text = profile.Login;
            Find<X.PasswordBox>("Password").Password = profile.Password;
            Find<X.PasswordBox>("Token").Password = profile.AccessToken;
            RefreshNetworks();
            SelectMode(profile.AuthMode);
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateHeading()
    {
        var heading = Find<X.TextBlock>("Heading");
        heading.Text = _session.IsDraft ? UiText.SettingsNewProfile : DisplayName(_session.Editing);
        X.ToolTipService.SetToolTip(heading, heading.Text);
    }

    private void EditName()
    {
        Show("ProfileName", true);
        var name = Find<X.TextBox>("ProfileName");
        name.Focus(FocusState.Programmatic);
        name.SelectAll();
        name.StartBringIntoView();
    }

    private void SelectMode(RouterAuthMode mode)
    {
        CancelLookup();
        _session.Editing.AuthMode = mode;
        var token = mode == RouterAuthMode.AccessToken;
        Find<ToggleButton>("PasswordMode").IsChecked = !token;
        Find<ToggleButton>("TokenMode").IsChecked = token;
        Show("LoginFields", !token);
        Show("TokenFields", token);
        Find<X.TextBox>("Endpoint").PlaceholderText = token ? AppSettings.TokenRouterUrlExample : AppSettings.RouterUrlExample;
        UpdateAddressHint();
        // A manual draft may target another network. Only look up its address on request.
        if (!_session.IsDraft && token && string.IsNullOrWhiteSpace(_session.Editing.RouterUrl))
        {
            StartLookup();
        }
    }

    private void UpdateAddressHint()
    {
        var profile = _session.Editing;
        var token = profile.AuthMode == RouterAuthMode.AccessToken;
        var valid = RouterEndpoint.IsValidForAuthMode(profile.RouterUrl, profile.AuthMode);
        Find<X.PasswordBox>("Token").IsEnabled = token && valid;
        Find<X.Button>("Paste").IsEnabled = token && valid;
        _setupPage = null;
        Show("Help", !token || !valid);
        Label("Help", token ? UiText.TokenHttpsRequiredMessage : UiText.SettingsRouterUrlHint);
        Show("Configure", false);
        Find<X.HyperlinkButton>("Retry").Content = UiText.SetupFindAutomatically;
        Show("LookupActions", token && string.IsNullOrWhiteSpace(profile.RouterUrl));
    }

    private void CancelLookup()
    {
        _lookupVersion++;
        _lookup.Cancel();
        _save.IsEnabled = true;
    }

    private void StartLookup()
    {
        var profile = _session.Editing;
        if (profile.AuthMode != RouterAuthMode.AccessToken || !string.IsNullOrWhiteSpace(profile.RouterUrl))
        {
            return;
        }

        _save.IsEnabled = false;
        Show("LookupActions", false);
        Show("Help", true);
        Label("Help", UiText.TokenHttpsSearching);
        var version = ++_lookupVersion;
        _ = _lookup.RunAsync(profile.PreferredInterfaceId, profile.Networks.Select(n => n.NetworkId).ToArray(), result => OnUiThread(() =>
        {
            if (version != _lookupVersion || _session.Editing != profile) return;
            _save.IsEnabled = true;
            if (result.Endpoint is { } found)
            {
                Find<X.TextBox>("Endpoint").Text = found.AbsoluteUri;
                Show("Help", true);
                Label("Help", UiText.TokenHttpsFound(found.AbsoluteUri));
            }
            else
            {
                _setupPage = result.SetupPage;
                Label("Help", _setupPage == null ? UiText.TokenHttpsCheckFailedMessage :
                    UiText.TokenHttpsNotFound(result.DnsServiceName));
                Show("Configure", _setupPage != null);
                Find<X.HyperlinkButton>("Retry").Content = UiText.TokenHttpsRetry;
                Show("LookupActions", true);
            }
        }));
    }

    private bool IsCurrent(RouterNetworkBinding binding) =>
        string.Equals(binding.NetworkId, _session.CurrentNetwork?.NetworkId, StringComparison.OrdinalIgnoreCase);

    private static string NetworkName(RouterNetworkBinding binding) =>
        string.IsNullOrWhiteSpace(binding.NetworkName) ? binding.NetworkId : binding.NetworkName;

    private void RefreshNetworks()
    {
        var panel = Find<X.StackPanel>("Networks");
        panel.Children.Clear();
        var profile = _session.Editing;
        if (_session.CurrentNetwork is { } current && Guid.TryParse(current.NetworkId, out _))
        {
            panel.Children.Add(NetworkRow(current, _session.IsDraft || !profile.IsBoundTo(current.NetworkId)));
        }
        else
        {
            panel.Children.Add(new X.TextBlock
            {
                Text = UiText.SettingsCurrentNetworkUnavailable,
                TextWrapping = TextWrapping.WrapWholeWords
            });
        }
        foreach (var binding in profile.Networks.Where(n => !IsCurrent(n)))
        {
            panel.Children.Add(NetworkRow(binding, false));
        }
    }

    private X.Grid NetworkRow(RouterNetworkBinding network, bool allowBinding)
    {
        var row = Template<X.Grid>("NetworkItem");
        var name = NetworkName(network);
        var subtitle = (X.TextBlock)row.FindName("Description");
        ((X.FontIcon)row.FindName("Icon")).Glyph = "\uE701";
        ((X.TextBlock)row.FindName("Name")).Text = allowBinding ? UiText.SettingsBind(name) : name;
        X.ToolTipService.SetToolTip(row, network.ToString());
        var detach = (X.HyperlinkButton)row.FindName("Detach");
        var bind = (X.ToggleSwitch)row.FindName("Bind");
        detach.Visibility = allowBinding ? Visibility.Collapsed : Visibility.Visible;
        bind.Visibility = allowBinding ? Visibility.Visible : Visibility.Collapsed;
        if (allowBinding)
        {
            var other = _session.OtherNetworkOwner;
            subtitle.Text = other != null ? UiText.SettingsBoundTo(DisplayName(other)) : UiText.SetupBindCurrentNetwork;
            bind.IsOn = _session.Editing.IsBoundTo(network.NetworkId);
            AutomationProperties.SetName(bind, UiText.SettingsBind(name));
            bind.Toggled += (_, _) =>
            {
                if (bind.IsOn)
                {
                    if (other != null && !Confirm(UiText.SettingsMoveNetworkConfirmation(DisplayName(other))))
                    {
                        bind.IsOn = false;
                        return;
                    }
                    _session.BindCurrent();
                }
                else
                {
                    _session.Unbind(network);
                }
                BindingsChanged();
            };
        }
        else
        {
            subtitle.Text = UiText.SettingsCurrent;
            subtitle.Visibility = IsCurrent(network) ? Visibility.Visible : Visibility.Collapsed;
            detach.Content = UiText.SettingsDetach;
            AutomationProperties.SetName(detach, $"{UiText.SettingsDetach} {name}");
            detach.Click += (_, _) =>
            {
                _session.Unbind(network);
                BindingsChanged();
            };
        }
        return row;
    }

    private void BindingsChanged()
    {
        if (!_session.IsDraft)
        {
            RefreshNetworks();
            foreach (X.Grid row in _profiles.Items) RefreshRow(row);
        }
        if (_lookup.IsSearching) StartLookup();
    }
}
