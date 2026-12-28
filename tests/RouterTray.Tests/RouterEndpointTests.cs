using System.Net;

namespace RouterTray.Tests;

public sealed class RouterEndpointTests
{
    [Theory]
    [InlineData("https://router.example", true, "https://router.example/administrator/tokens")]
    [InlineData("http://192.168.10.1", false, "http://192.168.10.1/administrator/users/user")]
    [InlineData("https://router.example:8443/home", false, "https://router.example:8443/home/administrator/users/user")]
    [InlineData("https://router.example:8443/home", true, "https://router.example:8443/home/administrator/tokens")]
    public void GetAccountPage_OpensTheMatchingWebInterfaceRoute(
        string router, bool token, string expected)
    {
        var address = RouterEndpoint.GetConfiguredUri(router);

        var mode = token ? RouterAuthMode.AccessToken : RouterAuthMode.Password;
        Assert.Equal(expected, RouterEndpoint.GetAccountPage(address, mode)?.AbsoluteUri);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("file:///router", false)]
    [InlineData("https://user@router.example/", false)]
    [InlineData("https://@router.example/", true)]
    [InlineData("https://router.example:0/", true)]
    [InlineData("https://router.example/?token=example", true)]
    [InlineData("http://192.168.10.1/", true)]
    public void GetAccountPage_RejectsMissingOrUnsuitableEndpoint(string? router, bool token)
    {
        var mode = token ? RouterAuthMode.AccessToken : RouterAuthMode.Password;
        Assert.Null(RouterEndpoint.GetAccountPage(router is null ? null : new Uri(router), mode));
    }

    [Theory]
    [InlineData(null, true, false)]
    [InlineData("  ", true, false)]
    [InlineData("http://192.168.1.1/", true, false)]
    [InlineData(" https://router.example:8443/api ", true, true)]
    [InlineData("https://router.example:0", false, false)]
    [InlineData("https://router.example/?token=secret", false, false)]
    [InlineData("router.example", false, false)]
    public void IsValidForAuthMode_RequiresExplicitHttpsOnlyForTokens(
        string? url, bool passwordAllowed, bool tokenAllowed)
    {
        Assert.Equal(passwordAllowed, RouterEndpoint.IsValidForAuthMode(url, RouterAuthMode.Password));
        Assert.Equal(tokenAllowed, RouterEndpoint.IsValidForAuthMode(url, RouterAuthMode.AccessToken));
    }

    [Theory]
    [InlineData("https://router.example", "https://router.example/")]
    [InlineData(" https://router.example:8443/custom/api ", "https://router.example:8443/custom/api/")]
    [InlineData("https://router.example/api/", "https://router.example/api/")]
    public void NormalizeConfiguredUrl_PreservesHostPortAndPathWithTrailingSlash(string input, string expected)
    {
        Assert.Equal(expected, RouterEndpoint.NormalizeConfiguredUrl(input));
    }

    [Theory]
    [InlineData("file:///C:/router")]
    [InlineData("ftp://192.168.1.1")]
    [InlineData("https://user:password@router.example/")]
    [InlineData("https://@router.example/")]
    [InlineData("https://router.example/?token=value")]
    [InlineData("https://router.example/?")]
    [InlineData("https://router.example/#fragment")]
    [InlineData("https://router.example/#")]
    public void NormalizeConfiguredUrl_RejectsUnsafeOrUnsupportedUrls(string value)
    {
        Assert.Throws<InvalidOperationException>(() => RouterEndpoint.NormalizeConfiguredUrl(value));
    }

    [Fact]
    public void Resolve_AlwaysHonorsExplicitUrl()
    {
        var result = RouterEndpoint.Resolve(
            "https://router.example:8443/api/",
            "192.168.1.1");

        Assert.NotNull(result);
        Assert.Equal("router.example", result.Host);
        Assert.Equal(8443, result.Port);
        Assert.Equal("/api/", result.AbsolutePath);
    }

    [Fact]
    public void Resolve_ReturnsNullWhenAutomaticGatewayIsUnavailable()
    {
        Assert.Null(RouterEndpoint.Resolve(string.Empty, null));
    }

    [Fact]
    public void Equals_TreatsPathAsCaseSensitive()
    {
        Assert.False(RouterEndpoint.Equals(
            new Uri("https://router.example/API/"),
            new Uri("https://router.example/api/")));
    }

    [Theory]
    [InlineData("192.168.1.1")]
    [InlineData("fe80::1")]
    [InlineData("fe80::1%12")]
    public void CreateGatewayUri_PreservesGatewayAddressIncludingIpv6Scope(string gateway)
    {
        var result = RouterEndpoint.CreateGatewayUri(gateway);

        Assert.Equal(Uri.UriSchemeHttp, result.Scheme);
        Assert.Equal(IPAddress.Parse(gateway), IPAddress.Parse(result.DnsSafeHost));
    }
}
