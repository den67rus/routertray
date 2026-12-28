using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    internal enum WelcomePhase { Detecting, Searching, Found, Missing, Manual }
    internal enum WelcomeLink { Unknown, Wifi, Ethernet }

    internal readonly record struct WelcomeStatus(
        WelcomePhase Phase, WelcomeLink Link, string Connection, string NetworkName, string Router, string Gateway);

    private WelcomeSignal _welcomePicture = null!;
    private WelcomeStatus? _displayedWelcome;
    private TrayMenuPreview _trayPreview = null!;
    private X.Grid _welcomeCaptions = null!;
    private X.HyperlinkButton _retryWelcome = null!;

    internal static WelcomeStatus CreateWelcomeStatus(
        InterfaceSnapshot? snapshot, RouterHttpsResult? discovery, bool detectingNetwork, bool searching)
    {
        // On retry the old snapshot is still available until Windows returns the new one.
        if (detectingNetwork)
        {
            return new(WelcomePhase.Detecting, WelcomeLink.Unknown, UiText.SetupWelcomeDetecting,
                string.Empty, UiText.SetupStepRouter, string.Empty);
        }

        var active = snapshot?.Interfaces.FirstOrDefault(adapter =>
            string.Equals(adapter.Id, snapshot.ActiveInterfaceId, StringComparison.OrdinalIgnoreCase));
        var (link, connection, network) = active switch
        {
            { IsWireless: true } => (WelcomeLink.Wifi, UiText.SetupWelcomeWifi,
                snapshot?.ActiveNetworkName?.Trim() ?? string.Empty),
            { IsEthernet: true } => (WelcomeLink.Ethernet, "Ethernet", string.Empty),
            _ => (WelcomeLink.Unknown, UiText.SetupWelcomeConnection, string.Empty)
        };

        if (searching)
        {
            return new(WelcomePhase.Searching, link, connection, network, UiText.SetupWelcomeSearching, string.Empty);
        }

        if (string.IsNullOrWhiteSpace(snapshot?.ActiveGateway) || discovery is not { IsRecognized: true } router)
        {
            return new(WelcomePhase.Missing, link, connection, network, UiText.SetupWelcomeMissing, string.Empty);
        }

        var name = !string.IsNullOrWhiteSpace(router.ModelName) ? router.ModelName
            : router.Brand != RouterBrand.Unknown ? router.Brand.ToString() : UiText.SetupRouterFound;
        return new(WelcomePhase.Found, link, connection, network, name, snapshot.ActiveGateway);
    }

    private void InitializeWelcomePage()
    {
        Find<X.TextBlock>("WelcomeTitle").Text =
            _isAddingProfile ? UiText.SetupAddProfileWelcomeTitle : UiText.SetupWelcomeTitle;
        Find<X.TextBlock>("WelcomeSubtitle").Text =
            _isAddingProfile ? UiText.SetupAddProfileWelcomeSubtitle : UiText.SetupWelcomeSubtitle;
        Find<X.TextBlock>("WelcomeDevice").Text = UiText.SetupDeviceTitle;
        Find<X.TextBlock>("WelcomeRetryLabel").Text = UiText.TokenHttpsRetry;
        Find<X.TextBlock>("WelcomeTrayTitle").Text = UiText.SetupWelcomeTrayTitle;
        Find<X.TextBlock>("WelcomeTrayInstruction").Text = UiText.SetupWelcomeTrayInstruction;
        Find<X.TextBlock>("WelcomeWizardHint").Text = UiText.SetupWelcomeWizardHint;
        _welcomePicture = new WelcomeSignal(Find<X.Image>("WelcomeSignal"));
        _welcomeCaptions = Find<X.Grid>("WelcomeCaptions");
        _retryWelcome = Find<X.HyperlinkButton>("WelcomeRetry");
        AutomationProperties.SetName(_retryWelcome, UiText.TokenHttpsRetry);
        _retryWelcome.Click += (_, _) => RetryHttpsDiscovery();
        _trayPreview = new TrayMenuPreview(this);

        var preview = Find<X.Viewbox>("TrayPreview");
        var instructions = Find<X.StackPanel>("WelcomeInstructions");
        Find<X.Grid>("WelcomeIntroduction").SizeChanged += (_, e) =>
        {
            var stack = e.NewSize.Width < 510;
            X.Grid.SetColumnSpan(instructions, stack ? 2 : 1);
            X.Grid.SetRow(preview, stack ? 1 : 0);
            X.Grid.SetColumn(preview, stack ? 0 : 1);
            X.Grid.SetColumnSpan(preview, stack ? 2 : 1);
        };

        var diagram = Find<X.Viewbox>("WelcomeDiagram");
        var divider = Find<X.Border>("WelcomeDivider");
        Find<FrameworkElement>("WelcomePage").SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Height < 590;
            diagram.Margin = new Thickness(0, compact ? 14 : 42, 0, 6);
            divider.Margin = new Thickness(0, compact ? 8 : 22, 0, compact ? 8 : 20);
        };
    }

    private void SetWelcomeActive(bool active)
    {
        _welcomePicture.SetActive(active);
        _trayPreview.SetActive(active);
    }

    private void DisposeWelcomePage()
    {
        _trayPreview.Dispose();
        _welcomePicture.Dispose();
    }

    private void UpdateWelcomePage()
    {
        var status = CreateWelcomeStatus(_snapshot, _routerDiscovery, _detectingNetwork, _tokenUrlLookup.IsSearching);
        if (_displayedWelcome == status) return;
        UpdateWelcomeCaptions(status);
        if (_displayedWelcome is not null)
        {
            AnimateIn(_welcomeCaptions);
        }
        _displayedWelcome = status;
        _welcomePicture.SetStatus(status.Phase, status.Link);
        _trayPreview.SetSearching(status.Phase is WelcomePhase.Detecting or WelcomePhase.Searching);
    }

    private void UpdateWelcomeCaptions(WelcomeStatus status)
    {
        var detecting = status.Phase == WelcomePhase.Detecting;
        var searching = status.Phase == WelcomePhase.Searching;
        var connection = Find<X.TextBlock>("WelcomeConnection");
        X.Grid.SetColumnSpan(connection, status.Link == WelcomeLink.Ethernet ? 2 : 1);
        connection.Text = status.Connection;
        connection.Style = (Style)_welcomeCaptions.Resources[
            detecting ? "Searching" : status.Link == WelcomeLink.Unknown ? "Detail" : "Status"];
        var network = Find<X.TextBlock>("WelcomeNetwork");
        network.Text = detecting ? UiText.SetupWelcomeConnection : status.NetworkName;
        X.ToolTipService.SetToolTip(network, status.NetworkName.Length > 0 ? status.NetworkName : null);
        var router = Find<X.TextBlock>("WelcomeRouter");
        router.Text = status.Router;
        router.Style = (Style)_welcomeCaptions.Resources[detecting ? "Detail" : searching ? "Searching" : "Status"];
        Find<X.TextBlock>("WelcomeGateway").Text = searching ? UiText.SetupWelcomeBrands : status.Gateway;
        Show(_retryWelcome, status.Phase == WelcomePhase.Missing);
    }
}
