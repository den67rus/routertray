using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RouterTray;

internal enum RouterBrand
{
    Unknown,
    Keenetic,
    Netcraze
}

// A recognized local router without an HTTPS redirect can offer configuration.
// A failed connection or an unverified redirect tells us nothing about its DNS settings.
internal readonly record struct RouterHttpsResult(
    Uri? Endpoint = null, Uri? SetupPage = null, RouterBrand Brand = RouterBrand.Unknown,
    string? DnsServiceName = null, string? ModelName = null)
{
    public bool IsRecognized => Brand != RouterBrand.Unknown || !string.IsNullOrWhiteSpace(ModelName) ||
                                Endpoint is not null || SetupPage is not null;
}

internal static class RouterHttpsDiscovery
{
    private const string KeeneticHost = "my.keenetic.net";
    private const string NetcrazeHost = "my.netcraze.net";

    public static async Task<RouterHttpsResult> FindAsync(
        string? preferredInterfaceId,
        string[] networkIds,
        CancellationToken ct)
    {
        var interfaces = new NetworkInterfaceService();
        async Task<NetworkInterfaceInfo?> GetInterfaceAsync()
        {
            var snapshot = await interfaces.GetSnapshotAsync(preferredInterfaceId, ct: ct);
            return SelectInterface(snapshot, preferredInterfaceId, networkIds);
        }

        var selected = await GetInterfaceAsync();
        if (selected?.Gateway is not { } gateway)
        {
            return default;
        }

        // Discovery has no access to the authenticated client's credentials or cookies.
        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            CheckCertificateRevocationList = true
        });
        var result = await DiscoverAsync(gateway, http, Dns.GetHostAddressesAsync, ct);
        if (result == default)
        {
            return default;
        }

        var current = await GetInterfaceAsync();
        return current is not null && current.Id == selected.Id &&
               current.NetworkId == selected.NetworkId && current.Gateway == gateway
            ? result
            : default;
    }

    internal static NetworkInterfaceInfo? SelectInterface(
        InterfaceSnapshot snapshot, string? preferredInterfaceId, string[] networkIds)
    {
        // The snapshot lists the active interface first. Never fall back to another
        // network when editing a profile for a disconnected router.
        return snapshot.Interfaces.FirstOrDefault(item =>
            item.IsUp && !string.IsNullOrWhiteSpace(item.Gateway) &&
            (string.IsNullOrWhiteSpace(preferredInterfaceId) ||
             string.Equals(item.Id, preferredInterfaceId, StringComparison.OrdinalIgnoreCase)) &&
            (networkIds.Length > 0
                ? networkIds.Contains(item.NetworkId, StringComparer.OrdinalIgnoreCase)
                : item.IsActive));
    }

    internal static async Task<RouterHttpsResult> DiscoverAsync(
        string gateway,
        HttpClient http,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var local = RouterEndpoint.CreateGatewayUri(gateway);
        var identity = await ReadIdentityAsync(http, local, ct);
        if (identity is null)
        {
            return default;
        }

        var gatewayIp = IPAddress.Parse(gateway);
        var brand = IdentifyBrand(identity.Value.Product);
        if (brand == RouterBrand.Unknown)
        {
            brand = IdentifyBrand(identity.Value.Realm);
        }

        RouterHttpsResult LocalRouter() => new(Brand: brand,
            ModelName: GetModelName(brand, identity.Value.Product, identity.Value.Realm));

        var sawPanel = false;
        var inconclusive = false;
        string? panelDnsService = null;
        string[] names = brand == RouterBrand.Netcraze
            ? [NetcrazeHost, KeeneticHost]
            : [KeeneticHost, NetcrazeHost];
        foreach (var name in names)
        {
            try
            {
                // Ask the selected gateway directly. Some firmware responds to both names.
                using var request = new HttpRequestMessage(HttpMethod.Get, local);
                request.Headers.Host = name;
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    var panel = await ReadPanelInfoAsync(response.Content, ct);
                    if (brand == RouterBrand.Unknown)
                    {
                        brand = panel.Brand;
                    }

                    // Regional firmware can offer different services on the same hardware.
                    // Only name a service when the local panels agree on it.
                    panelDnsService = !sawPanel || panelDnsService == panel.DnsService
                        ? panel.DnsService
                        : null;
                    sawPanel = true;
                    continue;
                }

                inconclusive |= (int)response.StatusCode is >= 300 and < 400 or >= 500;
                if (response.StatusCode is (HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                        or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) &&
                    response.Headers.Location is { IsAbsoluteUri: true } candidate &&
                    IsRouterDomain(candidate) &&
                    await ResolvesToGatewayAsync(candidate, gatewayIp, name, resolve, ct) &&
                    await ReadIdentityAsync(http, candidate, ct) == identity)
                {
                    return LocalRouter() with { Endpoint = candidate };
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException)
            {
                // An unreachable alias or a failed TLS handshake is not evidence of missing DNS.
                ct.ThrowIfCancellationRequested();
                inconclusive = true;
            }
        }

        // Open only the local gateway's settings, never an unverified redirect target.
        return sawPanel && !inconclusive
            ? LocalRouter() with { SetupPage = new Uri(local, "remoteAccess/NDNS"), DnsServiceName = panelDnsService }
            : LocalRouter();
    }

    private static async Task<bool> ResolvesToGatewayAsync(
        Uri candidate, IPAddress gateway, string name,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct)
    {
        var addresses = await resolve(candidate.IdnHost, ct);
        if (addresses.Length == 0 || addresses.All(ip => ip.Equals(gateway)))
        {
            return addresses.Length > 0;
        }

        // Local router DNS can use a synthetic address shared with the setup name.
        var aliases = await resolve(name, ct);
        return addresses.All(ip => ip.Equals(gateway) || aliases.Contains(ip));
    }

    private static RouterBrand IdentifyBrand(string value)
    {
        var name = value.Trim().Split(' ', 2)[0];
        if (name.Equals("Keenetic", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("KeeneticOS", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("KN-", StringComparison.OrdinalIgnoreCase))
        {
            return RouterBrand.Keenetic;
        }

        return name.Equals("Netcraze", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("NetcrazeOS", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("NC-", StringComparison.OrdinalIgnoreCase)
            ? RouterBrand.Netcraze
            : RouterBrand.Unknown;
    }

    private static string? GetModelName(RouterBrand brand, string product, string realm)
    {
        if (brand == RouterBrand.Unknown)
        {
            return null;
        }

        var prefix = $"{brand} ";
        var model = product.Trim();
        if (model.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            model = model[prefix.Length..].TrimStart();
        }

        // The realm can be a custom host name. Only consider a branded realm
        // when /auth supplies a hardware code or just the manufacturer.
        var code = Regex.IsMatch(model, @"\A(?:KN|NC)-[0-9]{4}\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? model.ToUpperInvariant() : null;
        if (code is not null || model.Equals(brand.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            var name = realm.Trim();
            model = name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? name[prefix.Length..].TrimStart()
                : string.Empty;
        }

        // Only short product labels such as "Giga", "Titan SE" or "Hero 4G+"
        // may become a profile name. Never insert a URL or arbitrary header text.
        if (model.Length is > 0 and <= 48 && IdentifyBrand(model) == RouterBrand.Unknown &&
            model.Any(char.IsAsciiLetter) && Regex.IsMatch(model, @"\A[A-Za-z0-9][A-Za-z0-9+]*(?: [A-Za-z0-9+]+)*\z"))
        {
            return prefix + model;
        }

        return code is not null ? prefix + code : null;
    }

    private static async Task<(RouterBrand Brand, string? DnsService)> ReadPanelInfoAsync(
        HttpContent content, CancellationToken ct)
    {
        // Older panels can expose only a model name in /auth. Read a bounded
        // prefix of the existing response without loading scripts or other assets.
        using var reader = new StreamReader(await content.ReadAsStreamAsync(ct));
        var buffer = new char[8192];
        var count = await reader.ReadBlockAsync(buffer.AsMemory(), ct);
        var html = new string(buffer, 0, count);
        var start = html.IndexOf("<title>", StringComparison.OrdinalIgnoreCase);
        var end = html.IndexOf("</title>", StringComparison.OrdinalIgnoreCase);
        var brand = start >= 0 && end > start + 7
            ? IdentifyBrand(html[(start + 7)..end])
            : RouterBrand.Unknown;
        return (brand, count == buffer.Length ? null : ReadDnsService(html));
    }

    private static string? ReadDnsService(string html)
    {
        // A partial page, a reference to an asset or a mention in help text
        // does not identify the service available on this device.
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
                                     RegexOptions.NonBacktracking;
        html = Regex.Replace(html, @"<!--.*?(?:-->|$)", "", options | RegexOptions.Singleline);
        var keenDns = html.Contains("KeenDNS", StringComparison.OrdinalIgnoreCase);
        var crazeDns = html.Contains("CrazeDNS", StringComparison.OrdinalIgnoreCase);
        if (keenDns == crazeDns)
        {
            return null;
        }

        var service = keenDns ? "KeenDNS" : "CrazeDNS";
        var explicitSetting = Regex.IsMatch(html, $"""\bvendorDnsName["']?\s*:\s*["']{service}["']""", options);
        if (explicitSetting)
        {
            return service;
        }

        html = Regex.Replace(html, @"<script\b.*?(?:</script>|$)", "", options | RegexOptions.Singleline);
        return Regex.IsMatch(html,
            $"""<(?:span|label|option)\b[^>]*>\s*{service}\s*</(?:span|label|option)>""", options)
            ? service
            : null;
    }

    private static bool IsRouterDomain(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Port == 0 || uri.AbsolutePath != "/" ||
            uri.OriginalString.IndexOfAny(['@', '?', '#', '\\']) >= 0)
        {
            return false;
        }

        var host = uri.IdnHost;
        var dot = host.IndexOf('.');
        return dot > 0 && host[(dot + 1)..] is
            "keenetic.pro" or "keenetic.name" or "keenetic.link" or "keenetic.io" or
            "netcraze.link" or "netcraze.pro" or "netcraze.club" or "netcraze.io" or "crazedns.ru";
    }

    private static async Task<(string Product, string Realm)?> ReadIdentityAsync(
        HttpClient http, Uri endpoint, CancellationToken ct)
    {
        using var response = await http.GetAsync(
            new Uri(endpoint, "auth"), HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized ||
            !response.Headers.TryGetValues("X-Ndm-Product", out var products) ||
            !response.Headers.TryGetValues("X-NDM-Realm", out var realms) ||
            string.IsNullOrWhiteSpace(products.FirstOrDefault()) ||
            string.IsNullOrWhiteSpace(realms.FirstOrDefault()))
        {
            return null;
        }

        return (products.First(), realms.First());
    }
}
