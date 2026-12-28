using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    private ToggleButton _passwordModeRadio = null!;
    private ToggleButton _tokenModeRadio = null!;
    private X.Border _passwordFields = null!;
    private X.Border _tokenFields = null!;
    private X.TextBox _loginTextBox = null!;
    private X.PasswordBox _passwordTextBox = null!;
    private X.PasswordBox _accessTokenTextBox = null!;
    private ToggleButton _showPassword = null!;
    private ToggleButton _showToken = null!;
    private X.Button _pasteTokenButton = null!;
    private Uri? _tokenEntryAddress;
    private bool _tokenPastePending;

    private void InitializeAuthentication()
    {
        Find<X.TextBlock>("RouterAuthTitle").Text = UiText.SettingsAuthMode;
        _tokenModeRadio = Find<ToggleButton>("RouterTokenMode");
        _passwordModeRadio = Find<ToggleButton>("RouterPasswordMode");
        _tokenModeRadio.IsChecked = _profile.AuthMode == RouterAuthMode.AccessToken;
        _passwordModeRadio.IsChecked = _tokenModeRadio.IsChecked != true;
        _tokenFields = Find<X.Border>("RouterTokenFields");
        _passwordFields = Find<X.Border>("RouterPasswordFields");
        Find<X.TextBlock>("RouterTokenLabel").Text = UiText.SettingsAuthModeAccessToken;
        Find<X.TextBlock>("RouterPasswordLabel").Text = UiText.SettingsAuthModePassword;
        BindModeChoice(_tokenModeRadio, _passwordModeRadio, UiText.SetupTokenChoiceHint);
        BindModeChoice(_passwordModeRadio, _tokenModeRadio, UiText.SetupPasswordMethodDescription);

        Find<X.TextBlock>("RouterLoginLabel").Text = UiText.SettingsLogin;
        _loginTextBox = Find<X.TextBox>("RouterLogin");
        _loginTextBox.Text = _profile.Login;
        AutomationProperties.SetName(_loginTextBox, UiText.SettingsLogin);
        Find<X.TextBlock>("RouterSecretLabel").Text = UiText.SettingsPassword;
        _passwordTextBox = Find<X.PasswordBox>("RouterPassword");
        _passwordTextBox.Password = _profile.Password;
        AutomationProperties.SetName(_passwordTextBox, UiText.SettingsPassword);
        _showPassword = BindRevealButton("RouterShowPassword", _passwordTextBox, UiText.SettingsShowPassword);
        Find<X.TextBlock>("RouterPasswordHint").Text = UiText.SetupWebPasswordHint;

        Find<X.TextBlock>("RouterSecretTokenLabel").Text = UiText.SetupTokenLabel;
        _accessTokenTextBox = Find<X.PasswordBox>("RouterToken");
        AutomationProperties.SetName(_accessTokenTextBox, UiText.SettingsAccessToken);
        _showToken = BindRevealButton("RouterShowToken", _accessTokenTextBox, UiText.SettingsShowAccessToken);
        if (!string.IsNullOrEmpty(_profile.AccessToken) &&
            RouterEndpoint.IsValidForAuthMode(_profile.RouterUrl, RouterAuthMode.AccessToken))
        {
            _tokenEntryAddress = RouterEndpoint.GetConfiguredUri(_profile.RouterUrl);
            _accessTokenTextBox.Password = _profile.AccessToken;
        }

        Find<X.TextBlock>("RouterStorageLabel").Text = UiText.SetupTokenStored;
        Find<X.TextBlock>("RouterTokenPendingLabel").Text = UiText.SetupTokenPending;
        Find<X.TextBlock>("RouterConfigureLabel").Text = UiText.TokenHttpsConfigure;
        Find<X.TextBlock>("RouterRetryHttpsLabel").Text = UiText.TokenHttpsRetry;
        Find<X.Button>("RouterConfigure").Click += (_, _) => TokenHttpsActions.OpenSettings(this, _routerDiscovery?.SetupPage);
        Find<X.HyperlinkButton>("RouterRetryHttps").Click += (_, _) => RetryHttpsDiscovery();
        Find<X.TextBlock>("RouterCreateUserLabel").Text = UiText.SetupCreateUser;
        Find<X.TextBlock>("RouterCreateTokenLabel").Text = UiText.SetupCreateToken;
        foreach (var name in new[] { "RouterCreateUser", "RouterCreateToken" })
        {
            var link = Find<X.HyperlinkButton>(name);
            link.Click += (_, _) => OpenRouterAddress(link.Tag as Uri);
        }

        InitializeTokenPaste();
    }

    private void BindModeChoice(ToggleButton choice, ToggleButton other, string hint)
    {
        AutomationProperties.SetHelpText(choice, hint);
        X.ToolTipService.SetToolTip(choice, hint);
        choice.Click += (_, _) => SelectMode(choice, other);
        choice.KeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Left or VirtualKey.Up or VirtualKey.Right or VirtualKey.Down)
            {
                e.Handled = true;
                SelectMode(other, choice);
                other.Focus(FocusState.Keyboard);
            }
        };
    }

    private void SelectMode(ToggleButton choice, ToggleButton other)
    {
        choice.IsChecked = true;
        if (other.IsChecked != true) return;
        other.IsChecked = false;
        HideError();
        // A mode switch never invalidates the router discovery result.
        UpdateAuthenticationMode();
        UpdateNavigationState();
    }

    private void UpdateAuthenticationMode()
    {
        MaskCredentials();
        var token = _tokenModeRadio.IsChecked == true;
        Show(_tokenFields, token);
        Show(_passwordFields, !token);
        _routerUrlTextBox.PlaceholderText = token ? AppSettings.TokenRouterUrlExample : AppSettings.RouterUrlExample;
        if (_currentStep == RouterStep)
        {
            AnimateIn(token ? _tokenFields : _passwordFields, 150, token ? -12 : 12);
        }
    }

    private void ReserveCredentialHeight(double width)
    {
        if (width <= 0) return;
        // Measure the inner stacks even when the outside border is collapsed. The network
        // switch stays put as the user changes modes, including with long translations.
        var available = new Windows.Foundation.Size(width, double.PositiveInfinity);
        _passwordFields.Child.Measure(available);
        _tokenFields.Child.Measure(available);
        Find<X.Grid>("RouterFields").MinHeight =
            Math.Max(_passwordFields.Child.DesiredSize.Height, _tokenFields.Child.DesiredSize.Height);
    }

    private ToggleButton BindRevealButton(string name, X.PasswordBox editor, string description)
    {
        var reveal = Find<ToggleButton>(name);
        var icon = (X.FontIcon)reveal.Content;
        AutomationProperties.SetName(reveal, description);
        X.ToolTipService.SetToolTip(reveal, description);
        reveal.Checked += (_, _) =>
        {
            editor.PasswordRevealMode = X.PasswordRevealMode.Visible;
            icon.Glyph = "\uED1A";
        };
        reveal.Unchecked += (_, _) =>
        {
            editor.PasswordRevealMode = X.PasswordRevealMode.Hidden;
            icon.Glyph = "\uE7B3";
        };
        return reveal;
    }

    private void MaskCredentials()
    {
        _showPassword.IsChecked = false;
        _showToken.IsChecked = false;
    }

    private void InitializeTokenPaste()
    {
        _pasteTokenButton = Find<X.Button>("RouterPaste");
        Find<X.TextBlock>("RouterPasteLabel").Text = UiText.SetupPaste;
        AutomationProperties.SetName(_pasteTokenButton, UiText.SetupPaste);
        X.ToolTipService.SetToolTip(_pasteTokenButton, UiText.SetupPaste);
        _pasteTokenButton.Click += (_, _) =>
        {
            BeginTokenPaste();
            _accessTokenTextBox.Focus(FocusState.Programmatic);
            _accessTokenTextBox.SelectAll();
            _accessTokenTextBox.PasteFromClipboard();
        };
        _accessTokenTextBox.Paste += (_, _) => BeginTokenPaste();
        _accessTokenTextBox.PasswordChanging += (_, e) =>
        {
            if (!_tokenPastePending || !e.IsContentChanging) return;
            _tokenPastePending = false;
            PulseToken(1);
        };
    }

    private void BeginTokenPaste()
    {
        MaskCredentials();
        // Let PasswordBox handle every paste route. Never read or duplicate clipboard contents.
        _tokenPastePending = true;
        _root.DispatcherQueue.TryEnqueue(() => _tokenPastePending = false);
    }

    private void PulseToken(double from)
    {
        if (!MotionEnabled || _currentStep != RouterStep || _tokenModeRadio.IsChecked != true) return;
        var pulse = new DoubleAnimation
        {
            From = from, To = 0, Duration = TimeSpan.FromMilliseconds(380),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(pulse, Find<X.Border>("RouterTokenPulse"));
        Storyboard.SetTargetProperty(pulse, "Opacity");
        var storyboard = new Storyboard();
        storyboard.Children.Add(pulse);
        storyboard.Begin();
    }

    internal enum TokenEntryState { Ready, Searching, ConfigureDomain, Retry, ManualHttpsRequired }

    internal static TokenEntryState ResolveTokenEntryState(
        bool automaticAddress, Uri? endpoint, bool searching, bool canConfigure)
    {
        if (automaticAddress && searching)
        {
            return TokenEntryState.Searching;
        }

        if (RouterEndpoint.SupportsAccessToken(endpoint))
        {
            return TokenEntryState.Ready;
        }

        if (!automaticAddress)
        {
            return TokenEntryState.ManualHttpsRequired;
        }

        return canConfigure ? TokenEntryState.ConfigureDomain : TokenEntryState.Retry;
    }

    private Uri? TokenAddress => _manualRouterUri ?? _routerDiscovery?.Endpoint;

    private TokenEntryState CurrentTokenEntryState => ResolveTokenEntryState(
        AutomaticAddress, TokenAddress,
        _detectingNetwork || _tokenUrlLookup.IsSearching, _routerDiscovery?.SetupPage is not null);

    private bool TokenEntryBlocked => _currentStep == RouterStep && _tokenModeRadio.IsChecked == true &&
                                      CurrentTokenEntryState != TokenEntryState.Ready;

    private void SetAccountLink(string name, Uri? address, RouterAuthMode mode)
    {
        var link = Find<X.HyperlinkButton>(name);
        var page = RouterEndpoint.GetAccountPage(address, mode);
        link.Tag = page;
        AutomationProperties.SetHelpText(link, page?.AbsoluteUri ?? string.Empty);
        link.IsEnabled = !EditingRouterAddress && page is not null;
    }

    private void UpdateAuthenticationPage()
    {
        var editable = !EditingRouterAddress;
        _loginTextBox.IsReadOnly = !editable;
        _passwordTextBox.IsEnabled = _showPassword.IsEnabled = editable;
        _passwordModeRadio.IsEnabled = _tokenModeRadio.IsEnabled = editable;
        var passwordAddress = _manualRouterUri ?? (_detectingNetwork
            ? null : RouterEndpoint.Resolve(null, _snapshot?.ActiveGateway));
        SetAccountLink("RouterCreateUser", passwordAddress, RouterAuthMode.Password);

        var state = CurrentTokenEntryState;
        var ready = state == TokenEntryState.Ready;
        if (ready)
        {
            var endpoint = TokenAddress!;
            // An already entered token belongs to the address the user reviewed.
            if (_tokenEntryAddress is not null && !RouterEndpoint.Equals(_tokenEntryAddress, endpoint))
            {
                _showToken.IsChecked = false;
                _accessTokenTextBox.Password = string.Empty;
            }
            _tokenEntryAddress = endpoint;
        }
        else
        {
            _showToken.IsChecked = false;
            Find<X.TextBlock>("RouterHttpsTitle").Text = state switch
            {
                TokenEntryState.Searching => UiText.TokenHttpsSearching,
                TokenEntryState.ConfigureDomain => UiText.SetupHttpsMissing,
                _ => UiText.SetupTokenAddress
            };
            var instruction = Find<X.TextBlock>("RouterHttpsDetail");
            Show(instruction, state != TokenEntryState.Searching);
            instruction.Text = state switch
            {
                TokenEntryState.ManualHttpsRequired => UiText.SetupHttpsManualHint,
                TokenEntryState.Searching => string.Empty,
                TokenEntryState.ConfigureDomain => UiText.SetupHttpsRegister,
                _ => UiText.TokenHttpsCheckFailedMessage
            };
        }

        // Without a gateway the router summary already offers discovery and manual entry.
        Show(Find<X.Grid>("RouterHttps"), !ready && (!AutomaticAddress || !string.IsNullOrWhiteSpace(_snapshot?.ActiveGateway)));
        Show(Find<X.Grid>("RouterHttpsActions"), state == TokenEntryState.ConfigureDomain);
        Find<X.Button>("RouterConfigure").IsEnabled = Find<X.HyperlinkButton>("RouterRetryHttps").IsEnabled = editable;
        Show(_accessTokenTextBox, ready);
        Show(Find<X.Border>("RouterTokenPending"), !ready);
        Show(Find<X.Border>("RouterTokenPulse"), ready && editable);
        var justEnabled = ready && editable && !_accessTokenTextBox.IsEnabled;
        _accessTokenTextBox.IsEnabled = _showToken.IsEnabled = _pasteTokenButton.IsEnabled = ready && editable;
        SetAccountLink("RouterCreateToken", ready ? TokenAddress : null, RouterAuthMode.AccessToken);
        Show(Find<X.Grid>("RouterStorage"), ready);
        ReserveCredentialHeight(Find<X.Grid>("RouterFields").ActualWidth);
        if (justEnabled) PulseToken(.65);
    }
}
