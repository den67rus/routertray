using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm : Form
{
    private const int WelcomeStep = 0;
    private const int RouterStep = 1;
    private const int FinishStep = 2;

    private readonly AppSettings _workingSettings;
    private readonly RouterProfile _profile;
    private readonly NetworkBindingDraft _networkBindings;
    private readonly FileLogger _logger;
    private readonly bool _isAddingProfile;
    private readonly NetworkInterfaceService _interfaceService = new();
    private readonly TokenUrlLookup _tokenUrlLookup = new();
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly Icon _formIcon;

    private InterfaceSnapshot? _snapshot;
    private RouterHttpsResult? _routerDiscovery;
    private bool _detectingNetwork = true;
    private bool _validatingConnection;
    private Task? _networkLoadTask;
    private CancellationTokenSource? _deviceCts;
    private int _currentStep;
    private int? _checkedDeviceSignature;
    private bool _deviceRegistered;
    private bool _deviceOperationInProgress;
    private bool _registeringDevice;
    private bool _temporaryMacDetected;
    private string _displayedDeviceMac = string.Empty;
    private string _registeredDeviceName = string.Empty;
    private readonly Dictionary<string, bool> _networkBindingChoices =
        new(StringComparer.OrdinalIgnoreCase);
    private PendingNetworkBindingMove? _pendingNetworkBindingMove;
    private bool _updatingNetworkBindingChoice;
    private bool _closeConfirmed;
    private bool _disposed;

    public FirstRunSetupForm(TrayXamlRuntime xaml, AppSettings settings, FileLogger logger)
        : this(xaml, settings, logger, isAddingProfile: false)
    {
    }

    private FirstRunSetupForm(
        TrayXamlRuntime xaml,
        AppSettings settings,
        FileLogger logger,
        bool isAddingProfile,
        RouterProfile? initialProfile = null,
        string? initialNetworkId = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        _isAddingProfile = isAddingProfile;
        if (_isAddingProfile)
        {
            var draft = CreateNewProfileDraft(settings, initialProfile);
            _workingSettings = draft.Settings;
            _profile = draft.Profile;
            // A name or network choice made in quick entry belongs to the user.
            if (initialProfile is null)
            {
                _defaultProfileName = _profile.Name;
            }
            else if (!string.IsNullOrEmpty(initialNetworkId))
            {
                _networkBindingChoices[initialNetworkId] = _profile.IsBoundTo(initialNetworkId);
            }
        }
        else
        {
            _workingSettings = settings.Clone();
            _profile = _workingSettings.SelectedProfile ?? _workingSettings.Profiles.First();
            if (string.IsNullOrWhiteSpace(_profile.Login) && string.IsNullOrEmpty(_profile.Password))
            {
                _profile.AuthMode = RouterAuthMode.AccessToken;
            }

            if (string.Equals(_profile.Name, "Default", StringComparison.Ordinal))
            {
                _profile.Name = UiText.SetupDefaultProfileName;
                _defaultProfileName = _profile.Name;
            }
        }

        _networkBindings = new NetworkBindingDraft(_profile, _isAddingProfile);
        _logger = logger;

        xaml.Initialize();
        _formIcon = AppIconProvider.CreateIcon();
        Icon = _formIcon;
        Text = _isAddingProfile ? UiText.SetupAddProfileTitle : UiText.SetupTitle;
        StartPosition = _isAddingProfile ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = !_isAddingProfile;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = LogicalToDeviceUnits(new Size(940, 700));

        _root = (X.Grid)LoadXaml("Setup");
        _pages = [LoadPage("Welcome"), LoadPage("Router"), LoadPage("Review")];
        _frameTimer = _root.DispatcherQueue.CreateTimer();
        _frameTimer.Interval = TimeSpan.FromMilliseconds(16);
        _rail = CreateStepRail();
        _errorBanner = Find<X.InfoBar>("ErrorBanner");
        _progressLabel = Find<X.TextBlock>("Progress");
        _nextButton = Find<X.Button>("Next");
        _backButton = Find<X.Button>("Back");
        _cancelButton = Find<X.Button>("Cancel");
        InitializeNavigation();
        InitializeWelcomePage();
        InitializeRouterPage();
        InitializeReviewPage();
        UpdateAuthenticationMode();
        ShowStep(WelcomeStep);
    }

    public AppSettings ResultSettings => _workingSettings.Clone();

    public static FirstRunSetupForm CreateForNewProfile(
        TrayXamlRuntime xaml,
        AppSettings settings,
        FileLogger logger,
        RouterProfile? initialProfile = null,
        string? initialNetworkId = null)
    {
        return new FirstRunSetupForm(xaml, settings, logger, true, initialProfile, initialNetworkId);
    }

    internal static (AppSettings Settings, RouterProfile Profile) CreateNewProfileDraft(
        AppSettings settings, RouterProfile? initialProfile = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var draft = settings.Clone();
        var number = draft.Profiles.Count + 1;
        string name;
        do
        {
            name = UiText.SettingsNewProfileName(number++);
        }
        while (draft.Profiles.Any(profile =>
                   string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)));

        var profile = initialProfile?.Clone() ?? new RouterProfile { Name = name, AuthMode = RouterAuthMode.AccessToken };
        draft.Profiles.Add(profile);
        draft.SelectedProfileId = profile.Id;
        return (draft, profile);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closeConfirmed && DialogResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing)
        {
            var result = MessageBox.Show(
                this,
                _isAddingProfile
                    ? UiText.SetupAddProfileCancelConfirmation
                    : UiText.SetupCancelConfirmation,
                Text,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (result != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _closeConfirmed = true;
            DialogResult = DialogResult.Cancel;
        }

        if (!e.Cancel)
        {
            _tokenUrlLookup.Cancel();
            CancelDeviceOperation();
            _lifetimeCts.Cancel();
        }

        base.OnFormClosing(e);
    }

    private async void Next()
    {
        if (!_nextButton.IsEnabled || _validatingConnection || _deviceOperationInProgress ||
            EditingRouterAddress || TokenEntryBlocked)
        {
            return;
        }

        _nextButton.IsEnabled = false;
        try
        {
            if (!await ValidateStepAsync(_currentStep))
            {
                return;
            }

            if (_currentStep == FinishStep)
            {
                ApplyInputsToSettings();
                _closeConfirmed = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (_currentStep == RouterStep)
            {
                ApplyInputsToSettings();
                _temporaryMacAcknowledgeCheckBox.IsChecked = false;
                ResetDeviceCheck();
            }

            ShowStep(_currentStep + 1);
            if (_currentStep == FinishStep)
            {
                // The connection step has just refreshed and validated this exact route.
                await CheckDeviceRegistrationAsync(refreshNetwork: false);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to advance the router setup wizard.", ex);
            ShowError(UiText.UnexpectedErrorMessage);
        }
        finally
        {
            if (!_disposed)
            {
                UpdateNavigationState();
            }
        }
    }

    private void Back()
    {
        if (_currentStep <= 0 || !_backButton.IsEnabled) return;
        CancelDeviceOperation();
        ShowStep(_currentStep - 1);
        if (EditingRouterAddress) EndAddressEdit();
    }

    private void OpenRouterAddress(Uri? endpoint)
    {
        if (endpoint is null || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            ShowError(UiText.SetupConnectionNoEndpoint);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(endpoint.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            _logger.Error("Failed to open the router web interface.", ex);
            ShowError(UiText.SetupConnectionUnreachable);
        }
    }

    private void OpenWifiSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:network-wifi")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or
                                   System.ComponentModel.Win32Exception)
        {
            _logger.Error("Failed to open Windows Wi-Fi settings.", ex);
            ShowError(UiText.UnexpectedErrorMessage);
        }
    }

    private async Task<bool> RefreshStepNetworkAsync(int step)
    {
        _validatingConnection = true;
        UpdateNavigationState();
        try
        {
            await ReloadNetworkAsync(_manualRouterUri);
            return !_disposed && !_closeConfirmed && Enabled && _currentStep == step;
        }
        finally
        {
            _validatingConnection = false;
        }
    }

    private async Task<bool> ValidateStepAsync(int step)
    {
        HideError();

        if (step == RouterStep)
        {
            if (!ValidateConnectionInputs())
            {
                return false;
            }

            var address = _manualRouterUri;
            var tokenMode = _tokenModeRadio.IsChecked;
            var network = _snapshot;
            var endpoint = ResolveEndpointFromInputs();
            if (!await RefreshStepNetworkAsync(step) || EditingRouterAddress || address != _manualRouterUri ||
                tokenMode != _tokenModeRadio.IsChecked || !RouterEndpoint.Equals(endpoint, ResolveEndpointFromInputs()) ||
                (network is not null && !IsSameRouterNetwork(network, _snapshot)) || !ValidateConnectionInputs())
            {
                return false;
            }

            ResolveNetworkBindingConflict();
        }

        if (step == FinishStep)
        {
            // The user may have changed the private address in Windows while reviewing the profile.
            if (!await RefreshStepNetworkAsync(step))
            {
                return false;
            }

            var state = CurrentDeviceStepState;
            if (!state.IsRegistered)
            {
                await CheckDeviceRegistrationAsync(refreshNetwork: false);
                return false;
            }

            if (!state.CanContinue)
            {
                ShowError(UiText.SetupTemporaryMacConfirmationRequired);
                _temporaryMacAcknowledgeCheckBox.Focus(FocusState.Programmatic);
                return false;
            }
        }

        return true;
    }

    private bool ValidateConnectionInputs()
    {
        if (EditingRouterAddress || TokenEntryBlocked || ResolveEndpointFromInputs() is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_profileNameTextBox.Text))
        {
            ShowError(UiText.SettingsProfileNameValidationMessage);
            _profileNameTextBox.Focus(FocusState.Programmatic);
            return false;
        }

        if (IsProfileNameDuplicate(
                _workingSettings.Profiles,
                _profile,
                _profileNameTextBox.Text))
        {
            ShowError(UiText.SettingsProfileDuplicateNameMessage);
            _profileNameTextBox.Focus(FocusState.Programmatic);
            _profileNameTextBox.SelectAll();
            return false;
        }

        if (_passwordModeRadio.IsChecked == true &&
            (string.IsNullOrWhiteSpace(_loginTextBox.Text) ||
             string.IsNullOrWhiteSpace(_passwordTextBox.Password)))
        {
            ShowError(UiText.SettingsValidationMessage);
            (string.IsNullOrWhiteSpace(_loginTextBox.Text)
                ? (X.Control)_loginTextBox
                : _passwordTextBox).Focus(FocusState.Programmatic);
            return false;
        }

        if (_tokenModeRadio.IsChecked == true && string.IsNullOrWhiteSpace(_accessTokenTextBox.Password))
        {
            ShowError(UiText.SettingsAccessTokenValidationMessage);
            _accessTokenTextBox.Focus(FocusState.Programmatic);
            return false;
        }

        return true;
    }

    private void ApplyInputsToSettings()
    {
        _profile.Name = _profileNameTextBox.Text.Trim();
        _profile.RouterUrl = GetNetworkLookupUriFromInputs()?.AbsoluteUri ?? string.Empty;

        if (_passwordModeRadio.IsChecked == true)
        {
            _profile.AuthMode = RouterAuthMode.Password;
            _profile.Login = _loginTextBox.Text.Trim();
            _profile.Password = _passwordTextBox.Password;
            _profile.AccessToken = string.Empty;
        }
        else
        {
            _profile.AuthMode = RouterAuthMode.AccessToken;
            _profile.Login = string.Empty;
            _profile.Password = string.Empty;
            _profile.AccessToken = _accessTokenTextBox.Password.Trim();
        }

        _networkBindings.Apply(_snapshot, _bindNetworkCheckBox.IsOn);
        if (!_bindNetworkCheckBox.IsOn && !string.IsNullOrWhiteSpace(_snapshot?.ActiveNetworkId))
        {
            RestoreDisplacedNetworkBinding(_snapshot.ActiveNetworkId);
        }

        if (!_isAddingProfile && _bindNetworkCheckBox.IsEnabled)
        {
            _workingSettings.AutomaticProfileSelection = _bindNetworkCheckBox.IsOn;
        }
        _workingSettings.SelectedProfileId = _profile.Id;
        if (!_isAddingProfile)
        {
            _workingSettings.AutoStart = _autoStartCheckBox.IsChecked == true;
        }
        // Keep a pending transfer reversible while Back can still change the binding.
        _workingSettings.NormalizeAndValidate();
    }

    private void ResolveNetworkBindingConflict()
    {
        if (!_isAddingProfile ||
            !_bindNetworkCheckBox.IsOn ||
            string.IsNullOrWhiteSpace(_snapshot?.ActiveNetworkId))
        {
            return;
        }

        var otherProfile = _workingSettings.Profiles.FirstOrDefault(profile =>
            !ReferenceEquals(profile, _profile) &&
            profile.IsBoundTo(_snapshot.ActiveNetworkId));
        if (otherProfile is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            UiText.SettingsMoveNetworkConfirmation(otherProfile.Name),
            Text,
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes)
        {
            var binding = otherProfile.Networks.First(binding =>
                string.Equals(
                    binding.NetworkId,
                    _snapshot.ActiveNetworkId,
                    StringComparison.OrdinalIgnoreCase));
            _pendingNetworkBindingMove = new PendingNetworkBindingMove(
                otherProfile.Id,
                binding);
            otherProfile.Networks.RemoveAll(binding =>
                string.Equals(
                    binding.NetworkId,
                    _snapshot.ActiveNetworkId,
                    StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _bindNetworkCheckBox.IsOn = false;
        }
    }

    private void RestoreDisplacedNetworkBinding(string networkId)
    {
        if (_pendingNetworkBindingMove is not { } pendingMove ||
            !pendingMove.IsForNetwork(networkId))
        {
            return;
        }

        pendingMove.Restore(_workingSettings);
        _pendingNetworkBindingMove = null;
    }

    private void ShowStep(int step)
    {
        MaskCredentials();
        var previous = _currentStep;
        _currentStep = Math.Clamp(step, WelcomeStep, FinishStep);
        TransitionTo(previous, _currentStep);
        _progressLabel.Text = UiText.SetupProgress(_currentStep + 1, _pages.Length);
        if (_currentStep == FinishStep)
        {
            _pages[FinishStep].ChangeView(null, 0, null, true);
            UpdateDeviceControls();
        }

        UpdateHttpsDiscovery();
        UpdateNavigationState();
        HideError();
        if (previous != _currentStep) FocusNavigation();
    }

    private void UpdateNavigationState()
    {
        if (_disposed)
        {
            return;
        }

        var idle = !_deviceOperationInProgress && !_validatingConnection;
        // While the pages are sliding, only allow reversing the current transition.
        // A second click must not validate the next page or accept an unseen result.
        bool CanMoveTo(int step) => idle && (!_moving || _travel.IsReturnTo(_fromStep, _toStep, step));
        _backButton.IsEnabled = _currentStep > 0 && CanMoveTo(_currentStep - 1);
        _nextButton.Content = _currentStep == FinishStep
            ? _isAddingProfile
                ? UiText.SetupAddProfileFinish
                : UiText.SetupFinish
            : UiText.SetupNext;
        var connectionBlocked = _currentStep == RouterStep &&
            (EditingRouterAddress || TokenEntryBlocked ||
             (AutomaticAddress && (_detectingNetwork || string.IsNullOrWhiteSpace(_snapshot?.ActiveGateway))));
        var nextEnabled = CanMoveTo(_currentStep + 1) && !connectionBlocked &&
                          (_currentStep != FinishStep || CurrentDeviceStepState.CanContinue);
        _nextButton.IsEnabled = nextEnabled;
        _refreshDeviceButton.IsEnabled = idle && !_moving;
    }

    private async Task EnsureNetworkLoadedAsync()
    {
        _networkLoadTask ??= LoadNetworkAsync(GetNetworkLookupUriFromInputs());
        await _networkLoadTask;
    }

    private async Task ReloadNetworkAsync(Uri? configuredRouterUri)
    {
        if (_networkLoadTask is not null)
        {
            await _networkLoadTask;
        }

        if (_disposed || _lifetimeCts.IsCancellationRequested) return;
        _networkLoadTask = LoadNetworkAsync(configuredRouterUri);
        await _networkLoadTask;
    }

    private async Task LoadNetworkAsync(Uri? configuredRouterUri)
    {
        var previous = _snapshot;
        try
        {
            _snapshot = await _interfaceService.GetSnapshotAsync(
                configuredRouterUri: configuredRouterUri,
                ct: _lifetimeCts.Token);
        }
        catch (OperationCanceledException) when (_lifetimeCts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _snapshot = null;
            _logger.Error("Failed to identify the network during first-run setup.", ex);
        }

        if (_disposed || _lifetimeCts.IsCancellationRequested)
        {
            return;
        }

        if (!IsSameRouterNetwork(previous, _snapshot))
        {
            ResetHttpsDiscovery();
            UpdateProfileNameFromModel(null);
            // A different Wi-Fi network may use the very same manually entered LAN address.
            if (previous is not null &&
                (_passwordTextBox.Password.Length > 0 || _accessTokenTextBox.Password.Length > 0))
            {
                ClearRouterSecrets();
                if (_currentStep == FinishStep)
                {
                    CancelDeviceOperation();
                    ShowStep(RouterStep);
                }

                if (_currentStep == RouterStep)
                {
                    ShowError(UiText.SetupRouterAddressChanged);
                }
            }
        }

        UpdateDetectedNetwork();
    }

    internal static bool IsSameRouterNetwork(InterfaceSnapshot? previous, InterfaceSnapshot? current) =>
        previous is not null && current is not null &&
        previous.ActiveInterfaceId == current.ActiveInterfaceId &&
        previous.ActiveNetworkId == current.ActiveNetworkId &&
        previous.ActiveGateway == current.ActiveGateway;

    private void UpdateDetectedNetwork()
    {
        _detectingNetwork = false;
        RestorePendingNetworkBindingIfNetworkChanged(_snapshot?.ActiveNetworkId);

        UpdateHttpsDiscovery();

        if (!string.IsNullOrWhiteSpace(_snapshot?.ActiveNetworkId))
        {
            var networkName = string.IsNullOrWhiteSpace(_snapshot.ActiveNetworkName)
                ? _snapshot.ActiveNetworkId
                : _snapshot.ActiveNetworkName;
            _networkStatusLabel.Text = networkName!;
            _bindNetworkCheckBox.IsEnabled = true;
            var boundToAnotherProfile = _workingSettings.Profiles.Any(profile =>
                !ReferenceEquals(profile, _profile) &&
                profile.IsBoundTo(_snapshot.ActiveNetworkId));
            var hasRememberedChoice = _networkBindingChoices.TryGetValue(
                _snapshot.ActiveNetworkId,
                out var rememberedChoice);
            var shouldBind = ResolveNetworkBindingChoice(
                hasRememberedChoice ? rememberedChoice : null,
                _profile.IsBoundTo(_snapshot.ActiveNetworkId),
                !_networkBindings.HasSavedBindings,
                _isAddingProfile,
                boundToAnotherProfile);
            SetNetworkBindingChoice(_snapshot.ActiveNetworkId, shouldBind);
        }
        else
        {
            _networkStatusLabel.Text = UiText.SetupNetworkUnavailable;
            SetNetworkBindingCheckState(false);
            _bindNetworkCheckBox.IsEnabled = false;
        }

        UpdateNetworkAppearance();
        UpdateDeviceIdentity();
    }

    private void RestorePendingNetworkBindingIfNetworkChanged(string? activeNetworkId)
    {
        if (_pendingNetworkBindingMove is not { } pendingMove ||
            !pendingMove.TryRestoreAfterNetworkChange(
                _workingSettings,
                _profile,
                activeNetworkId))
        {
            return;
        }

        _pendingNetworkBindingMove = null;
    }

    private Task RegisterDeviceAsync()
    {
        var name = _deviceNameTextBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError(UiText.SetupDeviceNameRequired);
            _deviceNameTextBox.Focus(FocusState.Programmatic);
            return Task.CompletedTask;
        }

        return CheckDeviceRegistrationAsync(refreshNetwork: true, registerAs: name);
    }

    private async Task CheckDeviceRegistrationAsync(bool refreshNetwork, string? registerAs = null)
    {
        if (_deviceOperationInProgress || _validatingConnection || _currentStep != FinishStep)
        {
            return;
        }

        HideError();
        _pages[FinishStep].Focus(FocusState.Programmatic);
        var registrationSignature = CurrentDeviceStepState.CanRegister ? _checkedDeviceSignature : null;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        _deviceCts = operation;
        _deviceOperationInProgress = true;
        _registeringDevice = registerAs is not null && registrationSignature.HasValue;
        ResetDeviceCheck();
        SetDeviceStatus(UiText.SetupCheckingDevice, TestStatus.Progress);
        UpdateDeviceControls();

        try
        {
            if (refreshNetwork)
            {
                await ReloadNetworkAsync(_manualRouterUri);
            }

            operation.Token.ThrowIfCancellationRequested();
            if (AutomaticAddress && _tokenModeRadio.IsChecked == true && DiscoveredTokenEndpoint is null)
            {
                ShowStep(RouterStep);
                ShowError(UiText.TokenHttpsRequiredMessage);
                return;
            }

            if (_displayedDeviceMac.Length == 0)
            {
                SetDeviceStatus(UiText.SetupDeviceNoMac, TestStatus.Error);
                return;
            }

            var endpoint = ResolveEndpointFromSettings();
            if (endpoint is null)
            {
                SetDeviceStatus(UiText.SetupConnectionNoEndpoint, TestStatus.Error);
                return;
            }

            var signature = GetDeviceSignature();
            // A changed MAC needs a fresh lookup. Never register a different device on the old click.
            if (registrationSignature != signature)
            {
                registerAs = null;
                if (_registeringDevice)
                {
                    _registeringDevice = false;
                    UpdateDeviceControls();
                }
            }
            if (registerAs is not null)
            {
                SetDeviceStatus(UiText.SetupRegisteringDevice, TestStatus.Progress);
                UpdateDeviceControls();
            }

            using var client = CreateRouterClient(endpoint);
            _reviewResult = await CheckDeviceAndPoliciesAsync(client, _displayedDeviceMac, registerAs, host =>
            {
                _checkedDeviceSignature = signature;
                _registeringDevice = false;
                _deviceRegistered = true;
                _registeredDeviceName = string.IsNullOrWhiteSpace(host.Name) ? registerAs ?? string.Empty : host.Name.Trim();
                if (registerAs is not null)
                {
                    _deviceNameTextBox.Text = _registeredDeviceName;
                }

                SetDeviceStatus(UiText.SetupReviewPoliciesTitle, TestStatus.Progress);
                UpdateDeviceControls();
            }, operation.Token);
            _checkedDeviceSignature = signature;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (operation.IsCancellationRequested)
            {
                return;
            }

            _logger.Error("First-run device or policy check failed.", ex);
            // Policy retrieval is advisory. Only a verified device may finish setup.
            _reviewResult = !_deviceRegistered && ex is KeeneticRequestException
                ? ReviewError(UiText.SetupDeviceRegistrationFailed)
                : ReviewFailure(ex, _snapshot?.ActiveNetworkName);
        }
        finally
        {
            _deviceCts = null;
            _deviceOperationInProgress = false;
            _registeringDevice = false;
            UpdateDeviceControls();
        }
    }

    internal static async Task<ReviewResult?> CheckDeviceAndPoliciesAsync(
        KeeneticClient client, string mac, string? registerAs, Action<KnownHostInfo> onRegistered, CancellationToken ct)
    {
        // Registration already reads back the saved host. Use the same authenticated client for policies.
        var host = registerAs is null
            ? await client.GetKnownHostAsync(mac, ct)
            : await client.RegisterKnownHostAsync(mac, registerAs, ct);
        ct.ThrowIfCancellationRequested();
        if (host is null)
        {
            return null;
        }

        onRegistered(host);
        ct.ThrowIfCancellationRequested();
        var policies = await client.GetPoliciesAsync(ct);
        ct.ThrowIfCancellationRequested();
        return ReviewPolicies(policies.Count);
    }

    private KeeneticClient CreateRouterClient(Uri endpoint)
    {
        return new KeeneticClient(
            endpoint,
            _profile.AuthMode,
            _profile.Login,
            _profile.Password,
            _profile.AccessToken);
    }

    private void SetDeviceStatus(string text, TestStatus status)
    {
        _reviewResult = new(status, status == TestStatus.Error ? UiText.SetupReviewError :
            _deviceRegistered ? UiText.SetupDeviceRegisteredNoName : UiText.SetupTestingConnection, text);
    }

    private void CancelDeviceOperation()
    {
        try
        {
            _deviceCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private Uri? DiscoveredTokenEndpoint => _tokenModeRadio.IsChecked == true ? _routerDiscovery?.Endpoint : null;

    private void ResetHttpsDiscovery()
    {
        _tokenUrlLookup.Cancel();
        _routerDiscovery = null;
    }

    private void RetryHttpsDiscovery()
    {
        _detectingNetwork = true;
        ResetHttpsDiscovery();
        UpdateHttpsDiscovery();
        Post(async () => await ReloadNetworkAsync(null));
    }

    private void UpdateHttpsDiscovery()
    {
        if (_disposed || _lifetimeCts.IsCancellationRequested) return;
        if (_currentStep is not (WelcomeStep or RouterStep))
        {
            _tokenUrlLookup.Cancel();
            return;
        }

        if ((!AutomaticAddress && _currentStep != WelcomeStep) || _detectingNetwork ||
            string.IsNullOrWhiteSpace(_snapshot?.ActiveGateway))
        {
            _tokenUrlLookup.Cancel();
        }
        else if (_routerDiscovery is null && !_tokenUrlLookup.IsSearching)
        {
            // Welcome and Connection share one in-flight probe and one result.
            _ = _tokenUrlLookup.RunAsync(
                _snapshot.ActiveInterfaceId,
                _snapshot.ActiveNetworkId is { } id ? [id] : [],
                result =>
                {
                    if (_disposed || _lifetimeCts.IsCancellationRequested) return;
                    _routerDiscovery = result;
                    if (AutomaticAddress)
                    {
                        UpdateProfileNameFromModel(result.ModelName);
                    }

                    UpdateHttpsDiscovery();
                });
        }

        if (_currentStep == WelcomeStep)
        {
            UpdateWelcomePage();
            return;
        }

        UpdateRouterAddressHints();
        UpdateAuthenticationPage();
        UpdateNavigationState();
    }

    private Uri? ResolveEndpointFromInputs()
    {
        return GetNetworkLookupUriFromInputs() ?? RouterEndpoint.Resolve(null, _snapshot?.ActiveGateway);
    }

    private Uri? GetNetworkLookupUriFromInputs()
    {
        return ResolveNetworkLookupUri(
            AutomaticAddress,
            _manualRouterUri?.AbsoluteUri,
            DiscoveredTokenEndpoint);
    }

    internal static Uri? ResolveNetworkLookupUri(
        bool automaticAddress,
        string? configuredRouterUrl,
        Uri? discoveredTokenEndpoint = null)
    {
        return automaticAddress
            ? discoveredTokenEndpoint
            : RouterEndpoint.GetConfiguredUri(configuredRouterUrl);
    }

    internal static bool IsProfileNameDuplicate(
        IEnumerable<RouterProfile> profiles,
        RouterProfile currentProfile,
        string candidateName)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(currentProfile);

        if (string.IsNullOrWhiteSpace(candidateName))
        {
            return false;
        }

        var normalizedName = candidateName.Trim();
        return profiles.Any(profile =>
            !ReferenceEquals(profile, currentProfile) &&
            string.Equals(
                profile.Name.Trim(),
                normalizedName,
                StringComparison.OrdinalIgnoreCase));
    }

    // Both Next and Finish apply the form. Each review starts from the saved bindings so
    // a previous network cannot silently follow credentials entered on another network.
    internal sealed class NetworkBindingDraft(RouterProfile profile, bool isAddingProfile)
    {
        private readonly RouterNetworkBinding[] _saved = isAddingProfile ? [] : [.. profile.Networks];

        public bool HasSavedBindings => _saved.Length != 0;

        public void Apply(InterfaceSnapshot? snapshot, bool bind)
        {
            profile.Networks = _saved.Select(binding => binding.Clone()).ToList();
            if (string.IsNullOrWhiteSpace(snapshot?.ActiveNetworkId)) return;

            var id = snapshot.ActiveNetworkId;
            profile.Networks.RemoveAll(binding => string.Equals(binding.NetworkId, id, StringComparison.OrdinalIgnoreCase));
            if (bind)
            {
                profile.Networks.Add(new RouterNetworkBinding
                {
                    NetworkId = id,
                    NetworkName = snapshot.ActiveNetworkName?.Trim() ?? string.Empty
                });
            }
        }
    }

    internal static bool ResolveNetworkBindingChoice(
        bool? rememberedChoice,
        bool isAlreadyBound,
        bool profileHasNoBindings,
        bool isAddingProfile,
        bool isBoundToAnotherProfile)
    {
        return rememberedChoice ??
               (isAlreadyBound ||
                (profileHasNoBindings &&
                 (!isAddingProfile || !isBoundToAnotherProfile)));
    }

    private void RememberNetworkBindingChoice()
    {
        if (_updatingNetworkBindingChoice ||
            string.IsNullOrWhiteSpace(_snapshot?.ActiveNetworkId))
        {
            return;
        }

        _networkBindingChoices[_snapshot.ActiveNetworkId] = _bindNetworkCheckBox.IsOn;
    }

    private void SetNetworkBindingChoice(string networkId, bool isBound)
    {
        SetNetworkBindingCheckState(isBound);
        _networkBindingChoices[networkId] = isBound;
    }

    private void SetNetworkBindingCheckState(bool isBound)
    {
        _updatingNetworkBindingChoice = true;
        try
        {
            _bindNetworkCheckBox.IsOn = isBound;
        }
        finally
        {
            _updatingNetworkBindingChoice = false;
        }
    }

    private Uri? ResolveEndpointFromSettings()
    {
        return RouterEndpoint.Resolve(_profile.RouterUrl, _snapshot?.ActiveGateway);
    }

    private int GetDeviceSignature()
    {
        var hash = new HashCode();
        hash.Add(ResolveEndpointFromSettings()?.AbsoluteUri, StringComparer.OrdinalIgnoreCase);
        hash.Add(_profile.AuthMode);
        hash.Add(_profile.Login, StringComparer.Ordinal);
        hash.Add(_profile.Password, StringComparer.Ordinal);
        hash.Add(_profile.AccessToken, StringComparer.Ordinal);
        hash.Add(_displayedDeviceMac, StringComparer.Ordinal);
        hash.Add(_snapshot?.ActiveNetworkId, StringComparer.OrdinalIgnoreCase);
        hash.Add(_snapshot?.ActiveGateway, StringComparer.OrdinalIgnoreCase);
        hash.Add(_snapshot?.ActiveInterfaceId, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }

    private void ShowError(string message)
    {
        if (_disposed) return;
        _errorBanner.Message = message;
        _errorBanner.IsOpen = true;
    }

    private void HideError() => _errorBanner.IsOpen = false;

    private static string GetDefaultDeviceName()
    {
        var machineName = Environment.MachineName.Trim();
        return string.IsNullOrWhiteSpace(machineName) ? "RouterTray-PC" : machineName;
    }

    internal enum TestStatus
    {
        Progress,
        Success,
        Warning,
        Error
    }
}

internal sealed class PendingNetworkBindingMove
{
    private readonly string _sourceProfileId;
    private readonly RouterNetworkBinding _binding;

    public PendingNetworkBindingMove(
        string sourceProfileId,
        RouterNetworkBinding binding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceProfileId);
        ArgumentNullException.ThrowIfNull(binding);

        _sourceProfileId = sourceProfileId;
        _binding = binding.Clone();
    }

    public bool IsForNetwork(string? networkId)
    {
        return Guid.TryParse(_binding.NetworkId, out var bindingId) &&
               Guid.TryParse(networkId, out var candidateId)
            ? bindingId == candidateId
            : string.Equals(
                _binding.NetworkId,
                networkId,
                StringComparison.OrdinalIgnoreCase);
    }

    public void Restore(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var sourceProfile = settings.FindProfile(_sourceProfileId);
        if (sourceProfile is not null && !sourceProfile.IsBoundTo(_binding.NetworkId))
        {
            sourceProfile.Networks.Add(_binding.Clone());
        }
    }

    public bool TryRestoreAfterNetworkChange(
        AppSettings settings,
        RouterProfile targetProfile,
        string? activeNetworkId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(targetProfile);

        if (IsForNetwork(activeNetworkId))
        {
            return false;
        }

        targetProfile.Networks.RemoveAll(binding =>
            IsForNetwork(binding.NetworkId));
        Restore(settings);
        return true;
    }
}
