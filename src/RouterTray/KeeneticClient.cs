using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RouterTray;

internal enum KeeneticAuthProtocol
{
    AccessToken,
    Ndw4,
    Ndw2
}

internal sealed class KeeneticClient : IDisposable
{
    private const string DefaultPolicy = "default";
    private const string AccessTokenHeaderName = "X-NDMA-TKN";
    private const string Ndw2Scheme = "x-ndw2-interactive";
    private const string Ndw4Scheme = "x-ndw4-interactive";
    private const string Ndw4DataHeaderName = "X-NDM-Data";
    private const int Ndw4SaltLength = 16;
    private const int Ndw4NonceLength = 16;
    private const int MaxNdw4Iterations = 100;
    private const int MaxNdw4MemoryCost = 262_144;
    private const int MaxNdw4HeaderLength = 16_384;
    private const int MaxErrorBodyLength = 2048;
    private readonly HttpClient _http;
    private readonly RouterAuthMode _authMode;
    private readonly string _login;
    private readonly string _password;
    private readonly string _accessToken;
    private readonly Func<byte[]> _nonceFactory;
    private readonly SemaphoreSlim _authLock = new(1, 1);
    private Uri _baseUri;
    private bool _isAuthenticated;

    internal bool IsAuthenticated => _isAuthenticated;
    internal KeeneticAuthProtocol? AuthenticationProtocol { get; private set; }

    public KeeneticClient(Uri baseUri, string login, string password)
        : this(baseUri, RouterAuthMode.Password, login, password, string.Empty)
    {
    }

    public KeeneticClient(
        Uri baseUri,
        RouterAuthMode authMode,
        string login,
        string password,
        string accessToken)
        : this(
            baseUri,
            authMode,
            login,
            password,
            accessToken,
            CreateHttpHandler(),
            null)
    {
    }

    internal KeeneticClient(
        Uri baseUri,
        RouterAuthMode authMode,
        string login,
        string password,
        string accessToken,
        HttpMessageHandler handler,
        Func<byte[]>? nonceFactory = null)
    {
        _baseUri = RouterEndpoint.GetConfiguredUri(baseUri.OriginalString) ??
                   throw new InvalidOperationException("Router URL is required.");
        _authMode = authMode;
        _login = login?.Trim() ?? string.Empty;
        _password = password ?? string.Empty;
        _accessToken = accessToken?.Trim() ?? string.Empty;
        _nonceFactory = nonceFactory ?? (() => RandomNumberGenerator.GetBytes(Ndw4NonceLength));

        _http = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private static HttpClientHandler CreateHttpHandler()
    {
        return new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            AutomaticDecompression = DecompressionMethods.All,
            CheckCertificateRevocationList = true,
            // Never replay tokens, authentication proofs or RCI writes at a redirect target.
            AllowAutoRedirect = false
        };
    }

    public async Task LoginAsync(CancellationToken ct = default)
    {
        if (_authMode == RouterAuthMode.AccessToken)
        {
            // Older profiles may still resolve to an HTTP gateway. Never send a token there.
            if (!RouterEndpoint.SupportsAccessToken(_baseUri))
            {
                throw KeeneticAuthException.TokenHttpsRequired();
            }

            if (string.IsNullOrWhiteSpace(_accessToken))
            {
                throw new KeeneticAuthException("Access token is required.");
            }

            AuthenticationProtocol = KeeneticAuthProtocol.AccessToken;
            _isAuthenticated = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(_login) || string.IsNullOrWhiteSpace(_password))
        {
            throw new KeeneticAuthException("Login and password are required.");
        }

        var challenge = await GetAuthenticationChallengeAsync(ct);
        if (challenge.AlreadyAuthenticated)
        {
            _isAuthenticated = true;
            return;
        }

        if (challenge.SupportsNdw4 && challenge.Ndw4Endpoint is not null)
        {
            await LoginWithNdw4Async(challenge.Ndw4Endpoint, ct);
            AuthenticationProtocol = KeeneticAuthProtocol.Ndw4;
            _isAuthenticated = true;
            return;
        }

        if (!challenge.SupportsNdw2 ||
            string.IsNullOrWhiteSpace(challenge.Realm) ||
            string.IsNullOrWhiteSpace(challenge.LegacyChallenge))
        {
            throw new KeeneticRequestException("Router does not advertise a supported authentication method.");
        }

        await LoginWithNdw2Async(challenge.Realm, challenge.LegacyChallenge, ct);
        AuthenticationProtocol = KeeneticAuthProtocol.Ndw2;
        _isAuthenticated = true;
    }

    private async Task LoginWithNdw2Async(string realm, string challenge, CancellationToken ct)
    {
        // Legacy challenge-response auth: MD5(login:realm:password), then SHA256(challenge + md5).
        var md5 = ComputeMd5Hex($"{_login}:{realm}:{_password}");
        var sha = ComputeSha256Hex($"{challenge}{md5}");

        var payload = new { login = _login, password = sha };

        using var content = CreateJsonContent(payload);
        using var response = await _http.PostAsync(GetRequestUri("auth"), content, ct);
        if (IsAuthenticationFailure(response.StatusCode))
        {
            throw new KeeneticAuthException("Invalid login or password.");
        }

        await EnsureSuccessOrThrow(response, "auth", ct);
    }

    private async Task LoginWithNdw4Async(Uri endpoint, CancellationToken ct)
    {
        var clientNonce = _nonceFactory() ??
                          throw new KeeneticRequestException("NDW4 nonce generator returned no value.");
        if (clientNonce.Length != Ndw4NonceLength)
        {
            CryptographicOperations.ZeroMemory(clientNonce);
            throw new KeeneticRequestException("NDW4 nonce generator returned an invalid value.");
        }

        string clientNonceBase64;
        try
        {
            clientNonceBase64 = Convert.ToBase64String(clientNonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clientNonce);
        }

        using var phase1Response = await PostAuthJsonAsync(
            endpoint,
            new { login = _login, nonce = clientNonceBase64 },
            ct);
        await EnsureNdw4StatusAsync(phase1Response, HttpStatusCode.Unauthorized, "NDW4 phase 1", ct);

        var phase1 = ParseNdw4Phase1(phase1Response);
        byte[] salt;
        try
        {
            salt = Convert.FromBase64String(phase1.Salt);
        }
        catch (FormatException ex)
        {
            throw new KeeneticRequestException("NDW4 phase 1 returned an invalid salt.", ex);
        }

        if (salt.Length != Ndw4SaltLength)
        {
            CryptographicOperations.ZeroMemory(salt);
            throw new KeeneticRequestException("NDW4 phase 1 returned a salt with an invalid length.");
        }

        var authenticationMessage =
            $"login1={_login},nonce1={clientNonceBase64};" +
            $"iter2={phase1.Iterations},memcost2={phase1.MemoryCost}," +
            $"nonce2={phase1.ServerNonce},salt2={phase1.Salt};" +
            $"login3={_login},nonce3={phase1.ServerNonce}";

        KeeneticNdw4Keys keys;
        try
        {
            keys = await Task.Run(
                () => KeeneticNdw4Keys.Derive(
                    _password,
                    salt,
                    phase1.Iterations,
                    phase1.MemoryCost),
                ct);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new KeeneticRequestException("NDW4 key derivation failed.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
        }

        using (keys)
        {
            var clientProof = keys.CreateClientProof(authenticationMessage);
            string clientProofBase64;
            try
            {
                clientProofBase64 = Convert.ToBase64String(clientProof);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clientProof);
            }

            using var phase2Response = await PostAuthJsonAsync(
                endpoint,
                new { login = _login, nonce = phase1.ServerNonce, proof = clientProofBase64 },
                ct);
            await EnsureNdw4StatusAsync(phase2Response, HttpStatusCode.Unauthorized, "NDW4 phase 2", ct);

            var serverSignatureBase64 = ParseNdw4ServerSignature(phase2Response);
            byte[] serverSignature;
            try
            {
                serverSignature = Convert.FromBase64String(serverSignatureBase64);
            }
            catch (FormatException ex)
            {
                throw new KeeneticRequestException("NDW4 phase 2 returned an invalid signature.", ex);
            }

            try
            {
                if (!keys.VerifyServerSignature(authenticationMessage, serverSignature))
                {
                    throw new KeeneticAuthException("Invalid login or password.");
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(serverSignature);
            }

            var finalAuthenticationMessage =
                $"{authenticationMessage};signature4={serverSignatureBase64}";
            var signatureProof = keys.CreateClientProof(finalAuthenticationMessage);
            string signatureProofBase64;
            try
            {
                signatureProofBase64 = Convert.ToBase64String(signatureProof);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(signatureProof);
            }

            using var phase3Response = await PostAuthJsonAsync(
                endpoint,
                new Dictionary<string, string>
                {
                    ["login"] = _login,
                    ["nonce"] = phase1.ServerNonce,
                    ["signature-proof"] = signatureProofBase64
                },
                ct);
            await EnsureNdw4StatusAsync(phase3Response, HttpStatusCode.OK, "NDW4 phase 3", ct);
        }
    }

    private async Task<HttpResponseMessage> PostAuthJsonAsync(
        Uri endpoint,
        object payload,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = CreateJsonContent(payload)
        };
        return await _http.SendAsync(request, ct);
    }

    private static async Task EnsureNdw4StatusAsync(
        HttpResponseMessage response,
        HttpStatusCode expected,
        string phase,
        CancellationToken ct)
    {
        if (response.StatusCode == expected)
        {
            return;
        }

        if (IsAuthenticationFailure(response.StatusCode))
        {
            throw new KeeneticAuthException("Invalid login or password.");
        }

        if (!response.IsSuccessStatusCode)
        {
            await EnsureSuccessOrThrow(response, phase, ct);
        }

        throw new KeeneticRequestException(
            $"{phase} returned unexpected status {(int)response.StatusCode} {response.ReasonPhrase}.");
    }

    private static Ndw4Phase1 ParseNdw4Phase1(HttpResponseMessage response)
    {
        using var document = ParseNdw4Data(response, "phase 1");
        if (!TryGetString(document.RootElement, "salt", out var salt) ||
            !TryGetString(document.RootElement, "nonce", out var serverNonce) ||
            !TryGetInt32(document.RootElement, "iter", out var iterations) ||
            !TryGetInt32(document.RootElement, "memcost", out var memoryCost))
        {
            throw new KeeneticRequestException("NDW4 phase 1 response is incomplete.");
        }

        if (iterations is < 1 or > MaxNdw4Iterations ||
            memoryCost is < 8 or > MaxNdw4MemoryCost ||
            serverNonce!.Length > 1024)
        {
            throw new KeeneticRequestException("NDW4 phase 1 parameters are outside safe limits.");
        }

        return new Ndw4Phase1(salt!, serverNonce, iterations, memoryCost);
    }

    private static string ParseNdw4ServerSignature(HttpResponseMessage response)
    {
        using var document = ParseNdw4Data(response, "phase 2");
        if (!TryGetString(document.RootElement, "signature", out var signature))
        {
            throw new KeeneticRequestException("NDW4 phase 2 response is incomplete.");
        }

        return signature!;
    }

    private static JsonDocument ParseNdw4Data(HttpResponseMessage response, string phase)
    {
        var encoded = GetHeaderValue(response, Ndw4DataHeaderName);
        if (string.IsNullOrWhiteSpace(encoded) || encoded.Length > MaxNdw4HeaderLength)
        {
            throw new KeeneticRequestException($"NDW4 {phase} data header is missing or invalid.");
        }

        try
        {
            var json = Convert.FromBase64String(encoded);
            try
            {
                return JsonDocument.Parse(Encoding.UTF8.GetString(json));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json);
            }
        }
        catch (FormatException ex)
        {
            throw new KeeneticRequestException($"NDW4 {phase} data is not valid Base64.", ex);
        }
        catch (JsonException ex)
        {
            throw new KeeneticRequestException($"NDW4 {phase} data is not valid JSON.", ex);
        }
    }

    public async Task SetPolicyAsync(string policy, string deviceMac, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policy);
        var payload = new { mac = NormalizeRequiredMac(deviceMac), permit = true, policy };

        using var response = await SendJsonWithAuthAsync("rci/ip/hotspot/host", payload, ct);
        await EnsureSuccessOrThrow(response, "set policy", ct);
    }

    public async Task ClearPolicyAsync(string deviceMac, CancellationToken ct = default)
    {
        var payload = new { mac = NormalizeRequiredMac(deviceMac), no = true };

        using var response = await SendJsonWithAuthAsync("rci/ip/hotspot/host/policy", payload, ct);
        await EnsureSuccessOrThrow(response, "clear policy", ct);
    }

    public Task<IReadOnlyList<RouterDevice>> GetDevicesAsync(CancellationToken ct = default) =>
        LoadDevicesAsync(forWrite: false, ct);

    public async Task SetDevicePolicyAsync(
        string? policyId,
        string deviceMac,
        CancellationToken ct = default)
    {
        var mac = NormalizeRequiredMac(deviceMac);
        if (policyId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(policyId);
        }

        // The menu may have been open while a client was removed or blocked.
        var devices = await LoadDevicesAsync(forWrite: true, ct);
        var device = devices.FirstOrDefault(item => item.MacAddress == mac);
        if (device is null || device.Permitted == false)
        {
            throw new KeeneticRequestException("The device is no longer registered or is blocked.");
        }

        ct.ThrowIfCancellationRequested();
        if (policyId is null)
        {
            await ClearPolicyAsync(mac, ct);
            return;
        }

        // Unlike the local adapter, another client must retain its existing access rules.
        using var response = await SendJsonWithAuthAsync(
            "rci/ip/hotspot/host", new { mac, policy = policyId }, ct);
        await EnsureSuccessOrThrow(response, "set device policy", ct);
    }

    private async Task<IReadOnlyList<RouterDevice>> LoadDevicesAsync(bool forWrite, CancellationToken ct)
    {
        var known = await ReadHostListAsync("rci/known/host", optional: false, ct, requireComplete: forWrite);
        if (known is { Count: 0 })
        {
            return [];
        }

        var hotspot = await ReadHostListAsync("rci/show/ip/hotspot", optional: known != null && !forWrite, ct,
            requireComplete: forWrite);
        var registered = known ?? hotspot ??
            throw new KeeneticRequestException("The router does not provide a list of registered devices.");
        var assignments = await ReadHostListAsync("rci/ip/hotspot/host", optional: !forWrite, ct);
        if (forWrite && assignments is null)
        {
            throw new KeeneticRequestException("Cannot verify the device's access rules.");
        }

        var devices = new List<RouterDevice>();
        foreach (var group in registered)
        {
            var mac = group.Key;
            var live = hotspot?[mac] ?? [];
            var configured = assignments?[mac] ?? [];
            var host = known is null ? group.FirstOrDefault(HasRegistrationEvidence) : group.First();
            if (host.ValueKind == JsonValueKind.Undefined ||
                group.Any(IsUnregistered) || live.Any(IsUnregistered))
            {
                continue;
            }

            var name = DeviceName(host) ?? live.Select(DeviceName).FirstOrDefault(n => n != null) ?? string.Empty;
            var ip = live.Select(DeviceIp).FirstOrDefault(address => address != null) ?? DeviceIp(host);
            var policy = assignments is null
                ? DevicePolicy(live.Where(item => item.ValueKind == JsonValueKind.Object), configured: false)
                : DevicePolicy(configured, configured: true);
            var permitted = DevicePermission(group.Concat(live).Concat(configured));
            devices.Add(new RouterDevice(mac, name, ip, policy, permitted));
        }

        return devices;
    }

    private async Task<ILookup<string, JsonElement>?> ReadHostListAsync(
        string path, bool optional, CancellationToken ct, bool requireComplete = true)
    {
        try
        {
            using var response = await SendWithAuthAsync(
                () => SendRciRequestAsync(HttpMethod.Get, path, null, ct), ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
            {
                return null;
            }

            return await ParseHostListAsync(response, ct, requireComplete);
        }
        catch (Exception ex) when (optional && !ct.IsCancellationRequested &&
            ex is KeeneticRequestException or HttpRequestException or TaskCanceledException)
        {
            // Keep registered clients visible when optional status or policy data is unavailable.
            return null;
        }
    }

    private static async Task<ILookup<string, JsonElement>> ParseHostListAsync(
        HttpResponseMessage response, CancellationToken ct, bool requireComplete = true)
    {
        var root = await EnsureSuccessOrThrow(response, "get device list", ct);
        var hosts = EnumerateHosts(root, requireComplete).ToLookup(item => item.Mac, item => item.Host);
        if (hosts.Count == 0 && !IsEmptyHostList(root))
        {
            throw new KeeneticRequestException("Invalid device list response shape.");
        }

        return hosts;
    }

    private static bool IsEmptyHostList(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0 ||
        element.ValueKind == JsonValueKind.Object && (element.GetPropertyCount() == 0 ||
            TryGetHostContainer(element, out var hosts) && IsEmptyHostList(hosts));

    private static bool TryGetHostContainer(JsonElement element, out JsonElement hosts)
    {
        if (!TryGetPropertyIgnoreCase(element, "host", out hosts))
        {
            return TryGetPropertyIgnoreCase(element, "hosts", out hosts);
        }
        if (TryGetPropertyIgnoreCase(element, "hosts", out _))
        {
            throw new KeeneticRequestException("Ambiguous device list response.");
        }
        return true;
    }

    private static IEnumerable<(string Mac, JsonElement Host)> EnumerateHosts(
        JsonElement element, bool requireComplete)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().SelectMany(item => EnumerateHosts(item, requireComplete));
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new KeeneticRequestException("Invalid device list entry.");
        }

        // The envelope's own MAC and nested access point metadata are not clients.
        if (TryGetHostContainer(element, out var hosts))
        {
            return EnumerateHosts(hosts, requireComplete);
        }
        if (TryGetPropertyIgnoreCase(element, "mac", out var address))
        {
            if (address.ValueKind == JsonValueKind.String &&
                MacAddressInspector.TryNormalize(address.GetString(), out var mac))
            {
                return new[] { (mac, element) };
            }

            // A discovery list can include broadcast addresses. Never use a partial
            // list to infer a default policy or to authorize a change.
            if (!requireComplete) return [];
            throw new KeeneticRequestException("Invalid device MAC address.");
        }

        return element.EnumerateObject().Select(ParseHostProperty);
    }

    private static (string Mac, JsonElement Host) ParseHostProperty(JsonProperty property)
    {
        if (!MacAddressInspector.TryNormalize(property.Name, out var key) ||
            property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.String) ||
            TryGetPropertyIgnoreCase(property.Value, "mac", out var address) &&
                (address.ValueKind != JsonValueKind.String ||
                 !MacAddressInspector.TryNormalize(address.GetString(), out var other) || other != key))
        {
            throw new KeeneticRequestException("Invalid MAC-keyed device list entry.");
        }
        return (key, property.Value);
    }

    private static bool IsUnregistered(JsonElement host) =>
        TryGetBooleanLike(host, "registered", out var registered) && !registered ||
        TryGetBooleanLike(host, "known", out var known) && !known;

    private static string? DeviceName(JsonElement host)
    {
        var name = host.ValueKind == JsonValueKind.String ? host.GetString() :
            GetStringPropertyIgnoreCase(host, "name") ??
            GetStringPropertyIgnoreCase(host, "description") ??
            GetStringPropertyIgnoreCase(host, "hostname");
        return string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) ? null : name.Trim();
    }

    private static string? DeviceIp(JsonElement host)
    {
        var text = GetStringPropertyIgnoreCase(host, "ip") ?? GetStringPropertyIgnoreCase(host, "address");
        return IPAddress.TryParse(text, out var ip) && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any)
            ? ip.ToString() : null;
    }

    private static string? DevicePolicy(IEnumerable<JsonElement> entries, bool configured)
    {
        // Only a complete configuration can establish the default by absence of an assignment.
        string? fallback = configured ? string.Empty : null;
        foreach (var entry in entries)
        {
            if (TryGetPolicyValue(entry)?.Trim() is { } id)
            {
                return string.Equals(id, DefaultPolicy, StringComparison.OrdinalIgnoreCase) ? string.Empty : id;
            }

            if (TryGetPropertyIgnoreCase(entry, "policy", out var policy))
            {
                fallback = policy.ValueKind is JsonValueKind.String or JsonValueKind.Null ? string.Empty : null;
            }
        }
        return fallback;
    }

    private static bool? DevicePermission(IEnumerable<JsonElement> entries)
    {
        bool? permitted = null;
        foreach (var entry in entries)
        {
            if (TryGetBooleanLike(entry, "permit", out var permit) && !permit ||
                TryGetBooleanLike(entry, "permitted", out var allowed) && !allowed ||
                TryGetBooleanLike(entry, "access", out var hasAccess) && !hasAccess ||
                TryGetBooleanLike(entry, "blocked", out var blocked) && blocked ||
                TryGetBooleanLike(entry, "deny", out var denied) && denied)
            {
                return false;
            }

            if (permit || allowed || hasAccess)
            {
                permitted = true;
            }
        }
        return permitted;
    }

    public async Task<KnownHostInfo?> GetKnownHostAsync(
        string deviceMac,
        CancellationToken ct = default)
    {
        var normalizedMac = NormalizeRequiredMac(deviceMac);
        var known = await ReadHostListAsync("rci/known/host", optional: false, ct);
        var hosts = known ?? await ReadHostListAsync("rci/show/ip/hotspot", optional: false, ct) ??
            throw new KeeneticRequestException("The router does not provide a list of registered devices.");
        var entries = hosts[normalizedMac];
        var host = known is null ? entries.FirstOrDefault(HasRegistrationEvidence) : entries.FirstOrDefault();
        if (host.ValueKind == JsonValueKind.Undefined || entries.Any(IsUnregistered))
        {
            return null;
        }

        return new KnownHostInfo(normalizedMac, DeviceName(host) ?? string.Empty);
    }

    public async Task<KnownHostInfo> RegisterKnownHostAsync(
        string deviceMac,
        string deviceName,
        CancellationToken ct = default)
    {
        var normalizedMac = NormalizeRequiredMac(deviceMac);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceName);
        var normalizedName = deviceName.Trim();
        if (normalizedName.Any(char.IsControl))
        {
            throw new ArgumentException("Device name must not contain control characters.", nameof(deviceName));
        }

        using (var response = await SendJsonWithAuthAsync(
                   "rci/known/host",
                   new { name = normalizedName, mac = normalizedMac },
                   ct))
        {
            await EnsureSuccessOrThrow(response, "register known host", ct);
        }

        await SaveConfigurationAsync(ct);
        var knownHost = await GetKnownHostAsync(normalizedMac, ct);
        return knownHost ?? throw new KeeneticRequestException(
            "The router accepted the registration command but did not return the device as a known host.");
    }

    public async Task<string> GetCurrentPolicyAsync(string deviceMac, CancellationToken ct = default)
    {
        var mac = NormalizeRequiredMac(deviceMac);
        var assignments = await ReadHostListAsync("rci/ip/hotspot/host", optional: false, ct);
        if (assignments is null)
        {
            using var response = await SendJsonWithAuthAsync("rci/ip/hotspot/host", new { mac }, ct);
            assignments = await ParseHostListAsync(response, ct);
        }

        var policy = DevicePolicy(assignments[mac], configured: true) ??
            throw new KeeneticRequestException("Invalid policy assignment.");
        return policy.Length == 0 ? DefaultPolicy : policy;
    }

    private async Task SaveConfigurationAsync(CancellationToken ct)
    {
        using var response = await SendJsonWithAuthAsync(
            "rci/system/configuration/save",
            new { },
            ct);
        if (response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound)
        {
            return;
        }

        await EnsureSuccessOrThrow(response, "save configuration", ct);
    }

    public async Task<IReadOnlyList<PolicyInfo>> GetPoliciesAsync(CancellationToken ct = default)
    {
        using var response = await SendWithAuthAsync(
            () => SendRciRequestAsync(HttpMethod.Get, "rci/show/rc/ip/policy", null, ct), ct);

        if (response.StatusCode == HttpStatusCode.MethodNotAllowed ||
            response.StatusCode == HttpStatusCode.NotFound)
        {
            return await GetPoliciesFromLegacyEndpointAsync(ct);
        }

        return await ParsePoliciesAsync(response, ct);
    }

    private async Task<IReadOnlyList<PolicyInfo>> GetPoliciesFromLegacyEndpointAsync(CancellationToken ct)
    {
        using var response = await SendWithAuthAsync(
            () => SendRciRequestAsync(HttpMethod.Get, "rci/ip/policy", null, ct), ct);

        if (response.StatusCode == HttpStatusCode.MethodNotAllowed ||
            response.StatusCode == HttpStatusCode.NotFound)
        {
            using var postResponse = await SendJsonWithAuthAsync("rci/ip/policy", new { }, ct);
            return await ParsePoliciesAsync(postResponse, ct);
        }

        return await ParsePoliciesAsync(response, ct);
    }

    // Only the initial password challenge is a credential-free GET. Validate each
    // redirect before contacting its destination, including any HTTP-to-HTTPS upgrade.
    private async Task<HttpResponseMessage> GetChallengeResponseAsync(CancellationToken ct)
    {
        var uri = GetRequestUri("auth");
        for (var redirects = 0; ; redirects++)
        {
            var response = await _http.GetAsync(uri, ct);
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
            {
                if (redirects > 0 && response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized)
                {
                    _baseUri = new Uri(uri, ".");
                }
                return response;
            }

            using (response)
            {
                if (redirects >= 3 || response.Headers.Location is not { } location)
                {
                    throw new KeeneticRequestException("Invalid router authentication redirect.");
                }

                uri = ResolveAuthenticationEndpoint(uri, location.OriginalString, allowUpgrade: true);
            }
        }
    }

    private async Task<AuthenticationChallenge> GetAuthenticationChallengeAsync(CancellationToken ct)
    {
        using var response = await GetChallengeResponseAsync(ct);

        if (response.StatusCode == HttpStatusCode.OK)
        {
            return AuthenticationChallenge.Authenticated;
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new KeeneticAuthException("Router rejected authentication.");
        }

        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            await EnsureSuccessOrThrow(response, "auth challenge", ct);
        }

        var authenticateHeader = GetJoinedHeaderValue(response, "WWW-Authenticate");
        var supportsNdw4 = HeaderContainsScheme(authenticateHeader, Ndw4Scheme);
        var realm = GetHeaderValue(response, "X-NDM-Realm");
        var legacyChallenge = GetHeaderValue(response, "X-NDM-Challenge");
        var supportsNdw2 = HeaderContainsScheme(authenticateHeader, Ndw2Scheme) ||
                           (!string.IsNullOrWhiteSpace(realm) &&
                            !string.IsNullOrWhiteSpace(legacyChallenge));

        if (supportsNdw2 &&
            (string.IsNullOrWhiteSpace(realm) || string.IsNullOrWhiteSpace(legacyChallenge)))
        {
            (realm, legacyChallenge) = await ParseLegacyChallengeBodyAsync(response, ct);
        }

        Uri? ndw4Endpoint = null;
        if (supportsNdw4)
        {
            var endpoint = ParseNdw4Endpoint(authenticateHeader);
            // Firmware may advertise its own root even behind a reverse proxy.
            ndw4Endpoint = endpoint is null or "/auth"
                ? GetRequestUri("auth")
                : ResolveAuthenticationEndpoint(_baseUri, endpoint, allowUpgrade: false);
        }

        return new AuthenticationChallenge(
            false,
            supportsNdw4,
            supportsNdw2,
            ndw4Endpoint,
            realm,
            legacyChallenge);
    }

    private static async Task<(string? Realm, string? Challenge)> ParseLegacyChallengeBodyAsync(
        HttpResponseMessage response,
        CancellationToken ct)
    {
        var json = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            TryGetString(doc.RootElement, "realm", out var realm);
            TryGetString(doc.RootElement, "challenge", out var challenge);
            return (realm, challenge);
        }
        catch (JsonException ex)
        {
            throw new KeeneticRequestException("Invalid auth challenge JSON.", ex);
        }
    }

    private static bool HeaderContainsScheme(string header, string scheme)
    {
        return header.IndexOf(scheme, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string? ParseNdw4Endpoint(string authenticateHeader)
    {
        var match = Regex.Match(
            authenticateHeader,
            @"(?:^|,)\s*x-ndw4-interactive\b[^,]*\bendpoint\s*=\s*""(?<endpoint>[^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["endpoint"].Value : null;
    }

    private Uri ResolveAuthenticationEndpoint(Uri current, string endpoint, bool allowUpgrade)
    {
        if (!Uri.TryCreate(current, endpoint, out var resolved) || !RouterEndpoint.IsRouterUrl(resolved) ||
            !string.Equals(resolved.IdnHost, current.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            !(resolved.Scheme == current.Scheme && resolved.Port == current.Port ||
              allowUpgrade && current.Scheme == Uri.UriSchemeHttp && resolved.Scheme == Uri.UriSchemeHttps) ||
            !resolved.AbsolutePath.StartsWith(_baseUri.AbsolutePath, StringComparison.Ordinal) ||
            !resolved.AbsolutePath.EndsWith("/auth", StringComparison.OrdinalIgnoreCase))
        {
            throw new KeeneticRequestException("Router advertised an unsafe authentication endpoint.");
        }

        return resolved;
    }

    internal async Task EnsureAuthenticatedAsync(CancellationToken ct)
    {
        if (_isAuthenticated)
        {
            return;
        }

        await _authLock.WaitAsync(ct);
        try
        {
            if (_isAuthenticated)
            {
                return;
            }

            await LoginAsync(ct);
        }
        finally
        {
            _authLock.Release();
        }
    }

    private async Task<HttpResponseMessage> SendWithAuthAsync(
        Func<Task<HttpResponseMessage>> send,
        CancellationToken ct)
    {
        await EnsureAuthenticatedAsync(ct);

        var response = await send();
        if (_authMode == RouterAuthMode.AccessToken &&
            IsAuthenticationFailure(response.StatusCode))
        {
            var detail = GetHeaderValue(response, "X-Detail");
            response.Dispose();
            _isAuthenticated = false;
            if (string.Equals(detail?.Split(',', 2)[0].Trim(), "0x2310", StringComparison.OrdinalIgnoreCase))
            {
                throw KeeneticAuthException.TokenHttpsRequired();
            }

            throw new KeeneticAuthException("Invalid or unauthorized access token.");
        }

        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        _isAuthenticated = false;

        await EnsureAuthenticatedAsync(ct);
        response = await send();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            _isAuthenticated = false;
            throw new KeeneticAuthException("Router session could not be authenticated.");
        }

        return response;
    }

    private Task<HttpResponseMessage> SendJsonWithAuthAsync(string path, object payload, CancellationToken ct)
    {
        return SendWithAuthAsync(
            () => SendRciRequestAsync(HttpMethod.Post, path, payload, ct),
            ct);
    }

    private async Task<HttpResponseMessage> SendRciRequestAsync(
        HttpMethod method,
        string path,
        object? payload,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, GetRequestUri(path));
        if (payload is not null)
        {
            request.Content = CreateJsonContent(payload);
        }

        if (_authMode == RouterAuthMode.AccessToken)
        {
            request.Headers.Add(AccessTokenHeaderName, _accessToken);
        }

        return await _http.SendAsync(request, ct);
    }

    private static StringContent CreateJsonContent(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static bool IsAuthenticationFailure(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
    }

    private sealed record Ndw4Phase1(
        string Salt,
        string ServerNonce,
        int Iterations,
        int MemoryCost);

    private sealed record AuthenticationChallenge(
        bool AlreadyAuthenticated,
        bool SupportsNdw4,
        bool SupportsNdw2,
        Uri? Ndw4Endpoint,
        string? Realm,
        string? LegacyChallenge)
    {
        public static AuthenticationChallenge Authenticated { get; } =
            new(true, false, false, null, null, null);
    }

    private static async Task<JsonElement> EnsureSuccessOrThrow(
        HttpResponseMessage response,
        string operation,
        CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new KeeneticRequestException(
                $"{operation} failed: {(int)response.StatusCode} {response.ReasonPhrase}. " +
                TruncateErrorBody(body));
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return default;
        }

        JsonElement root;
        try
        {
            root = JsonElement.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new KeeneticRequestException($"{operation} returned invalid JSON.", ex);
        }

        if (TryFindRciError(root, out var errorMessage))
        {
            throw new KeeneticRequestException($"{operation} failed: {errorMessage}");
        }

        return root;
    }

    private static string TruncateErrorBody(string body)
    {
        return body.Length > MaxErrorBodyLength
            ? body[..MaxErrorBodyLength] + "…"
            : body;
    }

    private Uri GetRequestUri(string relativePath)
    {
        return new Uri(_baseUri, relativePath);
    }

    private static bool HasRegistrationEvidence(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (TryGetBooleanLike(element, "registered", out var registered))
        {
            return registered;
        }

        if (TryGetBooleanLike(element, "known", out var known))
        {
            return known;
        }

        // Keenetic firmware versions that omit the explicit flag keep the user
        // assigned name in `name`; DHCP-supplied names are exposed as `hostname`.
        return !string.IsNullOrWhiteSpace(GetStringPropertyIgnoreCase(element, "name"));
    }

    private static bool TryGetBooleanLike(JsonElement element, string name, out bool value)
    {
        value = false;
        if (!TryGetPropertyIgnoreCase(element, name, out var property))
        {
            return false;
        }

        if (property.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = property.GetBoolean();
            return true;
        }

        if (property.ValueKind == JsonValueKind.String)
        {
            var text = property.GetString()?.Trim();
            if (bool.TryParse(text, out value))
            {
                return true;
            }

            if (string.Equals(text, "yes", StringComparison.OrdinalIgnoreCase) || text == "1")
            {
                value = true;
                return true;
            }

            if (string.Equals(text, "no", StringComparison.OrdinalIgnoreCase) || text == "0")
            {
                value = false;
                return true;
            }

            if (name == "access")
            {
                switch (text?.ToLowerInvariant())
                {
                    case "permit" or "permitted" or "allow" or "allowed":
                        value = true;
                        return true;
                    case "deny" or "denied" or "blocked":
                        value = false;
                        return true;
                }
            }
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var numeric))
        {
            value = numeric != 0;
            return true;
        }

        // An absent flag is normal. An unreadable flag cannot be treated as absent.
        throw new KeeneticRequestException($"Invalid device '{name}' flag.");
    }

    private static string? GetStringPropertyIgnoreCase(JsonElement element, string name)
    {
        return TryGetStringIgnoreCase(element, name, out var value) ? value : null;
    }

    private static bool TryGetStringIgnoreCase(
        JsonElement element,
        string name,
        out string? value)
    {
        value = null;
        if (!TryGetPropertyIgnoreCase(element, name, out var property) ||
            property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryGetPropertyIgnoreCase(
        JsonElement element,
        string name,
        out JsonElement property)
    {
        property = default;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var candidate in element.EnumerateObject())
            {
                if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.ValueKind != JsonValueKind.Undefined)
                    {
                        throw new KeeneticRequestException($"Ambiguous device '{name}' field.");
                    }
                    property = candidate.Value;
                }
            }
        }

        return property.ValueKind != JsonValueKind.Undefined;
    }

    private static string? TryGetPolicyValue(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(element, "policy", out var policyProperty))
            {
                if (policyProperty.ValueKind == JsonValueKind.String)
                {
                    var value = policyProperty.GetString();
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }

                if (policyProperty.ValueKind == JsonValueKind.Object)
                {
                    var value = GetStringPropertyIgnoreCase(policyProperty, "id") ??
                                GetStringPropertyIgnoreCase(policyProperty, "policy") ??
                                GetStringPropertyIgnoreCase(policyProperty, "name") ??
                                GetStringPropertyIgnoreCase(policyProperty, "description");
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }
            }

            var policyId = GetStringPropertyIgnoreCase(element, "policy-id") ??
                           GetStringPropertyIgnoreCase(element, "policyId");
            if (!string.IsNullOrWhiteSpace(policyId))
            {
                return policyId;
            }
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return null;
    }

    private static async Task<IReadOnlyList<PolicyInfo>> ParsePoliciesAsync(
        HttpResponseMessage response,
        CancellationToken ct)
    {
        var root = await EnsureSuccessOrThrow(response, "get policies", ct);
        if (root.ValueKind == JsonValueKind.Undefined)
        {
            return Array.Empty<PolicyInfo>();
        }

        var policyMap = root;
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("policy", out var wrappedPolicyMap))
        {
            policyMap = wrappedPolicyMap;
        }

        if (policyMap.ValueKind == JsonValueKind.Array && policyMap.GetArrayLength() == 0)
        {
            return Array.Empty<PolicyInfo>();
        }

        if (policyMap.ValueKind != JsonValueKind.Object)
        {
            throw new KeeneticRequestException("Invalid policies response shape.");
        }

        var policies = new List<PolicyInfo>();
        foreach (var property in policyMap.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name) ||
                property.Value.ValueKind != JsonValueKind.Object)
            {
                throw new KeeneticRequestException("Invalid policy entry in response.");
            }

            var name = ExtractPolicyName(property.Value) ?? property.Name;
            policies.Add(new PolicyInfo(property.Name, name));
        }

        return NormalizePolicies(policies);
    }

    private static bool TryFindRciError(JsonElement element, out string? message)
    {
        message = null;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (TryGetString(element, "status", out var status) &&
                    string.Equals(status, "error", StringComparison.OrdinalIgnoreCase))
                {
                    var detail = GetStringProperty(element, "message") ??
                                 GetStringProperty(element, "ident") ??
                                 "Router reported an RCI error.";
                    var code = GetStringProperty(element, "code");
                    message = string.IsNullOrWhiteSpace(code)
                        ? detail
                        : $"{detail} (code {code})";
                    return true;
                }

                foreach (var property in element.EnumerateObject())
                {
                    if (TryFindRciError(property.Value, out message))
                    {
                        return true;
                    }
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (TryFindRciError(item, out message))
                    {
                        return true;
                    }
                }
                break;
        }

        return false;
    }

    private static string? ExtractPolicyName(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            return GetStringProperty(element, "description") ??
                   GetStringProperty(element, "name") ??
                   GetStringProperty(element, "id") ??
                   GetStringProperty(element, "policy");
        }

        return null;
    }

    private static IReadOnlyList<PolicyInfo> NormalizePolicies(IEnumerable<PolicyInfo> policies)
    {
        return policies
            .Where(static policy => !string.IsNullOrWhiteSpace(policy.Id))
            .GroupBy(static policy => policy.Id, StringComparer.OrdinalIgnoreCase)
            .Select(static group =>
                group.OrderByDescending(static policy =>
                        !string.IsNullOrWhiteSpace(policy.Name) &&
                        !string.Equals(policy.Name, policy.Id, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(static policy => policy.Name, StringComparer.OrdinalIgnoreCase)
                    .First())
            .OrderBy(static policy => policy.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? GetStringProperty(JsonElement element, string name)
    {
        return TryGetString(element, name, out var value) ? value : null;
    }

    private static bool TryGetString(JsonElement element, string name, out string? value)
    {
        value = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = prop.GetString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryGetInt32(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(name, out var property) &&
               property.ValueKind == JsonValueKind.Number &&
               property.TryGetInt32(out value);
    }

    private static string NormalizeRequiredMac(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return MacAddressInspector.TryNormalize(value, out var normalized)
            ? normalized
            : throw new ArgumentException("A valid unicast MAC address is required.", nameof(value));
    }

    private static string ComputeMd5Hex(string input)
    {
#pragma warning disable CA5351 // MD5 is mandated by Keenetic's challenge-response protocol.
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
#pragma warning restore CA5351
#pragma warning disable CA1308 // Keenetic's authentication protocol requires lowercase hexadecimal.
        return Convert.ToHexString(hash).ToLowerInvariant();
#pragma warning restore CA1308
    }

    private static string ComputeSha256Hex(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
#pragma warning disable CA1308 // Keenetic's authentication protocol requires lowercase hexadecimal.
        return Convert.ToHexString(hash).ToLowerInvariant();
#pragma warning restore CA1308
    }

    public void Dispose()
    {
        _http.Dispose();
        _authLock.Dispose();
    }

    private static string? GetHeaderValue(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        if (response.Content.Headers.TryGetValues(name, out var contentValues))
        {
            foreach (var value in contentValues)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static string GetJoinedHeaderValue(HttpResponseMessage response, string name)
    {
        var values = new List<string>();
        if (response.Headers.TryGetValues(name, out var headerValues))
        {
            values.AddRange(headerValues.Where(value => !string.IsNullOrWhiteSpace(value)));
        }

        if (response.Content.Headers.TryGetValues(name, out var contentValues))
        {
            values.AddRange(contentValues.Where(value => !string.IsNullOrWhiteSpace(value)));
        }

        return string.Join(",", values);
    }
}

internal sealed class PolicyInfo
{
    public PolicyInfo(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public string Id { get; }
    public string Name { get; }
}

internal sealed record KnownHostInfo(string MacAddress, string Name);

internal sealed record RouterDevice(
    string MacAddress,
    string Name,
    string? IpAddress,
    string? PolicyId,
    bool? Permitted);

internal sealed class KeeneticAuthException : Exception
{
    public bool RequiresHttps { get; private init; }

    public static KeeneticAuthException TokenHttpsRequired() =>
        new("Access token authentication requires HTTPS.") { RequiresHttps = true };

    public KeeneticAuthException()
    {
    }

    public KeeneticAuthException(string message) : base(message)
    {
    }

    public KeeneticAuthException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

internal sealed class KeeneticRequestException : Exception
{
    public KeeneticRequestException()
    {
    }

    public KeeneticRequestException(string message) : base(message)
    {
    }

    public KeeneticRequestException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
