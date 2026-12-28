using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Documents;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    private readonly string? _defaultProfileName;
    private string? _suggestedProfileName;
    private X.TextBox _profileNameTextBox = null!;
    private Uri? _manualRouterUri;
    private bool AutomaticAddress => _manualRouterUri is null;
    private bool EditingRouterAddress { get; set; }
    private WelcomeSignal _routerPicture = null!;
    private X.Button _editRouterButton = null!;
    private X.HyperlinkButton _findRouterButton = null!;
    private X.HyperlinkButton _retryRouterLink = null!;
    private X.TextBox _routerUrlTextBox = null!;
    private X.TextBlock _addressError = null!;
    private X.ToggleSwitch _bindNetworkCheckBox = null!;
    private X.TextBlock _networkStatusLabel = null!;

    private void InitializeRouterPage()
    {
        _manualRouterUri = RouterEndpoint.GetConfiguredUri(_profile.RouterUrl);
        Find<X.TextBlock>("RouterTitle").Text = UiText.SetupRouterTitle;
        InitializeAddressHeader();

        _profileNameTextBox = Find<X.TextBox>("RouterProfileName");
        _profileNameTextBox.Header = UiText.SettingsProfileName;
        _profileNameTextBox.Text = _profile.Name;
        _suggestedProfileName = _defaultProfileName;
        _profileNameTextBox.TextChanging += (_, _) =>
        {
            // Even a temporarily empty field belongs to the user once editing starts.
            if (_profileNameTextBox.Text != _suggestedProfileName)
            {
                _suggestedProfileName = null;
            }
        };

        InitializeAuthentication();
        _networkStatusLabel = Find<X.TextBlock>("RouterNetworkName");
        _networkStatusLabel.Text = UiText.SetupDetectingNetwork;
        Find<X.TextBlock>("RouterNetworkHint").Text = UiText.SetupBindCurrentNetwork;
        _bindNetworkCheckBox = Find<X.ToggleSwitch>("RouterBind");
        AutomationProperties.SetName(_bindNetworkCheckBox, UiText.SetupBindCurrentNetwork);
        _bindNetworkCheckBox.Toggled += (_, _) => RememberNetworkBindingChoice();
        Find<X.StackPanel>("RouterNetworkInfo").Tapped += (_, _) =>
        {
            if (_bindNetworkCheckBox.IsEnabled)
            {
                _bindNetworkCheckBox.IsOn = !_bindNetworkCheckBox.IsOn;
            }
        };

        Find<X.StackPanel>("RouterContent").SizeChanged += (_, e) => ResizeRouterPage(e.NewSize.Width);
    }

    private void SetRouterActive(bool active)
    {
        _routerPicture.SetActive(active);
        if (!active) MaskCredentials();
    }

    private void DisposeRouterPage() => _routerPicture.Dispose();

    private void ResizeRouterPage(double width)
    {
        if (width <= 0) return;
        var narrow = width < 500;
        var image = Find<X.Image>("RouterPicture");
        image.Width = narrow ? 56 : 84;
        image.Height = narrow ? 42 : 63;
        image.Margin = new Thickness(0, 0, narrow ? 10 : 18, 0);
        Show(Find<X.TextBlock>("RouterEditLabel"), !narrow);
        Show(Find<X.TextBlock>("RouterPasteLabel"), !narrow);
        Find<X.TextBlock>("RouterTitle").FontSize = narrow ? 22 : 28;
        Find<X.TextBlock>("RouterModel").FontSize = narrow ? 17 : 20;
        ReserveCredentialHeight(width);
    }

    private void InitializeAddressHeader()
    {
        _routerPicture = new WelcomeSignal(Find<X.Image>("RouterPicture"), routerOnly: true);
        _editRouterButton = Find<X.Button>("RouterEditAddress");
        Find<X.TextBlock>("RouterEditLabel").Text = UiText.SetupEditRouter;
        AutomationProperties.SetName(_editRouterButton, UiText.SetupEditRouter);
        X.ToolTipService.SetToolTip(_editRouterButton, UiText.SetupEditRouter);
        _editRouterButton.Click += (_, _) => BeginAddressEdit();

        _findRouterButton = Find<X.HyperlinkButton>("RouterFind");
        Find<X.TextBlock>("RouterFindLabel").Text = UiText.SetupFindAutomatically;
        _findRouterButton.Click += (_, _) =>
        {
            if (!AutomaticAddress)
            {
                ClearRouterSecrets();
                _manualRouterUri = null;
            }

            RetryHttpsDiscovery();
            EndAddressEdit();
        };

        _retryRouterLink = Find<X.HyperlinkButton>("RouterRetry");
        Find<X.TextBlock>("RouterRetryLabel").Text = UiText.TokenHttpsRetry;
        _retryRouterLink.Click += (_, _) => RetryHttpsDiscovery();

        _addressError = Find<X.TextBlock>("RouterAddressError");
        _addressError.Text = UiText.SettingsRouterUrlValidationMessage;
        _routerUrlTextBox = Find<X.TextBox>("RouterUrl");
        AutomationProperties.SetName(_routerUrlTextBox, UiText.SettingsRouterUrl);
        _routerUrlTextBox.TextChanging += (_, _) => Show(_addressError, false);
        var done = Find<X.Button>("RouterAddressDone");
        done.Content = UiText.SetupAddressDone;
        done.Click += (_, _) => CommitAddressEdit();
        var cancel = Find<X.Button>("RouterCancelAddress");
        AutomationProperties.SetName(cancel, UiText.SettingsCancel);
        X.ToolTipService.SetToolTip(cancel, UiText.SettingsCancel);
        cancel.Click += (_, _) => EndAddressEdit();
    }

    private void BeginAddressEdit()
    {
        HideError();
        MaskCredentials();
        _routerUrlTextBox.Text = AddressForEditor?.AbsoluteUri ?? string.Empty;
        SetAddressEditing(true);
    }

    private Uri? AddressForEditor => _tokenModeRadio.IsChecked == true
        ? GetNetworkLookupUriFromInputs()
        : ResolveEndpointFromInputs();

    private void CommitAddressEdit()
    {
        var (valid, replacement) = ResolveAddressEdit(_routerUrlTextBox.Text, AddressForEditor);
        if (!valid)
        {
            Show(_addressError, true);
            _routerUrlTextBox.Focus(FocusState.Programmatic);
            return;
        }

        // A partially typed address is never used for discovery, links or credentials.
        if (replacement is not null)
        {
            ClearRouterSecrets();
            _manualRouterUri = replacement;
            UpdateProfileNameFromModel(ManualAddressModel());
        }

        EndAddressEdit();
    }

    internal static (bool Valid, Uri? Replacement) ResolveAddressEdit(string draft, Uri? current)
    {
        try
        {
            var address = RouterEndpoint.GetConfiguredUri(draft);
            // Confirming the suggested address unchanged must not pin an automatic profile to today's gateway.
            return (address is not null, RouterEndpoint.Equals(address, current) ? null : address);
        }
        catch (InvalidOperationException)
        {
            return (false, null);
        }
    }

    private void ClearRouterSecrets()
    {
        MaskCredentials();
        _accessTokenTextBox.Password = string.Empty;
        _passwordTextBox.Password = string.Empty;
        _checkedDeviceSignature = null;
    }

    private void EndAddressEdit() => SetAddressEditing(false);

    private void SetAddressEditing(bool editing)
    {
        EditingRouterAddress = editing;
        Show(_addressError, false);
        if (!editing) _routerUrlTextBox.Text = string.Empty;
        Show(Find<X.Grid>("RouterSummary"), !editing);
        Show(_editRouterButton, !editing);
        Show(Find<X.Grid>("RouterEditor"), editing);
        Show(_findRouterButton, editing);
        UpdateHttpsDiscovery();

        // Going back also discards the draft. Leave keyboard focus on the new page.
        if (_currentStep != RouterStep) return;
        AnimateIn(Find<X.Grid>("RouterHeader"), 130);
        if (editing)
        {
            _routerUrlTextBox.Focus(FocusState.Programmatic);
            _routerUrlTextBox.SelectAll();
        }
        else
        {
            _editRouterButton.Focus(FocusState.Programmatic);
        }
    }

    private string? ManualAddressModel() =>
        _manualRouterUri is not null &&
        (RouterEndpoint.Equals(_manualRouterUri, _routerDiscovery?.Endpoint) ||
         RouterEndpoint.Equals(_manualRouterUri, RouterEndpoint.Resolve(null, _snapshot?.ActiveGateway)))
            ? _routerDiscovery?.ModelName
            : null;

    private void UpdateProfileNameFromModel(string? modelName)
    {
        if (_suggestedProfileName is null)
        {
            return;
        }

        _suggestedProfileName = modelName is null
            ? _defaultProfileName
            : SuggestProfileName(_workingSettings.Profiles, _profile, modelName);
        _profileNameTextBox.Text = _suggestedProfileName ?? string.Empty;
    }

    internal static string SuggestProfileName(
        IEnumerable<RouterProfile> profiles, RouterProfile currentProfile, string modelName)
    {
        var name = modelName;
        for (var number = 2; IsProfileNameDuplicate(profiles, currentProfile, name); number++)
        {
            name = $"{modelName} ({number})";
        }

        return name;
    }

    private void UpdateNetworkAppearance()
    {
        var adapter = _snapshot?.Interfaces.FirstOrDefault(info => info.IsActive);
        Find<X.FontIcon>("RouterNetworkIcon").Glyph = adapter?.IsWireless == true ? "\uE701" : "\uE839";
        var available = _bindNetworkCheckBox.IsEnabled;
        Show(Find<X.TextBlock>("RouterNetworkHint"), available);
        _networkStatusLabel.Style = available || _detectingNetwork
            ? null : (Style)Find<X.StackPanel>("RouterContent").Resources["NetworkUnavailable"];
        AutomationProperties.SetHelpText(_bindNetworkCheckBox, _networkStatusLabel.Text);
    }

    // A verified model can be shown even if TLS verification failed. In that
    // case no domain setup link is available, so keep retry in the header.
    internal static bool ShowRouterRetry(WelcomePhase phase, TokenEntryState tokenState) =>
        phase == WelcomePhase.Missing || (phase == WelcomePhase.Found && tokenState == TokenEntryState.Retry);

    private void UpdateRouterAddressHints()
    {
        var status = CreateWelcomeStatus(_snapshot, _routerDiscovery, _detectingNetwork, _tokenUrlLookup.IsSearching);
        var gateway = _detectingNetwork ? null : RouterEndpoint.Resolve(null, _snapshot?.ActiveGateway);
        var model = AutomaticAddress ? status.Router : ManualAddressModel();
        var phase = AutomaticAddress ? status.Phase : model is null ? WelcomePhase.Manual : WelcomePhase.Found;
        _routerPicture.SetStatus(phase, status.Link);
        Find<X.TextBlock>("RouterModel").Text = phase switch
        {
            WelcomePhase.Detecting => UiText.SetupDetectingNetwork,
            WelcomePhase.Missing when gateway is not null => UiText.SetupGatewayFound,
            _ => model ?? UiText.SetupReviewAddress
        };
        _findRouterButton.IsEnabled = !_detectingNetwork;
        _retryRouterLink.Margin = new Thickness(gateway is null ? 0 : 14, 0, 0, 0);
        Show(_retryRouterLink, ShowRouterRetry(phase, CurrentTokenEntryState));
        var endpoint = _manualRouterUri ?? _routerDiscovery?.Endpoint;
        Show(Find<X.FontIcon>("RouterLock"), RouterEndpoint.SupportsAccessToken(endpoint));

        // Independent inline links let even a long host and IPv6 gateway wrap naturally.
        var links = Find<X.TextBlock>("RouterAddresses").Inlines;
        links.Clear();
        if (endpoint is not null) links.Add(CreateAddressLink(endpoint));
        if (AutomaticAddress && gateway is not null)
        {
            if (endpoint is not null) links.Add(new Run { Text = "   ·   " });
            links.Add(CreateAddressLink(gateway));
        }
    }

    private Hyperlink CreateAddressLink(Uri address)
    {
        var link = new Hyperlink();
        link.Inlines.Add(new Run { Text = address.Authority + address.AbsolutePath.TrimEnd('/') });
        AutomationProperties.SetHelpText(link, address.AbsoluteUri);
        X.ToolTipService.SetToolTip(link, address.AbsoluteUri);
        link.Click += (_, _) => OpenRouterAddress(address);
        return link;
    }
}
