namespace RouterTray.Tests;

public sealed class SetupTokenEntryTests
{
    [Theory]
    [InlineData(null, null, true)]
    [InlineData("https://router.example/", null, false)]
    [InlineData(null, "http://192.168.1.1/remoteAccess/NDNS", false)]
    public void RecognizedRouter_KeepsHeaderRetryWhenHttpsIsUnverifiedAndSetupIsUnavailable(
        string? endpoint, string? setup, bool expectedRetry)
    {
        var network = new InterfaceSnapshot([], "wifi", null, "192.168.1.1", null, null);
        var result = new RouterHttpsResult(
            endpoint is null ? null : new Uri(endpoint),
            setup is null ? null : new Uri(setup), RouterBrand.Keenetic);
        var status = FirstRunSetupForm.CreateWelcomeStatus(network, result, detectingNetwork: false, searching: false);
        var state = FirstRunSetupForm.ResolveTokenEntryState(
            automaticAddress: true, result.Endpoint, searching: false, canConfigure: result.SetupPage is not null);

        Assert.Equal(FirstRunSetupForm.WelcomePhase.Found, status.Phase);
        Assert.Equal(expectedRetry, FirstRunSetupForm.ShowRouterRetry(status.Phase, state));
    }
}
