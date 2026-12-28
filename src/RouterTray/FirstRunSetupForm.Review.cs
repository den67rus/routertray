using System.Net.Http;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    private ReviewResult? _reviewResult;
    private X.StackPanel _reviewContent = null!;
    private X.Button _refreshDeviceButton = null!;
    private X.ProgressBar _reviewProgress = null!;
    private X.CheckBox _autoStartCheckBox = null!;
    private bool _shortReview;
    private bool _reviewActive;

    internal readonly record struct ReviewResult(TestStatus Status, string Title, string Description);

    internal readonly record struct ReviewSummary(string Address, string Authentication, string Network);

    internal static ReviewSummary CreateReviewSummary(
        RouterProfile profile, InterfaceSnapshot? snapshot, bool automaticSelection)
    {
        var endpoint = RouterEndpoint.Resolve(profile.RouterUrl, snapshot?.ActiveGateway);
        var authentication = profile.AuthMode == RouterAuthMode.AccessToken
            ? UiText.SettingsAuthModeAccessToken
            : $"{UiText.SettingsAuthModePassword}  ·  {profile.Login}";
        var network = UiText.SetupNetworkNotBound;
        if (automaticSelection && snapshot?.ActiveNetworkId is { } id && profile.IsBoundTo(id))
        {
            network = UiText.SetupReviewNetwork(string.IsNullOrWhiteSpace(snapshot.ActiveNetworkName)
                ? id : snapshot.ActiveNetworkName);
        }

        return new(endpoint?.AbsoluteUri ?? UiText.SetupAutomaticAddressUnavailable,
            authentication, network);
    }

    internal static ReviewResult ReviewPolicies(int count) => count == 0
        ? new(TestStatus.Warning, UiText.SetupReviewNoPolicies, UiText.SetupReviewCreatePolicies)
        : new(TestStatus.Success, UiText.SetupReviewConnected, UiText.SetupReviewPolicies(count));

    private static ReviewResult ReviewError(string message) => new(TestStatus.Error, UiText.SetupReviewError, message);

    internal static ReviewResult ReviewFailure(Exception error, string? networkName) => error switch
    {
        KeeneticAuthException auth => ReviewError(UiText.SetupConnectionAuthFailed(auth)),
        OperationCanceledException when !string.IsNullOrWhiteSpace(networkName) =>
            new(TestStatus.Error, UiText.SetupReviewTimeout, UiText.SetupReviewCheckNetwork(networkName)),
        OperationCanceledException => ReviewError(UiText.SetupConnectionTimeout),
        HttpRequestException => ReviewError(UiText.SetupConnectionUnreachable),
        KeeneticRequestException => ReviewError(UiText.SetupConnectionApiFailed),
        _ => ReviewError(UiText.UnexpectedErrorMessage)
    };

    private void InitializeReviewPage()
    {
        _reviewContent = Find<X.StackPanel>("ReviewContent");
        _refreshDeviceButton = Find<X.Button>("ReviewRefresh");
        _reviewProgress = Find<X.ProgressBar>("ReviewProgress");
        _autoStartCheckBox = Find<X.CheckBox>("ReviewAutoStart");

        ReviewText("ReviewRefreshLabel", UiText.SetupRecheckDevice);
        AutomationProperties.SetName(_refreshDeviceButton, UiText.SetupRecheckDevice);
        X.ToolTipService.SetToolTip(_refreshDeviceButton, UiText.SetupRecheckDevice);
        _refreshDeviceButton.Click += (_, _) => Post(async () => await CheckDeviceRegistrationAsync(refreshNetwork: true));
        foreach (var name in new[] { "ReviewStatusLink", "ReviewProfileLink" })
        {
            var link = Find<X.HyperlinkButton>(name);
            ReviewText(name + "Label", UiText.SetupOpenRouter);
            AutomationProperties.SetName(link, UiText.SetupOpenRouter);
            link.Click += (_, _) => OpenRouterAddress(ResolveEndpointFromInputs());
        }

        ReviewText("ReviewProfileTitle", UiText.SetupReviewProfile);
        ReviewText("ReviewNameLabel", UiText.SettingsProfileName);
        ReviewText("ReviewAddressLabel", UiText.SetupReviewAddress);
        ReviewText("ReviewAuthLabel", UiText.SetupSummaryAuthentication);
        ReviewText("ReviewNetworkLabel", UiText.SetupReviewAutoSelect);
        ReviewText("ReviewHintLabel", _isAddingProfile ? UiText.SetupReviewHint : UiText.SetupTrayHint);
        ReviewText("ReviewLaterLabel", UiText.SetupReviewLater);
        ReviewText("ReviewAutoStartLabel", UiText.SettingsAutoStart);
        _autoStartCheckBox.IsChecked = _workingSettings.AutoStart;

        InitializeRegistration();
        InitializeReviewDiagram();
        _reviewContent.SizeChanged += OnReviewSizeChanged;
        _pages[FinishStep].SizeChanged += OnReviewViewportChanged;
    }

    private void ReviewText(string name, string text) => Find<X.TextBlock>(name).Text = text;

    private void OnReviewViewportChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Height < 590;
        if (_shortReview == compact || _disposed) return;
        _shortReview = compact;
        if (_currentStep == FinishStep) UpdateDeviceControls();
    }

    private void OnReviewSizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs args)
    {
        if (_disposed || args.NewSize.Width == args.PreviousSize.Width) return;
        var narrow = args.NewSize.Width < 540;
        Find<X.TextBlock>("ReviewTitle").FontSize = narrow ? 22 : 28;
        Show(Find<X.TextBlock>("ReviewRefreshLabel"), !narrow);
        Show(Find<X.TextBlock>("ReviewStatusLinkLabel"), !narrow);
        Show(Find<X.TextBlock>("ReviewProfileLinkLabel"), !narrow);
        // A long localized button and a device name must never compete for the last few pixels.
        X.Grid.SetColumnSpan(_deviceNameTextBox, narrow ? 2 : 1);
        X.Grid.SetRow(_registerDeviceButton, narrow ? 1 : 0);
        X.Grid.SetColumn(_registerDeviceButton, narrow ? 0 : 1);
        X.Grid.SetColumnSpan(_registerDeviceButton, narrow ? 2 : 1);
        _registerDeviceButton.Margin = new Thickness(0, narrow ? 8 : 0, 0, 0);
    }

    private void SetReviewActive(bool active)
    {
        _reviewActive = active;
        _reviewSignal.SetActive(active && _reviewDiagram.Visibility == Visibility.Visible);
        _reviewProgress.IsIndeterminate = active && _reviewProgress.Visibility == Visibility.Visible;
        _registrationProgress.IsIndeterminate = active && _registrationProgress.Visibility == Visibility.Visible;
    }

    private void DisposeReviewPage()
    {
        _reviewContent.SizeChanged -= OnReviewSizeChanged;
        _pages[FinishStep].SizeChanged -= OnReviewViewportChanged;
        SetReviewActive(false);
        _reviewSignal.Dispose();
    }

    private ReviewResult ReviewStatus(bool showRegistration) => showRegistration
        ? new ReviewResult(TestStatus.Success, UiText.SetupReviewConnected, string.Empty)
        : _reviewResult ?? new ReviewResult(TestStatus.Progress, UiText.SetupTestingConnection, UiText.SetupCheckingDevice);

    private void UpdateReviewPage(DeviceStepState state, bool showRegistration, ReviewResult result)
    {
        var compact = state.ShowMacWarning || _shortReview;
        _reviewContent.Spacing = compact ? 8 : _isAddingProfile ? 19 : 13;
        Find<X.StackPanel>("ReviewProfileRows").Spacing = compact ? 6 : _isAddingProfile ? 15 : 10;
        ReviewText("ReviewTitle", state.IsRegistered ? UiText.SetupReviewDeviceTitle : UiText.SetupReviewTitle);
        UpdateReviewStatus(state, showRegistration, result);
        UpdateReviewProfile(state, showRegistration);
        Show(_autoStartCheckBox, !_isAddingProfile && state.IsRegistered);
        ShowReviewNote("ReviewHint", state.IsRegistered && !state.ShowMacWarning && result.Status == TestStatus.Success);
        ShowReviewNote("ReviewLater", state.IsRegistered && result.Status == TestStatus.Error);
    }

    private void UpdateReviewStatus(DeviceStepState state, bool showRegistration, ReviewResult result)
    {
        Show(Find<X.FontIcon>("ReviewProgressIcon"), result.Status == TestStatus.Progress);
        Show(Find<X.FontIcon>("ReviewSuccessIcon"), result.Status == TestStatus.Success);
        Show(Find<X.FontIcon>("ReviewWarningIcon"), result.Status == TestStatus.Warning);
        Show(Find<X.FontIcon>("ReviewErrorIcon"), result.Status == TestStatus.Error);
        ReviewText("ReviewStatusTitle", state.IsRegistered && result.Status == TestStatus.Error
            ? UiText.PoliciesLoadFailedMenu : result.Title);
        ReviewText("ReviewStatusDescription", showRegistration ? RegistrationRouterIdentity() : result.Description);
        // Keep the profile rows still when the progress bar gives way to the result.
        Show(Find<X.Grid>("ReviewProgressSlot"), !showRegistration);
        _reviewProgress.IsIndeterminate = _reviewActive && result.Status == TestStatus.Progress;
        Show(_reviewProgress, result.Status == TestStatus.Progress);
        AutomationProperties.SetName(_reviewProgress, result.Description);
    }

    private string RegistrationRouterIdentity()
    {
        var model = AutomaticAddress ? _routerDiscovery?.ModelName : ManualAddressModel();
        var address = AutomaticAddress ? _snapshot?.ActiveGateway : GetNetworkLookupUriFromInputs()?.Authority;
        var name = model ?? _profileNameTextBox.Text.Trim();
        return string.IsNullOrEmpty(address) ? name : $"{name}   ·   {address}";
    }

    private void UpdateReviewProfile(DeviceStepState state, bool showRegistration)
    {
        var summary = CreateReviewSummary(_profile, _snapshot, _workingSettings.AutomaticProfileSelection);
        var statusLink = Find<X.HyperlinkButton>("ReviewStatusLink");
        var profileLink = Find<X.HyperlinkButton>("ReviewProfileLink");
        Show(statusLink, showRegistration);
        Show(profileLink, !showRegistration);
        var link = showRegistration ? statusLink : profileLink;
        link.IsEnabled = ResolveEndpointFromInputs() is not null;
        AutomationProperties.SetHelpText(link, summary.Address);
        X.ToolTipService.SetToolTip(link, $"{UiText.SetupOpenRouter} · {summary.Address}");
        Show(Find<X.Grid>("ReviewNameRow"), state.IsRegistered);
        ReviewText("ReviewName", _profile.Name);
        ReviewText("ReviewAddress", summary.Address);
        ReviewText("ReviewAuth", summary.Authentication);
        Find<X.FontIcon>("ReviewNetworkIcon").Glyph = ActiveAdapter?.IsWireless == true ? "\uE701" : "\uE839";
        ReviewText("ReviewNetwork", summary.Network);
    }

    private void ShowReviewNote(string name, bool visible)
    {
        var note = Find<X.Grid>(name);
        if (visible == (note.Visibility == Visibility.Visible)) return;
        Show(note, visible);
        if (visible && _reviewActive) AnimateIn(note, 180);
    }
}
