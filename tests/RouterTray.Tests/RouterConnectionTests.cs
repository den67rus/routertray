namespace RouterTray.Tests;

public sealed class RouterConnectionTests
{
    private static readonly string Home = Guid.NewGuid().ToString();
    private static readonly string Office = Guid.NewGuid().ToString();

    private static RouterProfile CreateProfile() => new()
    {
        Networks = [new RouterNetworkBinding { NetworkId = Home }],
        PreferredInterfaceId = "wifi"
    };

    private static InterfaceSnapshot Snapshot(string? wifiNetwork, bool homeConnected)
    {
        var wifi = new NetworkInterfaceInfo("wifi", "Wi-Fi", "", "02:00:00:00:00:01",
            "192.168.1.1", wifiNetwork, null, IsUp: true, IsActive: true, IsPreferred: true);
        var lan = new NetworkInterfaceInfo("lan", "Ethernet", "", "02:00:00:00:00:02",
            "192.168.2.1", Home, "Home", IsUp: homeConnected, IsActive: false, IsPreferred: false);
        return new([wifi, lan], wifi.Id, wifi.MacAddress, wifi.Gateway, wifi.NetworkId, wifi.NetworkName);
    }

    [Fact]
    public void AutomaticProfile_DoesNotSendCredentialsToPreferredAdaptersUnrelatedGateway()
    {
        var profile = CreateProfile();
        var settings = new AppSettings { Profiles = [profile] };
        var snapshot = Snapshot(Office, homeConnected: true);
        var selection = RouterProfileSelector.Resolve(settings, snapshot);

        Assert.Same(profile, selection.Profile);
        Assert.Equal("lan", selection.MatchedInterfaceId);
        Assert.Null(NetworkInterfaceService.ResolveRouterUri(profile, snapshot, true));
        Assert.Null(NetworkInterfaceService.ResolveRouterUri(profile, Snapshot(null, false), true));
    }

    [Fact]
    public void AutomaticProfile_WithExplicitUrlStillRequiresAConnectedBoundNetwork()
    {
        var profile = CreateProfile();
        profile.RouterUrl = "https://home.example:8443/";
        Assert.Equal(new Uri(profile.RouterUrl),
            NetworkInterfaceService.ResolveRouterUri(profile, Snapshot(Office, true), true));
        Assert.Null(NetworkInterfaceService.ResolveRouterUri(profile, Snapshot(Office, false), true));
    }

    [Fact]
    public void GatewayDiscovery_PreservesBoundManualAndLegacyProfiles()
    {
        var profile = CreateProfile();
        var gateway = new Uri("http://192.168.1.1/");
        Assert.Equal(gateway, NetworkInterfaceService.ResolveRouterUri(profile, Snapshot(Home, false), true));
        Assert.Equal(gateway, NetworkInterfaceService.ResolveRouterUri(profile, Snapshot(Office, false), false));
        profile.Networks.Clear();
        Assert.Equal(gateway, NetworkInterfaceService.ResolveRouterUri(profile, Snapshot(null, false), true));
    }

    [Fact]
    public void ClearingEditedProfiles_RemovesOldRouterPoliciesEvenWhenIdsAreReused()
    {
        var cache = new ProfilePolicyCache();
        cache.Activate(Home);
        cache.Update(PolicyMenuSnapshot.FromRouter([new PolicyInfo("P0", "Home VPN")], "P0"));
        cache.Activate(Office);
        cache.Update(PolicyMenuSnapshot.FromRouter([new PolicyInfo("P0", "Office")], "P0"));

        cache.Clear();

        Assert.Equal(PolicyMenuLoadState.Loading, cache.Current.State);
        var updated = PolicyMenuSnapshot.FromRouter([new PolicyInfo("P1", "Direct")], "P1");
        cache.Update(updated);
        cache.Activate(Home);
        Assert.Empty(cache.Current.Policies);
        cache.Activate(Office);
        Assert.Same(updated, cache.Current);
    }
}
