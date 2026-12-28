using Microsoft.UI.Xaml.Automation;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    private WelcomeSignal _reviewSignal = null!;
    private X.StackPanel _reviewDiagram = null!;

    private NetworkInterfaceInfo? ActiveAdapter => _snapshot?.Interfaces.FirstOrDefault(adapter =>
        string.Equals(adapter.Id, _snapshot.ActiveInterfaceId, StringComparison.OrdinalIgnoreCase));

    private string? ActiveAdapterName => ActiveAdapter is { } adapter
        ? string.IsNullOrWhiteSpace(adapter.Description) ? adapter.Name : adapter.Description
        : null;

    private void InitializeReviewDiagram()
    {
        _reviewDiagram = Find<X.StackPanel>("ReviewDiagram");
        _reviewSignal = new WelcomeSignal(Find<X.Image>("ReviewSignal")) { ComputerRegistered = true };
    }

    private void UpdateReviewDiagram()
    {
        var status = CreateWelcomeStatus(_snapshot, _routerDiscovery, detectingNetwork: false, searching: false);
        _reviewSignal.SetStatus(WelcomePhase.Found, status.Link);
        var span = status.Link == WelcomeLink.Ethernet ? 2 : 1;
        X.Grid.SetColumnSpan(Find<X.TextBlock>("ReviewConnection"), span);
        X.Grid.SetColumnSpan(Find<X.TextBlock>("ReviewAdapter"), span);
        Caption("ReviewComputer", UiText.SetupDeviceName, string.IsNullOrWhiteSpace(_registeredDeviceName)
            ? UiText.SetupDeviceTitle : _registeredDeviceName);
        Caption("ReviewMac", UiText.SetupDeviceMacAddress, _displayedDeviceMac);
        var network = _snapshot?.ActiveNetworkName;
        Caption("ReviewConnection", UiText.SetupDeviceConnection, !string.IsNullOrWhiteSpace(network) ? network
            : status.Link == WelcomeLink.Unknown ? UiText.SetupDeviceConnection : status.Connection);
        Caption("ReviewAdapter", UiText.SetupDeviceAdapter, ActiveAdapterName);
        // A manual destination may be unrelated to the automatically discovered gateway.
        Caption("ReviewRouter", UiText.SetupStepRouter, (AutomaticAddress && status.Phase == WelcomePhase.Found
            ? status.Router : ManualAddressModel()) ?? UiText.SetupStepRouter);
        Caption("ReviewGateway", UiText.SetupReviewAddress, AutomaticAddress ? _snapshot?.ActiveGateway : _manualRouterUri?.Authority);

        void Caption(string name, string description, string? value)
        {
            var caption = Find<X.TextBlock>(name);
            caption.Text = value ?? string.Empty;
            AutomationProperties.SetHelpText(caption, description);
            X.ToolTipService.SetToolTip(caption, value);
        }
    }
}
