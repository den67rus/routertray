using System.Net;

namespace RouterTray.Tests;

public sealed class RouterHttpsDiscoveryTests
{
    private const string Gateway = "192.168.213.1";
    private const string Alias = "198.51.100.94";
    private const string Candidate = "https://test-router.netcraze.link:8443/";

    [Fact]
    public void SelectInterface_RespectsBindingsAndDoesNotUseAnUnrelatedGateway()
    {
        var active = new NetworkInterfaceInfo("wifi", "Wi-Fi", "", "", Gateway, "home", "Home",
            IsUp: true, IsActive: true, IsPreferred: false);
        var other = active with { Id = "lan", IsActive = false, NetworkId = "lab", Gateway = "192.168.7.1" };
        var snapshot = new InterfaceSnapshot([active, other], active.Id, null, Gateway, active.NetworkId, null);

        Assert.Same(active, RouterHttpsDiscovery.SelectInterface(snapshot, null, []));
        Assert.Same(other, RouterHttpsDiscovery.SelectInterface(snapshot, null, ["lab"]));
        Assert.Null(RouterHttpsDiscovery.SelectInterface(snapshot, null, ["office"]));
        Assert.Null(RouterHttpsDiscovery.SelectInterface(snapshot, "wifi", ["lab"]));
        Assert.Null(RouterHttpsDiscovery.SelectInterface(snapshot, "disconnected", []));
    }

    [Theory]
    [InlineData("my.keenetic.net", Alias)]
    [InlineData("my.netcraze.net", Alias)]
    [InlineData("my.keenetic.net", Gateway)]
    public async Task DiscoverAsync_VerifiesBothEndpointsAndPreservesPort(string host, string address)
    {
        var router = new RouterHandler { RedirectHost = host, CandidateAddress = address };

        var result = await DiscoverAsync(router);

        Assert.Equal(new Uri(Candidate), result.Endpoint);
        Assert.Null(result.SetupPage);
        Assert.True(router.CheckedGateway);
        Assert.Equal(new Uri(Candidate + "auth"), router.HttpsRequest);
    }

    [Fact]
    public async Task DiscoverAsync_UsesVerifiedKeeneticIdentityEvenOnNetcrazeDomain()
    {
        var router = new RouterHandler
        {
            GatewayProduct = "Giga",
            GatewayRealm = "Keenetic Giga",
            HttpsProduct = "Giga",
            HttpsRealm = "Keenetic Giga"
        };

        var result = await DiscoverAsync(router);

        Assert.True(router.CheckedGateway);
        Assert.Equal(new Uri(Candidate + "auth"), router.HttpsRequest);
        Assert.Equal(new Uri(Candidate), result.Endpoint);
        Assert.Equal(RouterBrand.Keenetic, result.Brand);
        Assert.Equal("Keenetic Giga", result.ModelName);
    }

    [Theory]
    [InlineData("Giga", "Keenetic Giga", "Keenetic Giga")]
    [InlineData("Titan SE", "Netcraze Titan SE", "Netcraze Titan SE")]
    [InlineData("keenetic Hero 4G+", "router.example", "Keenetic Hero 4G+")]
    [InlineData("NETCRAZE Giga", "Netcraze Giga", "Netcraze Giga")]
    [InlineData("KN-1010", "Keenetic Giga", "Keenetic Giga")]
    [InlineData("Netcraze nc-1013", "my-router.local", "Netcraze NC-1013")]
    [InlineData("Keenetic", "Keenetic Hopper", "Keenetic Hopper")]
    [InlineData("Keenetic", "Keenetic", null)]
    [InlineData("Giga", "Unknown", null)]
    [InlineData("Keenetic", "my-router.local", null)]
    [InlineData("my-router.local", "Keenetic", null)]
    [InlineData("https://example.org", "Keenetic", null)]
    [InlineData("Keenetic <Giga>", "Keenetic", null)]
    [InlineData("Keenetic Giga &Extra", "Keenetic", null)]
    [InlineData("Keenetic Giga12345678901234567890123456789012345678901234567890", "Keenetic", null)]
    public async Task DiscoverAsync_OnlyUsesSafeLocalModelNamesWithoutHttps(
        string product, string realm, string? expectedName)
    {
        var router = new RouterHandler { RedirectHost = null, GatewayProduct = product, GatewayRealm = realm };

        var result = await DiscoverAsync(router);

        Assert.Equal(expectedName, result.ModelName);
        Assert.Null(result.Endpoint);
        Assert.NotNull(result.SetupPage);
    }

    [Fact]
    public async Task DiscoverAsync_CanCombinePanelBrandWithLocalModel()
    {
        var router = new RouterHandler
        {
            RedirectHost = null, GatewayProduct = "Giga", PanelHtml = "<title>NetcrazeOS Web Panel</title>"
        };

        var result = await DiscoverAsync(router);

        Assert.Equal("Netcraze Giga", result.ModelName);
        Assert.Null(result.DnsServiceName);
    }

    [Theory]
    [InlineData("keenetic.name")]
    [InlineData("keenetic.link")]
    [InlineData("keenetic.pro")]
    [InlineData("keenetic.io")]
    [InlineData("netcraze.pro")]
    [InlineData("netcraze.club")]
    [InlineData("netcraze.io")]
    [InlineData("crazedns.ru")]
    public async Task DiscoverAsync_AcceptsRouterDomains(string domain)
    {
        var url = $"https://test-router.{domain}/";
        Assert.Equal(new Uri(url), (await DiscoverAsync(new RouterHandler { Location = url })).Endpoint);
    }

    [Fact]
    public async Task DiscoverAsync_OffersLocalDomainSettingsWhenRouterHasNoHttpsRedirect()
    {
        var router = new RouterHandler { RedirectHost = null };
        var result = await DiscoverAsync(router);

        Assert.Null(result.Endpoint);
        Assert.Equal(new Uri($"http://{Gateway}/remoteAccess/NDNS"), result.SetupPage);
        Assert.Equal(RouterBrand.Unknown, result.Brand);
        Assert.Null(result.DnsServiceName);
        Assert.Null(router.HttpsRequest);
    }

    [Theory]
    [InlineData("TestRouter", "Keenetic Giga", "Keenetic")]
    [InlineData("TestRouter", "Netcraze Giga", "Netcraze")]
    [InlineData("TestRouter", "kEeNeTiC Giga", "Keenetic")]
    [InlineData("TestRouter", "NETCRAZE Giga", "Netcraze")]
    [InlineData("KN-1010", "TestRealm", "Keenetic")]
    [InlineData("NC-1013", "TestRealm", "Netcraze")]
    [InlineData("nc-1013", "TestRealm", "Netcraze")]
    [InlineData("keenetic Giga", "TestRealm", "Keenetic")]
    [InlineData("NETCRAZE Giga", "TestRealm", "Netcraze")]
    public async Task DiscoverAsync_IdentifiesBrandFromHeadersWithoutGuessingService(
        string product, string realm, string expectedBrand)
    {
        var router = new RouterHandler
        {
            RedirectHost = null,
            GatewayProduct = product,
            GatewayRealm = realm,
            PanelHtml = expectedBrand == "Keenetic"
                ? "<title>NetcrazeOS Web Panel</title>"
                : "<title>KeeneticOS Web Panel</title>"
        };

        await AssertNeutralSetupAsync(router, expectedBrand);
    }

    [Theory]
    [InlineData("<title>KeeneticOS Web Panel</title>", "Keenetic")]
    [InlineData("<title>NetcrazeOS Web Panel</title>", "Netcraze")]
    [InlineData("<title>Router</title><body>KeeneticOS Web Panel</body>", "Unknown")]
    public async Task DiscoverAsync_UsesPanelTitleWhenHeadersDoNotIdentifyBrand(
        string html, string expectedBrand)
    {
        var router = new RouterHandler { RedirectHost = null, PanelHtml = html };
        await AssertNeutralSetupAsync(router, expectedBrand);
    }

    private static async Task AssertNeutralSetupAsync(RouterHandler router, string expectedBrand)
    {
        var result = await DiscoverAsync(router);

        Assert.Null(result.Endpoint);
        Assert.Equal(new Uri($"http://{Gateway}/remoteAccess/NDNS"), result.SetupPage);
        Assert.Equal(expectedBrand, result.Brand.ToString());
        Assert.Null(result.DnsServiceName);
        var hint = UiText.TokenHttpsNotFound(result.DnsServiceName);
        Assert.DoesNotContain("KeenDNS", hint);
        Assert.DoesNotContain("CrazeDNS", hint);
        Assert.Null(router.HttpsRequest);
    }

    [Theory]
    [InlineData("<span>KeenDNS</span><span>CrazeDNS</span>", null)]
    [InlineData("<script src='crazedns.js'></script>", null)]
    [InlineData("<script>let unused = '<span>KeenDNS</span>'</script>", null)]
    [InlineData("<!-- <span>CrazeDNS</span> -->", null)]
    [InlineData("<div>Learn more about KeenDNS</div>", null)]
    [InlineData("<span>KeenDNS</span>", "<span>CrazeDNS</span>")]
    [InlineData("<span>KeenDNS</span>", "<title>Router</title>")]
    public async Task DiscoverAsync_AmbiguousPanelKeepsDomainButtonAndNeutralHint(string html, string? other)
    {
        await AssertNeutralSetupAsync(new RouterHandler
        {
            RedirectHost = null, GatewayRealm = "Keenetic Giga", PanelHtml = html, OtherPanelHtml = other
        }, "Keenetic");
    }

    [Fact]
    public async Task DiscoverAsync_IncompletePanelDoesNotConfirmAService()
    {
        await AssertNeutralSetupAsync(new RouterHandler
        {
            RedirectHost = null,
            GatewayRealm = "Keenetic Giga",
            PanelHtml = "<span>KeenDNS</span>" + new string(' ', 10000) + "<span>CrazeDNS</span>"
        }, "Keenetic");
    }

    [Fact]
    public async Task DiscoverAsync_DoesNotSuggestDnsSetupWhenPanelIsUnavailable()
    {
        var router = new RouterHandler { RedirectHost = null, PanelStatus = HttpStatusCode.ServiceUnavailable };
        Assert.Equal(default, await DiscoverAsync(router));
    }

    [Theory]
    [InlineData("<span>CrazeDNS</span>", "CrazeDNS")]
    [InlineData("<label> KeenDNS </label>", "KeenDNS")]
    [InlineData("<script>const data = {vendorDnsName:'CrazeDNS'}</script>", "CrazeDNS")]
    public async Task DiscoverAsync_PrefersExplicitServiceOverHardwareBrand(string html, string expectedService)
    {
        var router = new RouterHandler
        {
            RedirectHost = null,
            GatewayRealm = "Keenetic Giga",
            PanelHtml = "<title>KeeneticOS Web Panel</title>" + html
        };

        var result = await DiscoverAsync(router);

        Assert.Equal(RouterBrand.Keenetic, result.Brand);
        Assert.Equal(expectedService, result.DnsServiceName);
        Assert.NotNull(result.SetupPage);
    }

    [Fact]
    public async Task DiscoverAsync_TriesSecondNameIfFirstConnectionFails()
    {
        var router = new RouterHandler
        {
            UnreachableHost = "my.netcraze.net",
            RedirectHost = "my.keenetic.net",
            GatewayRealm = "Netcraze Giga",
            HttpsRealm = "Netcraze Giga"
        };

        var result = await DiscoverAsync(router);

        Assert.Equal(RouterBrand.Netcraze, result.Brand);
        Assert.Equal(new Uri(Candidate), result.Endpoint);
    }

    [Fact]
    public async Task DiscoverAsync_FailedTlsKeepsBrandWithoutOfferingDnsSetup()
    {
        var router = new RouterHandler
        {
            UnreachableHost = new Uri(Candidate).Host,
            GatewayProduct = "Giga",
            GatewayRealm = "Keenetic Giga"
        };

        var result = await DiscoverAsync(router);

        Assert.Equal(RouterBrand.Keenetic, result.Brand);
        Assert.Equal("Keenetic Giga", result.ModelName);
        Assert.Null(result.Endpoint);
        Assert.Null(result.SetupPage);
    }

    [Theory]
    [InlineData("/relative")]
    [InlineData("http://test-router.keenetic.link/")]
    [InlineData("https://keenetic.link/")]
    [InlineData("https://camera.test-router.keenetic.link/")]
    [InlineData("https://test-router.keenetic.link.example/")]
    [InlineData("https://my.netcraze.ru/")]
    [InlineData("https://test-router.keenetic.link:0/")]
    [InlineData("https://@test-router.keenetic.link/")]
    [InlineData("https://test-router.fakekeenetic.link/")]
    [InlineData("https://user@test-router.keenetic.link/")]
    [InlineData("https://test-router.keenetic.link/path")]
    [InlineData("https://test-router.keenetic.link/?x=1")]
    [InlineData("https://test-router.keenetic.link/#abc")]
    public async Task DiscoverAsync_RejectsUnsafeRedirectBeforeConnecting(string location)
    {
        var router = new RouterHandler { Location = location };
        Assert.Equal(default, await DiscoverAsync(router));
        Assert.Null(router.HttpsRequest);
    }

    [Fact]
    public async Task DiscoverAsync_DoesNotContactAnotherRoutersAddress()
    {
        var router = new RouterHandler { CandidateAddress = "198.51.100.95" };
        Assert.Equal(default, await DiscoverAsync(router));
        Assert.Null(router.HttpsRequest);
    }

    [Theory]
    [InlineData("Other", "TestRealm")]
    [InlineData("TestRouter", "Other")]
    [InlineData(null, "TestRealm")]
    [InlineData("TestRouter", null)]
    public async Task DiscoverAsync_RequiresMatchingProductAndRealm(string? product, string? realm)
    {
        var router = new RouterHandler { HttpsProduct = product, HttpsRealm = realm };
        Assert.Equal(default, await DiscoverAsync(router));
    }

    [Fact]
    public async Task DiscoverAsync_RequiresUnauthorizedChallengeEvenWithMatchingHeaders()
    {
        Assert.Equal(default, await DiscoverAsync(new RouterHandler { AuthStatus = HttpStatusCode.OK }));
    }

    [Fact]
    public async Task DiscoverAsync_PropagatesCancellation()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DiscoverAsync(new RouterHandler(), new CancellationToken(canceled: true)));
    }

    private static async Task<RouterHttpsResult> DiscoverAsync(RouterHandler router, CancellationToken ct = default)
    {
        using var http = new HttpClient(router);
        return await RouterHttpsDiscovery.DiscoverAsync(Gateway, http, router.ResolveAsync, ct);
    }

    private sealed class RouterHandler : HttpMessageHandler
    {
        public string Location { get; init; } = Candidate;
        public string? RedirectHost { get; init; } = "my.keenetic.net";
        public string? UnreachableHost { get; init; }
        public HttpStatusCode PanelStatus { get; init; } = HttpStatusCode.OK;
        public string PanelHtml { get; init; } = string.Empty;
        public string? OtherPanelHtml { get; init; }
        public string CandidateAddress { get; init; } = Alias;
        public HttpStatusCode AuthStatus { get; init; } = HttpStatusCode.Unauthorized;
        public string GatewayProduct { get; init; } = "TestRouter";
        public string GatewayRealm { get; init; } = "TestRealm";
        public string? HttpsProduct { get; init; } = "TestRouter";
        public string? HttpsRealm { get; init; } = "TestRealm";
        public bool CheckedGateway { get; private set; }
        public Uri? HttpsRequest { get; private set; }

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var address = host == RedirectHost ? Alias : CandidateAddress;
            return Task.FromResult(new[] { IPAddress.Parse(address) });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("X-NDMA-TKN"));
            Assert.False(request.Headers.Contains("Cookie"));
            var uri = Assert.IsType<Uri>(request.RequestUri);
            if ((request.Headers.Host ?? uri.Host) == UnreachableHost)
                throw new HttpRequestException("Connection failed");

            var https = uri.Scheme == Uri.UriSchemeHttps;
            if (https)
                HttpsRequest = uri;
            else
                Assert.Equal(Gateway, uri.Host);

            if (uri.PathAndQuery == "/" && request.Headers.Host == RedirectHost)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(Location, UriKind.RelativeOrAbsolute);
                return Task.FromResult(redirect);
            }

            if (uri.PathAndQuery != "/auth")
            {
                var html = request.Headers.Host == "my.netcraze.net" ? OtherPanelHtml ?? PanelHtml : PanelHtml;
                return Task.FromResult(new HttpResponseMessage(PanelStatus)
                {
                    Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html")
                });
            }

            CheckedGateway |= !https;
            var response = new HttpResponseMessage(AuthStatus);
            if ((https ? HttpsProduct : GatewayProduct) is { } product)
                response.Headers.Add("X-Ndm-Product", product);
            if ((https ? HttpsRealm : GatewayRealm) is { } realm)
                response.Headers.Add("X-NDM-Realm", realm);
            return Task.FromResult(response);
        }
    }
}
