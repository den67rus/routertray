using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    private X.StackPanel _registrationForm = null!;
    private X.TextBox _deviceNameTextBox = null!;
    private X.Button _registerDeviceButton = null!;
    private X.ProgressBar _registrationProgress = null!;
    private X.StackPanel _temporaryMacPanel = null!;
    private X.CheckBox _temporaryMacAcknowledgeCheckBox = null!;

    private void InitializeRegistration()
    {
        _registrationForm = Find<X.StackPanel>("ReviewRegistration");
        _deviceNameTextBox = Find<X.TextBox>("ReviewDeviceName");
        _registerDeviceButton = Find<X.Button>("ReviewRegister");
        _registrationProgress = Find<X.ProgressBar>("ReviewRegistrationProgress");
        _temporaryMacPanel = Find<X.StackPanel>("ReviewMacWarning");
        _temporaryMacAcknowledgeCheckBox = Find<X.CheckBox>("ReviewMacAcknowledge");

        ReviewText("ReviewRegistrationTitle", UiText.SetupDeviceRegistrationTitle);
        ReviewText("ReviewRegistrationDescription", UiText.SetupDeviceRegistrationDescription);
        ReviewText("ReviewConnectionLabel", UiText.SetupDeviceConnection);
        ReviewText("ReviewMacLabel", UiText.SetupDeviceMacAddress);
        _deviceNameTextBox.Header = UiText.SetupDeviceName;
        _deviceNameTextBox.Text = GetDefaultDeviceName();
        AutomationProperties.SetName(_deviceNameTextBox, UiText.SetupDeviceName);
        _registerDeviceButton.Click += (_, _) => Post(async () => await RegisterDeviceAsync());
        AutomationProperties.SetName(_registrationProgress, UiText.SetupRegisteringDevice);
        ReviewText("ReviewRegistrationHint", UiText.SetupDeviceNameHint);
        ReviewText("ReviewRegisteringHint", UiText.SetupRegisteringDevice);
        ReviewText("ReviewPoliciesTitle", UiText.SetupReviewPoliciesTitle);
        ReviewText("ReviewPoliciesPending", UiText.SetupReviewPoliciesPending);

        ReviewText("ReviewTemporaryMacTitle", UiText.SetupTemporaryMacTitle);
        ReviewText("ReviewTemporaryMacWarning", UiText.SetupTemporaryMacWarning);
        ReviewText("ReviewWifiSettingsLabel", UiText.SetupOpenWifiSettings);
        Find<X.HyperlinkButton>("ReviewWifiSettings").Click += (_, _) => OpenWifiSettings();
        ReviewText("ReviewMacAcknowledgeLabel", UiText.SetupTemporaryMacAcknowledge);
        _temporaryMacAcknowledgeCheckBox.Checked += OnMacAcknowledgementChanged;
        _temporaryMacAcknowledgeCheckBox.Unchecked += OnMacAcknowledgementChanged;

        // A fast reply can finish the slide before WinUI loads the action it reveals.
        _refreshDeviceButton.Loaded += OnReviewActionLoaded;
        _deviceNameTextBox.Loaded += OnReviewActionLoaded;
        _temporaryMacAcknowledgeCheckBox.Loaded += OnReviewActionLoaded;
    }

    private void OnMacAcknowledgementChanged(object sender, RoutedEventArgs args)
    {
        if (_disposed || _currentStep != FinishStep) return;
        HideError();
        UpdateNavigationState();
    }

    internal readonly record struct DeviceStepState(
        bool IsRegistered, bool CanRegister, bool ShowMacWarning, bool CanContinue)
    {
        public bool ShowRegistration(bool registering) => CanRegister || (registering && !IsRegistered);
    }

    internal static DeviceStepState ResolveDeviceStepState(
        bool busy, bool currentCheck, bool registered, bool hasMac, bool temporaryMac, bool acknowledged)
    {
        var verified = currentCheck && hasMac;
        var known = verified && registered;
        var warning = hasMac && temporaryMac;
        return new DeviceStepState(known, verified && !registered && !busy, warning,
            known && !busy && (!warning || acknowledged));
    }

    private DeviceStepState CurrentDeviceStepState => ResolveDeviceStepState(
        _deviceOperationInProgress, _checkedDeviceSignature == GetDeviceSignature(), _deviceRegistered,
        _displayedDeviceMac.Length != 0, _temporaryMacDetected, _temporaryMacAcknowledgeCheckBox.IsChecked == true);

    private void ResetDeviceCheck()
    {
        _deviceRegistered = false;
        _registeredDeviceName = string.Empty;
        _checkedDeviceSignature = null;
        _reviewResult = null;
    }

    private void UpdateDeviceIdentity()
    {
        MacAddressInspector.TryNormalize(_snapshot?.ActiveMac, out var mac);
        if (_displayedDeviceMac != mac)
        {
            _displayedDeviceMac = mac;
            _temporaryMacDetected = MacAddressInspector.IsLocallyAdministered(mac);
            _temporaryMacAcknowledgeCheckBox.IsChecked = false;
            ResetDeviceCheck();
        }

        UpdateDeviceControls();
    }

    private void UpdateDeviceControls()
    {
        if (_disposed) return;
        if (_currentStep == FinishStep)
        {
            if (_moving) _reviewUpdatePending = true;
            else UpdateReviewState(CurrentDeviceStepState);
        }
        UpdateNavigationState();
        FocusReviewAction();
    }

    private void OnReviewActionLoaded(object sender, RoutedEventArgs args) => FocusReviewAction();

    private void FocusReviewAction()
    {
        if (_disposed || _currentStep != FinishStep || _moving || _deviceOperationInProgress || _reviewUpdatePending ||
            _root.XamlRoot is not { } root || !ReferenceEquals(FocusManager.GetFocusedElement(root), _pages[FinishStep]))
        {
            return;
        }

        var state = CurrentDeviceStepState;
        X.Control action = state.CanContinue ? _nextButton : state.CanRegister ? _deviceNameTextBox :
            state.IsRegistered && state.ShowMacWarning ? _temporaryMacAcknowledgeCheckBox : _refreshDeviceButton;
        action.Focus(FocusState.Programmatic);
    }

    private void UpdateReviewState(DeviceStepState state)
    {
        // Retain the editor while the router saves. Only a verified host unlocks the diagram.
        var showRegistration = state.ShowRegistration(_registeringDevice);
        var showWarning = state.ShowMacWarning && (showRegistration || state.IsRegistered);
        var revealDiagram = state.IsRegistered && _reviewDiagram.Visibility == Visibility.Collapsed;
        var layoutChanged = (_registrationForm.Visibility == Visibility.Visible) != showRegistration ||
                            (_reviewDiagram.Visibility == Visibility.Visible) != state.IsRegistered ||
                            (_temporaryMacPanel.Visibility == Visibility.Visible) != showWarning;
        var result = ReviewStatus(showRegistration);
        var statusChanged = (_reviewProgress.Visibility == Visibility.Visible) != (result.Status == TestStatus.Progress);

        Show(_registrationForm, showRegistration);
        _registrationProgress.IsIndeterminate = _reviewActive && showRegistration && !state.CanRegister;
        Show(_registrationProgress, showRegistration && !state.CanRegister);
        if (showRegistration) UpdateRegistration(state);

        Show(_temporaryMacPanel, showWarning);
        if (showWarning)
        {
            var wireless = ActiveAdapter?.IsWireless == true;
            Show(Find<X.HyperlinkButton>("ReviewWifiSettings"), wireless);
            ReviewText("ReviewTemporaryMacInstructions", wireless
                ? $"{UiText.SetupTemporaryMacWifi} {UiText.SetupTemporaryMacReconnect}"
                : UiText.SetupTemporaryMacWired);
        }

        Show(_reviewDiagram, state.IsRegistered);
        if (state.IsRegistered) UpdateReviewDiagram();
        _reviewSignal.SetActive(_reviewActive && state.IsRegistered);
        UpdateReviewPage(state, showRegistration, result);
        if (!_reviewActive) return;
        if (layoutChanged) AnimateIn(_reviewContent, 210);
        else if (statusChanged) AnimateIn(Find<X.Grid>("ReviewStatus"), 150);
        if (revealDiagram)
        {
            // Even an immediate reply should leave the entire confirmation visible.
            _reviewSignal.PlayConfirmation(_moving ? _travel.Duration : 0);
        }
    }

    private void UpdateRegistration(DeviceStepState state)
    {
        _deviceNameTextBox.IsEnabled = state.CanRegister;
        _registerDeviceButton.IsEnabled = state.CanRegister;
        _registerDeviceButton.Content = state.CanRegister ? UiText.SetupRegisterDevice : UiText.SetupRegisteringDeviceShort;
        Show(Find<X.TextBlock>("ReviewRegistrationHint"), state.CanRegister);
        Show(Find<X.TextBlock>("ReviewRegisteringHint"), !state.CanRegister);
        // The private-address warning takes the place of the passive policy preview.
        Show(Find<X.Grid>("ReviewPendingPolicies"), !state.ShowMacWarning && !_shortReview);
        var network = _snapshot?.ActiveNetworkName;
        var adapter = ActiveAdapterName;
        ReviewText("ReviewConnectionSummary", string.IsNullOrWhiteSpace(network) ? adapter ?? UiText.SetupDeviceUnavailable
            : string.IsNullOrWhiteSpace(adapter) || adapter == network ? network : $"{network}   ·   {adapter}");
        ReviewText("ReviewMacSummary", _displayedDeviceMac);
    }
}
