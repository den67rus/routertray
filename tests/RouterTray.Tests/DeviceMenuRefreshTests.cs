using System.Net;

namespace RouterTray.Tests;

public sealed class DeviceMenuRefreshTests
{
    private const string Local = "02:00:00:00:00:01";
    private const string Tv = "02:00:00:00:00:02";

    [Fact]
    public async Task ReopeningReloadsPolicyNamesAndRemovesObsoleteCommands()
    {
        var handler = new MenuHandler();
        using var client = CreateClient(handler);
        var first = await TrayForm.LoadDeviceMenuAsync(client, Local, CancellationToken.None);
        var state = CreateState(first);
        var target = new DeviceTarget(state.ProfileId!, Tv);
        var oldChoice = state.DevicePolicies(target).Single(item => item.Id == "P1");
        Assert.Equal("VPN", oldChoice.Text);
        Assert.Equal(Tv, Assert.Single(first.Devices.Items).MacAddress);

        handler.Policies = """{"P1":{"description":"Direct"},"P3":{"description":"Work"}}""";
        var next = await TrayForm.LoadDeviceMenuAsync(client, Local, CancellationToken.None);
        state = state with { Devices = next.Devices, Policies = next.Policies.WithSelectionFrom(state.Policies) };
        var choices = state.DevicePolicies(target).ToList();
        Assert.DoesNotContain(oldChoice, choices);
        Assert.DoesNotContain(choices, item => item.Id == "P2");
        Assert.Contains(choices, item => item.Id == "P3" && item.Text == "Work");
        Assert.Equal("Direct", Assert.Single(choices, item => item.Selected).Text);
        Assert.Equal("Direct", Assert.Single(state.DeviceRows()).Policy);
        Assert.True(state.Policies.IsDefaultSelected);
        Assert.Equal(2, handler.PolicyReads);
    }

    [Fact]
    public async Task FailedPolicyReadKeepsDevicesButCannotOfferCachedRoutes()
    {
        var handler = new MenuHandler();
        using var client = CreateClient(handler);
        var state = CreateState(await TrayForm.LoadDeviceMenuAsync(client, Local, CancellationToken.None));
        var target = new DeviceTarget(state.ProfileId!, Tv);
        Assert.NotEmpty(state.DevicePolicies(target));

        handler.Policies = null;
        var result = await TrayForm.LoadDeviceMenuAsync(client, Local, CancellationToken.None);
        Assert.NotNull(result.PolicyError);
        state = state with { Devices = result.Devices };
        Assert.Equal("P1", Assert.Single(state.DeviceRows()).Policy);
        Assert.Empty(state.DevicePolicies(target, includeDisabled: true));

        handler.Policies = """{"P1":{"description":"Updated"}}""";
        result = await TrayForm.LoadDeviceMenuAsync(client, Local, CancellationToken.None);
        state = state with { Devices = result.Devices, Policies = result.Policies };
        Assert.Equal("Updated", Assert.Single(state.DevicePolicies(target), item => item.Selected).Text);
    }

    [Fact]
    public void OpenDuringNetworkChangeDefersUntilConnectionIsReadyForSameProfile()
    {
        using var connection = new CancellationTokenSource();
        connection.Cancel();
        var pending = DeviceSnapshot.BeginRefresh(null, connection.Token);
        Assert.Null(pending);

        using var reconnected = new CancellationTokenSource();
        var loading = DeviceSnapshot.BeginRefresh(pending, reconnected.Token);
        Assert.True(loading?.Loading);
        Assert.False(loading?.Failed);
        Assert.Null(DeviceSnapshot.BeginRefresh(loading, reconnected.Token));
        Assert.Null(DeviceSnapshot.BeginRefresh(new DeviceSnapshot([], ApplyingMac: Tv), reconnected.Token));
        Assert.True(DeviceSnapshot.BeginRefresh(new DeviceSnapshot([], Failed: true), reconnected.Token)?.Loading);
    }

    private static TrayMenuState CreateState(TrayForm.DeviceMenuResult result)
    {
        var settings = new AppSettings { ShowDevicesInTray = true };
        return new TrayMenuState(settings, settings.SelectedProfile!.Id, null, false,
            result.Policies.WithDefaultSelected(), Devices: result.Devices);
    }

    private static KeeneticClient CreateClient(HttpMessageHandler handler) =>
        new(new Uri("https://router.example/"), RouterAuthMode.AccessToken, "", "", "test", handler);

    private sealed class MenuHandler : HttpMessageHandler
    {
        public string? Policies { get; set; } = """{"P1":{"description":"VPN"},"P2":{"description":"Old"}}""";
        public int PolicyReads { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/rci/show/rc/ip/policy") PolicyReads++;
            var json = path switch
            {
                "/rci/known/host" => """[{"mac":"020000000001","name":"PC"},{"mac":"020000000002","name":"TV"}]""",
                "/rci/show/ip/hotspot" => "[]",
                "/rci/ip/hotspot/host" => """{"020000000002":{"policy":"P1"}}""",
                "/rci/show/rc/ip/policy" => Policies,
                _ => throw new InvalidOperationException(path)
            };
            return Task.FromResult(new HttpResponseMessage(json == null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent(json ?? "{}")
            });
        }
    }
}
