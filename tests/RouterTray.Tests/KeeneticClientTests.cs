using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace RouterTray.Tests;

public sealed class KeeneticClientTests
{
    [Fact]
    public async Task SetPolicyAsync_ProductionHttpHandlerDoesNotReplayRedirectedWrite()
    {
        // Stub handlers bypass HttpClientHandler's automatic redirect logic.
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var client = new KeeneticClient(new Uri($"http://{server.LocalEndpoint}/home/"), "user", "password");
        var write = client.SetPolicyAsync("Policy1", "02:11:22:33:44:55", ct);

        await Reply("GET /home/auth", "200 OK");
        await Reply("POST /home/rci/ip/hotspot/host", "307 Temporary Redirect\r\nLocation: /elsewhere");

        var error = await Assert.ThrowsAsync<KeeneticRequestException>(() => write);
        Assert.Contains("307", error.Message);
        Assert.False(server.Pending());

        async Task Reply(string expected, string status)
        {
            using var connection = await server.AcceptTcpClientAsync(ct);
            var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            Assert.StartsWith(expected + " HTTP/", await reader.ReadLineAsync(ct));
            int length = 0;
            while (await reader.ReadLineAsync(ct) is { Length: > 0 } header)
            {
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(header.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture);
            }
            // Drain the small ASCII JSON request before closing the connection.
            if (length > 0) Assert.Equal(length, await reader.ReadBlockAsync(new char[length], ct));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), ct);
        }
    }

    [Fact]
    public async Task LoginAsync_UsesNdw4WhenRouterAdvertisesNewAndLegacyProtocols()
    {
        const string password = "test-password";
        const string serverNonce = "server-nonce@example%value";
        const string expectedClientProof =
            "nhprkl5zzuo5mEjFLpxDIBxeCpAUKMc3HZ6yv+IKPhqsjlmgX4z91S/WdGth8NAR7mng+3RfycCnvj1ybuR52A==";
        const string serverSignature =
            "JmkWM31tYAwmpUx7HFenRKz/HZJnSVOfMzPLVthPnP0tHdaPou+bpfjeinxgj/sPBEVQ+UIQTtCjt3m3QA/c7w==";
        const string expectedSignatureProof =
            "9L/R3fewWoaSnGtJDaTzmSZSospttuppVSB1FR/AsK7VZfK8U2yqsrz8Am2oKMREB/EarLF6E6rgeyuCcQxjLQ==";

        var handler = new StubHandler(async (request, requestIndex, ct) =>
        {
            switch (requestIndex)
            {
                case 0:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.Equal("/auth", request.RequestUri!.AbsolutePath);
                    var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                    challenge.Headers.TryAddWithoutValidation(
                        "WWW-Authenticate",
                        "x-ndw2-interactive endpoint=\"/auth\", " +
                        "x-ndw4-interactive endpoint=\"/auth\"");
                    challenge.Headers.TryAddWithoutValidation("X-NDM-Realm", "Test Router");
                    challenge.Headers.TryAddWithoutValidation("X-NDM-Challenge", "legacy-challenge");
                    return challenge;

                case 1:
                    {
                        using var body = await ReadJsonAsync(request, ct);
                        Assert.Equal("codex", body.RootElement.GetProperty("login").GetString());
                        Assert.Equal(
                            "EBESExQVFhcYGRobHB0eHw==",
                            body.RootElement.GetProperty("nonce").GetString());
                        return CreateNdw4DataResponse(
                            """
                        {
                          "salt": "AAECAwQFBgcICQoLDA0ODw==",
                          "nonce": "server-nonce@example%value",
                          "iter": 2,
                          "memcost": 8
                        }
                        """);
                    }

                case 2:
                    {
                        using var body = await ReadJsonAsync(request, ct);
                        Assert.Equal(serverNonce, body.RootElement.GetProperty("nonce").GetString());
                        Assert.Equal(expectedClientProof, body.RootElement.GetProperty("proof").GetString());
                        return CreateNdw4DataResponse($$"""{"signature":"{{serverSignature}}"}""");
                    }

                case 3:
                    {
                        using var body = await ReadJsonAsync(request, ct);
                        Assert.Equal(serverNonce, body.RootElement.GetProperty("nonce").GetString());
                        Assert.Equal(
                            expectedSignatureProof,
                            body.RootElement.GetProperty("signature-proof").GetString());
                        return new HttpResponseMessage(HttpStatusCode.OK);
                    }

                default:
                    throw new InvalidOperationException("Unexpected request.");
            }
        });

        using var client = new KeeneticClient(
            new Uri("http://router.example/"),
            RouterAuthMode.Password,
            "codex",
            password,
            string.Empty,
            handler,
            () => Enumerable.Range(16, 16).Select(value => (byte)value).ToArray());

        await client.LoginAsync();

        Assert.True(client.IsAuthenticated);
        Assert.Equal(KeeneticAuthProtocol.Ndw4, client.AuthenticationProtocol);
        Assert.Equal(4, handler.RequestCount);
    }

    [Fact]
    public async Task LoginAsync_UsesLegacyNdw2OnOlderFirmware()
    {
        const string realm = "Legacy Router";
        const string challengeValue = "legacy-challenge";
        const string password = "legacy-password";
        const string expectedPassword = "e93a7c201c52f04ced170de7be82324aa9950881b69d5e0dc18ae28742d247db";

        var handler = new StubHandler(async (request, requestIndex, ct) =>
        {
            if (requestIndex == 0)
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.TryAddWithoutValidation(
                    "WWW-Authenticate",
                    "x-ndw2-interactive endpoint=\"/auth\"");
                challenge.Headers.TryAddWithoutValidation("X-NDM-Realm", realm);
                challenge.Headers.TryAddWithoutValidation("X-NDM-Challenge", challengeValue);
                return challenge;
            }

            Assert.Equal(1, requestIndex);
            Assert.Equal(HttpMethod.Post, request.Method);
            using var body = await ReadJsonAsync(request, ct);
            Assert.Equal("codex", body.RootElement.GetProperty("login").GetString());
            Assert.Equal(expectedPassword, body.RootElement.GetProperty("password").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var client = new KeeneticClient(
            new Uri("http://legacy-router.example/"),
            RouterAuthMode.Password,
            "codex",
            password,
            string.Empty,
            handler);

        await client.LoginAsync();

        Assert.True(client.IsAuthenticated);
        Assert.Equal(KeeneticAuthProtocol.Ndw2, client.AuthenticationProtocol);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task LoginAsync_FollowsSameHostHttpsUpgradeAndKeepsProxyPrefixForLaterRequests()
    {
        var handler = new StubHandler((request, index, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            if (index == 0)
            {
                Assert.Equal("http://router.example/home/auth", request.RequestUri!.AbsoluteUri);
                var redirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                redirect.Headers.Location = new Uri("https://router.example:8443/home/auth");
                return Task.FromResult(redirect);
            }

            Assert.Equal("https://router.example:8443/home/" + (index == 1 ? "auth" : "rci/show/rc/ip/policy"),
                request.RequestUri!.AbsoluteUri);
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, "{}"));
        });
        using var client = new KeeneticClient(new Uri("http://router.example/home"),
            RouterAuthMode.Password, "user", "password", "", handler);

        await client.GetPoliciesAsync();

        Assert.Equal(3, handler.RequestCount);
    }

    [Theory]
    [InlineData("https://other.example/home/auth")]
    [InlineData("http://router.example/home/auth")]
    [InlineData("https://user@router.example/home/auth")]
    [InlineData("https://router.example/home/auth?query")]
    [InlineData("/home/not-auth")]
    [InlineData("/other/auth")]
    public async Task LoginAsync_RejectsUnexpectedChallengeRedirectBeforeFollowing(string location)
    {
        var handler = new StubHandler((_, _, _) =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            redirect.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
            return Task.FromResult(redirect);
        });
        using var client = new KeeneticClient(new Uri("https://router.example/home/"),
            RouterAuthMode.Password, "user", "password", "", handler);

        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.LoginAsync());
        Assert.False(client.IsAuthenticated);
        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData("x-ndw4-interactive")]
    [InlineData("x-ndw4-interactive endpoint=\"/auth\"")]
    public async Task LoginAsync_KeepsProxyPrefixForNdw4Challenge(string scheme)
    {
        var handler = new StubHandler((request, index, _) =>
        {
            Assert.Equal("https://router.example/home/auth", request.RequestUri!.AbsoluteUri);
            if (index == 0)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", scheme);
                return Task.FromResult(challenge);
            }

            Assert.Equal(HttpMethod.Post, request.Method);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        });
        using var client = new KeeneticClient(new Uri("https://router.example/home/"),
            RouterAuthMode.Password, "user", "password", "", handler);

        await Assert.ThrowsAsync<KeeneticAuthException>(() => client.LoginAsync());
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetKnownHostAsync_RejectsHttpGatewayBeforeSendingToken()
    {
        var handler = new StubHandler((_, _, _) => throw new InvalidOperationException("Unexpected request."));
        using var client = new KeeneticClient(
            RouterEndpoint.CreateGatewayUri("192.168.1.1"),
            RouterAuthMode.AccessToken,
            string.Empty,
            string.Empty,
            "test-token",
            handler);

        var error = await Assert.ThrowsAsync<KeeneticAuthException>(
            () => client.GetKnownHostAsync("02:11:22:33:44:55"));

        Assert.True(error.RequiresHttps);
        Assert.False(client.IsAuthenticated);
        Assert.Equal(0, handler.RequestCount);
        Assert.Equal(UiText.TokenHttpsRequiredMessage, UiText.SetupConnectionAuthFailed(error));
        Assert.Equal(UiText.TokenHttpsRequiredMessage, UiText.AuthFailedMessage(error));
    }

    [Fact]
    public async Task GetPoliciesAsync_SendsAccessTokenOnlyInHeaderAndSkipsInteractiveLogin()
    {
        const string accessToken = "token-value";
        var handler = new StubHandler((request, requestIndex, _) =>
        {
            Assert.Equal(0, requestIndex);
            Assert.Equal(Uri.UriSchemeHttps, request.RequestUri!.Scheme);
            Assert.Equal("/rci/show/rc/ip/policy", request.RequestUri!.AbsolutePath);
            Assert.DoesNotContain(accessToken, request.RequestUri.OriginalString, StringComparison.Ordinal);
            Assert.True(request.Headers.TryGetValues("X-NDMA-TKN", out var values));
            Assert.Equal(accessToken, Assert.Single(values));
            return Task.FromResult(CreateJsonResponse(
                HttpStatusCode.OK,
                """{"Policy0":{"description":"VPN"}}"""));
        });

        using var client = new KeeneticClient(
            new Uri("https://router.example/"),
            RouterAuthMode.AccessToken,
            string.Empty,
            string.Empty,
            accessToken,
            handler);

        var policies = await client.GetPoliciesAsync();

        var policy = Assert.Single(policies);
        Assert.Equal(("Policy0", "VPN"), (policy.Id, policy.Name));
        Assert.Equal(KeeneticAuthProtocol.AccessToken, client.AuthenticationProtocol);
        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("0x2310, secure connection required", true)]
    [InlineData("0x23101, another error", false)]
    public async Task GetPoliciesAsync_DistinguishesHttpsRequirementFromRejectedToken(
        string? detail, bool requiresHttps)
    {
        var handler = new StubHandler((_, _, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
            if (detail is not null)
            {
                response.Headers.Add("X-Detail", detail);
            }
            return Task.FromResult(response);
        });
        using var client = CreateTokenClient(handler);

        var error = await Assert.ThrowsAsync<KeeneticAuthException>(() => client.GetPoliciesAsync());

        Assert.Equal(requiresHttps, error.RequiresHttps);
        Assert.False(client.IsAuthenticated);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GetKnownHostAsync_FindsRegisteredDeviceInKnownHostConfiguration()
    {
        var handler = new StubHandler((request, requestIndex, _) =>
        {
            Assert.Equal(0, requestIndex);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/rci/known/host", request.RequestUri!.AbsolutePath);
            return Task.FromResult(CreateJsonResponse(
                HttpStatusCode.OK,
                """{"host":[{"name":"Work PC","mac":"02:11:22:33:44:55"}]}"""));
        });
        using var client = CreateTokenClient(handler);

        var host = await client.GetKnownHostAsync("02-11-22-33-44-55");

        Assert.NotNull(host);
        Assert.Equal("02:11:22:33:44:55", host.MacAddress);
        Assert.Equal("Work PC", host.Name);
        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData("00:AA:BB:CC:DD:01", null)]
    [InlineData("00:AA:BB:CC:DD:02", "Registered PC")]
    public async Task GetKnownHostAsync_FallsBackToHotspotAndRequiresRegistrationEvidence(
        string mac, string? expected)
    {
        var handler = new StubHandler((request, requestIndex, _) =>
        {
            if (requestIndex == 0)
            {
                Assert.Equal("/rci/known/host", request.RequestUri!.AbsolutePath);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.MethodNotAllowed));
            }

            Assert.Equal(1, requestIndex);
            Assert.Equal("/rci/show/ip/hotspot", request.RequestUri!.AbsolutePath);
            return Task.FromResult(CreateJsonResponse(
                HttpStatusCode.OK,
                """
                {
                  "host": [
                    {"mac":"00:AA:BB:CC:DD:01","hostname":"unregistered-pc"},
                    {"mac":"00:AA:BB:CC:DD:02","name":"Registered PC","registered":true}
                  ]
                }
                """));
        });
        using var client = CreateTokenClient(handler);

        var host = await client.GetKnownHostAsync(mac);

        Assert.Equal(expected, host?.Name);
    }

    [Theory]
    [InlineData("""{"host":[{"mac":"02:11:22:33:44:55","name":"TV","registered":false}]}""")]
    [InlineData("""{"host":[],"ap":{"mac":"02:11:22:33:44:55"}}""")]
    [InlineData("""{"mac":"02:11:22:33:44:55","hosts":[{"mac":"02:11:22:33:44:66"}]}""")]
    [InlineData("""{"host":[{"mac":"02:11:22:33:44:55"},{"mac":"021122334455","known":"no"}]}""")]
    public async Task GetKnownHostAsync_DoesNotConfirmUnregisteredDevicesOrInfrastructure(string known)
    {
        var handler = DeviceHandler(known, null, null);
        using var client = CreateTokenClient(handler);

        Assert.Null(await client.GetKnownHostAsync("02:11:22:33:44:55"));
        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData("""{"unexpected":"response"}""")]
    [InlineData("""{"ap":{"mac":"02:11:22:33:44:55","name":"Access Point"}}""")]
    [InlineData("""{"metadata":{"host":[{"mac":"02:11:22:33:44:55"}]}}""")]
    public async Task UnknownHostListCannotConfirmRegistrationOrAuthorizeWrites(string known)
    {
        var handler = DeviceHandler(known, "[]", "[]");
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.GetKnownHostAsync("02:11:22:33:44:55"));
        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.GetDevicesAsync());
        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.SetDevicePolicyAsync("Policy1", "02:11:22:33:44:55"));
        Assert.Equal(3, handler.RequestCount);
    }

    [Theory]
    [InlineData("""{"host":[{"MAC":"02:11:22:33:44:55","policy":{"id":"Policy1"}}]}""", "Policy1")]
    [InlineData("""{"mac":"02:11:22:33:44:66","hosts":[{"mac":"02:11:22:33:44:55","policy":"Policy1"}]}""", "Policy1")]
    [InlineData("""{"host":{"02:11:22:33:44:55":"Policy2"}}""", "Policy2")]
    [InlineData("""{"host":[],"ap":{"mac":"02:11:22:33:44:55","policy":"Policy1"}}""", "default")]
    [InlineData("""[{"mac":"00:AA:BB:CC:DD:01","policy":"Policy1"}]""", "default")]
    public async Task GetCurrentPolicyAsync_UsesOnlyTheMatchingClient(string rules, string expected)
    {
        using var client = CreateTokenClient(DeviceHandler(null, null, rules));
        Assert.Equal(expected, await client.GetCurrentPolicyAsync("02-11-22-33-44-55"));
    }

    [Theory]
    [InlineData("""{"unexpected":"response"}""")]
    [InlineData("""{"host":[{"mac":"02:11:22:33:44:55","policy":{"unexpected":"value"}}]}""")]
    [InlineData("""{"host":{"021122334455":{"mac":"021122334466","policy":"Policy1"},"021122334477":"Policy2"}}""")]
    public async Task GetCurrentPolicyAsync_UnreadableAssignmentsDoNotSelectTheDefaultPolicy(string rules)
    {
        using var client = CreateTokenClient(DeviceHandler(null, null, rules));
        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.GetCurrentPolicyAsync("02:11:22:33:44:55"));
    }

    [Fact]
    public async Task GetCurrentPolicyAsync_FallsBackToPostWithoutChangingAccessRules()
    {
        var handler = DeviceHandler(null, null, null, async (request, ct) =>
        {
            Assert.Equal("/rci/ip/hotspot/host", request.RequestUri!.AbsolutePath);
            using var body = await ReadJsonAsync(request, ct);
            Assert.Equal(1, body.RootElement.GetPropertyCount());
            Assert.Equal("02:11:22:33:44:55", body.RootElement.GetProperty("mac").GetString());
            return CreateJsonResponse(HttpStatusCode.OK, """{"mac":"02:11:22:33:44:55","policy-id":"Policy0"}""");
        });
        using var client = CreateTokenClient(handler);

        Assert.Equal("Policy0", await client.GetCurrentPolicyAsync("02-11-22-33-44-55"));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetDevicesAsync_JoinsRegisteredClientsByMacWithoutPerDeviceRequests()
    {
        var handler = DeviceHandler(
            """
            {"accessPoint":{"mac":"00:AA:BB:CC:DD:10"},"host":[
                {"mac":"02-11-22-33-44-55","name":"  TV  "},
                {"mac":"021122334455","name":"Duplicate"},
                {"mac":"00:AA:BB:CC:DD:02","name":"Tablet"},
                {"mac":"00:AA:BB:CC:DD:03","description":"Speaker"},
                {"mac":"00:AA:BB:CC:DD:04","registered":false},
                {"mac":"FF:FF:FF:FF:FF:FF"}
            ]}
            """,
            """
            {"host":[
                {"mac":"00:AA:BB:CC:DD:01","hostname":"Guest","ip":"192.168.1.30"},
                {"mac":"02:11:22:33:44:55","hostname":"TV-01","ip":"192.168.1.20"},
                {"mac":"00:AA:BB:CC:DD:02","address":"192.168.1.18","permit":false}
            ]}
            """,
            """
            {"host":{
                "00:aa:bb:cc:dd:01":{"policy":"Policy0"},
                "00:aa:bb:cc:dd:02":{"policy-id":"Policy1","permit":true},
                "02:11:22:33:44:55":{"Policy":{"Id":"Policy2"},"permit":"yes"}
            }}
            """);
        using var client = CreateTokenClient(handler);

        var devices = await client.GetDevicesAsync();

        Assert.Equal(3, devices.Count);
        Assert.Contains(new RouterDevice("02:11:22:33:44:55", "TV", "192.168.1.20", "Policy2", true), devices);
        Assert.Contains(new RouterDevice("00:AA:BB:CC:DD:02", "Tablet", "192.168.1.18", "Policy1", false), devices);
        Assert.Contains(new RouterDevice("00:AA:BB:CC:DD:03", "Speaker", null, string.Empty, null), devices);
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task GetDevicesAsync_FallsBackToRegisteredHotspotEntriesOnly()
    {
        var handler = DeviceHandler(null,
            """
            [
                {"mac":"00:AA:BB:CC:DD:01","hostname":"Guest"},
                {"mac":"00:AA:BB:CC:DD:02","name":"Phone","known":"no"},
                {"mac":"00:AA:BB:CC:DD:03","registered":1,"hostname":"Speaker"},
                {"mac":"00:AA:BB:CC:DD:04","name":"TV","ip":"0.0.0.0"}
            ]
            """,
            """[{"mac":"00:AA:BB:CC:DD:04","policy":"default"}]""");
        using var client = CreateTokenClient(handler);

        var devices = await client.GetDevicesAsync();

        Assert.Equal(2, devices.Count);
        Assert.Contains(new RouterDevice("00:AA:BB:CC:DD:03", "Speaker", null, string.Empty, null), devices);
        Assert.Contains(new RouterDevice("00:AA:BB:CC:DD:04", "TV", null, string.Empty, null), devices);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"status":[{"status":"error","message":"Read failed"}]}""")]
    [InlineData("""{"unexpected":"response"}""")]
    [InlineData("invalid JSON")]
    public async Task GetDevicesAsync_UnavailableAssignmentsAreDistinctFromDefault(string? assignments)
    {
        var handler = DeviceHandler(
            """{"02:11:22:33:44:55":{"name":"TV"},"00:AA:BB:CC:DD:02":{"name":"Tablet"}}""",
            """{"host":[{"mac":"00:AA:BB:CC:DD:02","policy":"Policy1"}]}""", assignments);
        using var client = CreateTokenClient(handler);

        var devices = await client.GetDevicesAsync();

        Assert.Contains(new RouterDevice("02:11:22:33:44:55", "TV", null, null, null), devices);
        Assert.Contains(new RouterDevice("00:AA:BB:CC:DD:02", "Tablet", null, "Policy1", null), devices);
    }

    [Theory]
    [InlineData("Policy2", "/rci/ip/hotspot/host")]
    [InlineData(null, "/rci/ip/hotspot/host/policy")]
    public async Task SetDevicePolicyAsync_WritesOnlyTheRequestedMacAndPolicy(
        string? policyId, string path)
    {
        var handler = DeviceHandler(
            """{"host":[{"mac":"02:11:22:33:44:55","name":"TV"}]}""",
            """{"host":[]}""",
            """[{"mac":"02:11:22:33:44:55","permit":true,"policy":"Policy1"}]""",
            async (request, ct) =>
            {
                Assert.Equal(path, request.RequestUri!.AbsolutePath);
                using var body = await ReadJsonAsync(request, ct);
                var payload = body.RootElement;
                Assert.Equal(2, payload.GetPropertyCount());
                Assert.False(payload.TryGetProperty("permit", out _));
                Assert.Equal("02:11:22:33:44:55", payload.GetProperty("mac").GetString());
                if (policyId is null)
                {
                    Assert.True(payload.GetProperty("no").GetBoolean());
                }
                else
                {
                    Assert.Equal(policyId, payload.GetProperty("policy").GetString());
                }
                return CreateJsonResponse(HttpStatusCode.OK, """{"status":[{"status":"ok"}]}""");
            });
        using var client = CreateTokenClient(handler);

        await client.SetDevicePolicyAsync(policyId, "02-11-22-33-44-55");

        Assert.Equal(4, handler.RequestCount);
    }

    [Theory]
    [InlineData("""[{"mac":"02:11:22:33:44:55","permit":false}]""")]
    [InlineData("""[{"mac":"02:11:22:33:44:55","deny":true}]""")]
    [InlineData("""{"mac":"021122334466","host":[{"mac":"021122334455","permit":false}]}""")]
    [InlineData("""{"host":{"021122334455":{"mac":"021122334466","permit":false},"021122334477":{"permit":true}}}""")]
    [InlineData("""{"host":{"021122334455":{"mac":null,"permit":false},"021122334477":{"permit":true}}}""")]
    [InlineData("""{"host":{"021122334455":false,"021122334477":{"permit":true}}}""")]
    [InlineData("""[{"mac":"021122334477","permit":true},{"permit":false}]""")]
    [InlineData("""[{"mac":"021122334455","permit":{"value":false}}]""")]
    [InlineData("""[{"mac":"021122334455","permit":true,"Permit":false}]""")]
    [InlineData("""{"host":[],"hosts":[{"mac":"021122334455","permit":false}]}""")]
    [InlineData("""{"status":[{"status":"error","message":"Cannot read rules"}]}""")]
    [InlineData(null)]
    public async Task SetDevicePolicyAsync_RejectsBlockedClientsAndUnreadableRules(string? rules)
    {
        var handler = DeviceHandler(
            """{"02:11:22:33:44:55":{"name":"TV"}}""",
            """[{"mac":"02:11:22:33:44:55","permit":true}]""", rules);
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAsync<KeeneticRequestException>(
            () => client.SetDevicePolicyAsync(null, "02:11:22:33:44:55"));

        Assert.Equal(3, handler.RequestCount);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"host":[]}""")]
    [InlineData("""{"hosts":{"02:11:22:33:44:55":{"mac":"02-11-22-33-44-55","policy":"Policy1"}}}""")]
    [InlineData("""{"021122334477":"Policy1"}""")]
    public async Task SetDevicePolicyAsync_AllowsCompleteRulesWithoutExplicitPermit(string rules)
    {
        var handler = DeviceHandler(
            """{"mac":"021122334466","hosts":[{"mac":"021122334455","name":"TV"}]}""",
            "[]", rules, (request, _) =>
            {
                Assert.Equal("/rci/ip/hotspot/host", request.RequestUri!.AbsolutePath);
                return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, "{}"));
            });
        using var client = CreateTokenClient(handler);

        await client.SetDevicePolicyAsync("Policy2", "02:11:22:33:44:55");
        Assert.Equal(4, handler.RequestCount);
    }

    [Theory]
    [InlineData("""{"access":"deny"}""")]
    [InlineData("""{"registered":false}""")]
    [InlineData("""{"permit":true,"blocked":true}""")]
    public async Task SetDevicePolicyAsync_RespectsHotspotRestrictionsEvenWithPermissiveConfiguration(string state)
    {
        var handler = DeviceHandler(
            """{"02:11:22:33:44:55":{"name":"TV"}}""",
            "{\"02:11:22:33:44:55\":" + state + "}",
            """[{"mac":"02:11:22:33:44:55","permit":true}]""");
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAsync<KeeneticRequestException>(
            () => client.SetDevicePolicyAsync("Policy1", "02:11:22:33:44:55"));
    }

    [Fact]
    public async Task SetDevicePolicyAsync_RejectsInvalidTargetBeforeReadingOrWriting()
    {
        var handler = DeviceHandler(null, null, null);
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAsync<ArgumentException>(
            () => client.SetDevicePolicyAsync("Policy1", "FF:FF:FF:FF:FF:FF"));

        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task SetDevicePolicyAsync_RejectsDeviceRemovedSinceOpeningMenu()
    {
        var handler = DeviceHandler("""{"host":[]}""", null, null);
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAsync<KeeneticRequestException>(
            () => client.SetDevicePolicyAsync("Policy1", "02:11:22:33:44:55"));

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task SetDevicePolicyAsync_RejectsRciWriteErrorInsideHttpSuccess()
    {
        var handler = DeviceHandler(
            """{"02:11:22:33:44:55":{"name":"TV"}}""", null, "[]",
            (_, _) => Task.FromResult(CreateJsonResponse(HttpStatusCode.OK,
                """{"status":[{"status":"error","message":"Rejected device policy."}]}""")));
        using var client = CreateTokenClient(handler);

        var error = await Assert.ThrowsAsync<KeeneticRequestException>(
            () => client.SetDevicePolicyAsync("Policy1", "02:11:22:33:44:55"));

        Assert.Contains("Rejected device policy.", error.Message, StringComparison.Ordinal);
    }

    private static StubHandler DeviceHandler(
        string? known, string? hotspot, string? rules,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? onWrite = null)
    {
        return new StubHandler((request, _, ct) =>
        {
            if (request.Method == HttpMethod.Post && onWrite != null)
            {
                return onWrite(request, ct);
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            var json = request.RequestUri!.AbsolutePath switch
            {
                "/rci/known/host" => known,
                "/rci/show/ip/hotspot" => hotspot,
                "/rci/ip/hotspot/host" => rules,
                _ => throw new InvalidOperationException("Unexpected request.")
            };
            return Task.FromResult(json == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : CreateJsonResponse(HttpStatusCode.OK, json));
        });
    }

    [Fact]
    public async Task RegisterKnownHostAsync_RegistersSavesAndVerifiesDevice()
    {
        var handler = new StubHandler(async (request, requestIndex, ct) =>
        {
            switch (requestIndex)
            {
                case 0:
                    Assert.Equal(HttpMethod.Post, request.Method);
                    Assert.Equal("/rci/known/host", request.RequestUri!.AbsolutePath);
                    using (var body = await ReadJsonAsync(request, ct))
                    {
                        Assert.Equal("RouterTray PC", body.RootElement.GetProperty("name").GetString());
                        Assert.Equal("02:11:22:33:44:55", body.RootElement.GetProperty("mac").GetString());
                    }

                    return CreateJsonResponse(HttpStatusCode.OK, """{"status":[{"status":"ok"}]}""");

                case 1:
                    Assert.Equal(HttpMethod.Post, request.Method);
                    Assert.Equal("/rci/system/configuration/save", request.RequestUri!.AbsolutePath);
                    return CreateJsonResponse(HttpStatusCode.OK, """{"status":[{"status":"ok"}]}""");

                case 2:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.Equal("/rci/known/host", request.RequestUri!.AbsolutePath);
                    return CreateJsonResponse(
                        HttpStatusCode.OK,
                        """{"host":[{"name":"RouterTray PC","mac":"02:11:22:33:44:55"}]}""");

                default:
                    throw new InvalidOperationException("Unexpected request.");
            }
        });
        using var client = CreateTokenClient(handler);

        var host = await client.RegisterKnownHostAsync(
            "02-11-22-33-44-55",
            " RouterTray PC ");

        Assert.Equal("RouterTray PC", host.Name);
        Assert.Equal(3, handler.RequestCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Office-PC")]
    public async Task CheckDeviceAndPoliciesAsync_VerifiesTheHostOnceBeforeLoadingPolicies(string? registerAs)
    {
        var steps = new List<string>();
        var handler = new StubHandler((request, _, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            steps.Add($"{request.Method} {path}");
            var json = path switch
            {
                "/rci/known/host" when request.Method == HttpMethod.Get =>
                    """{"host":[{"name":"Office-PC","mac":"02:11:22:33:44:55"}]}""",
                "/rci/show/rc/ip/policy" => """{"Policy0":{"description":"VPN"}}""",
                _ => """{"status":[{"status":"ok"}]}"""
            };
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, json));
        });
        using var client = CreateTokenClient(handler);

        var result = await FirstRunSetupForm.CheckDeviceAndPoliciesAsync(
            client, "02:11:22:33:44:55", registerAs, host => steps.Add(host.Name), CancellationToken.None);

        var expected = new List<string>();
        if (registerAs is not null)
        {
            expected.Add("POST /rci/known/host");
            expected.Add("POST /rci/system/configuration/save");
        }
        expected.Add("GET /rci/known/host");
        expected.Add("Office-PC");
        expected.Add("GET /rci/show/rc/ip/policy");
        Assert.Equal(expected, steps);
        Assert.Equal(FirstRunSetupForm.ReviewPolicies(1), result);
    }

    [Fact]
    public async Task CheckDeviceAndPoliciesAsync_UnknownDeviceWaitsForExplicitRegistration()
    {
        var handler = new StubHandler((request, _, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/rci/known/host", request.RequestUri!.AbsolutePath);
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, """{"host":[]}"""));
        });
        using var client = CreateTokenClient(handler);

        var result = await FirstRunSetupForm.CheckDeviceAndPoliciesAsync(
            client, "02:11:22:33:44:55", null, _ => Assert.Fail("Unexpected registration."), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task CheckDeviceAndPoliciesAsync_PolicyFailureLeavesTheDeviceConfirmed()
    {
        KnownHostInfo? confirmed = null;
        var handler = new StubHandler((request, index, _) =>
        {
            if (index == 0)
            {
                return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK,
                    """{"host":[{"name":"Office-PC","mac":"02:11:22:33:44:55"}]}"""));
            }

            Assert.Equal("/rci/show/rc/ip/policy", request.RequestUri!.AbsolutePath);
            Assert.NotNull(confirmed);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAsync<KeeneticRequestException>(() => FirstRunSetupForm.CheckDeviceAndPoliciesAsync(
            client, "02:11:22:33:44:55", null, host => confirmed = host, CancellationToken.None));

        Assert.Equal(new KnownHostInfo("02:11:22:33:44:55", "Office-PC"), confirmed);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task CheckDeviceAndPoliciesAsync_CancelledLookupDoesNotConfirmTheDeviceOrLoadPolicies()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new StubHandler((_, _, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK,
                """{"host":[{"name":"Office-PC","mac":"02:11:22:33:44:55"}]}"""));
        });
        using var client = CreateTokenClient(handler);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FirstRunSetupForm.CheckDeviceAndPoliciesAsync(
            client, "02:11:22:33:44:55", null, _ => Assert.Fail("Unexpected registration."), cancellation.Token));

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task SetPolicyAsync_ReportsRouterErrorAndCodeInsideHttpSuccess()
    {
        const string error = """{"status":[{"status":"error","code":"6553609","message":"Command was rejected."}]}""";
        var handler = DeviceHandler(null, null, null,
            (_, _) => Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, error)));
        using var client = CreateTokenClient(handler);

        var exception = await Assert.ThrowsAsync<KeeneticRequestException>(() =>
            client.SetPolicyAsync("Policy0", "02:11:22:33:44:55"));

        Assert.Contains("Command was rejected.", exception.Message, StringComparison.Ordinal);
        Assert.Contains("6553609", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetPolicyAsync_SendsLocalAdapterAndPolicy()
    {
        var handler = DeviceHandler(null, null, null, async (request, ct) =>
        {
            Assert.Equal("/rci/ip/hotspot/host", request.RequestUri!.AbsolutePath);
            using var body = await ReadJsonAsync(request, ct);
            Assert.Equal("02:11:22:33:44:55", body.RootElement.GetProperty("mac").GetString());
            Assert.Equal("Policy1", body.RootElement.GetProperty("policy").GetString());
            Assert.True(body.RootElement.GetProperty("permit").GetBoolean());
            return CreateJsonResponse(HttpStatusCode.OK, """{"status":[{"status":"ok"}]}""");
        });
        using var client = CreateTokenClient(handler);

        await client.SetPolicyAsync("Policy1", "02-11-22-33-44-55");
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task LocalPolicyRequests_RejectInvalidMacBeforeContactingRouter()
    {
        var handler = DeviceHandler(null, null, null);
        using var client = CreateTokenClient(handler);
        const string invalid = "FF:FF:FF:FF:FF:FF";

        await Assert.ThrowsAsync<ArgumentException>(() => client.SetPolicyAsync("Policy1", invalid));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ClearPolicyAsync(invalid));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetCurrentPolicyAsync(invalid));
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData("<html>Login</html>")]
    [InlineData("""{"status":[""")]
    public async Task ClearPolicyAsync_RejectsInvalidSuccessResponse(string body)
    {
        using var client = CreateTokenClient(DeviceHandler(null, null, null,
            (_, _) => Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, body))));

        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.ClearPolicyAsync("02:11:22:33:44:55"));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, 2)]
    [InlineData(HttpStatusCode.MethodNotAllowed, 3)]
    public async Task GetPoliciesAsync_UsesLegacyEndpointsAndUnwrapsPolicyMap(
        HttpStatusCode legacyGet, int expectedRequests)
    {
        var handler = new StubHandler((request, index, _) =>
        {
            Assert.Equal(index == 2 ? HttpMethod.Post : HttpMethod.Get, request.Method);
            Assert.Equal(index == 0 ? "/rci/show/rc/ip/policy" : "/rci/ip/policy", request.RequestUri!.AbsolutePath);
            if (index == 0 || index == 1 && legacyGet != HttpStatusCode.OK)
            {
                return Task.FromResult(new HttpResponseMessage(index == 0 ? HttpStatusCode.NotFound : legacyGet));
            }

            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK,
                """{"policy":{"Policy0":{"description":"VPN"},"Policy1":{"description":"Direct"}}}"""));
        });
        using var client = CreateTokenClient(handler);

        var policies = await client.GetPoliciesAsync();

        Assert.Equal(expectedRequests, handler.RequestCount);
        Assert.Equal([("Policy1", "Direct"), ("Policy0", "VPN")], policies.Select(p => (p.Id, p.Name)));
    }

    [Theory]
    [InlineData("""{"status":"error","message":"Command was rejected."}""")]
    [InlineData("""{"policy":{"Policy0":"VPN"}}""")]
    public async Task GetPoliciesAsync_RejectsErrorsAndInvalidEntries(string body)
    {
        using var client = CreateTokenClient(new StubHandler((_, _, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, body))));

        await Assert.ThrowsAsync<KeeneticRequestException>(() => client.GetPoliciesAsync());
    }

    private static KeeneticClient CreateTokenClient(HttpMessageHandler handler)
    {
        return new KeeneticClient(
            new Uri("https://router.example/"),
            RouterAuthMode.AccessToken,
            string.Empty,
            string.Empty,
            "test-token",
            handler);
    }

    private static HttpResponseMessage CreateJsonResponse(HttpStatusCode statusCode, string json)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private static HttpResponseMessage CreateNdw4DataResponse(string json)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        response.Headers.TryAddWithoutValidation(
            "X-NDM-Data",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));
        return response;
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpRequestMessage request,
        CancellationToken ct)
    {
        Assert.NotNull(request.Content);
        var json = await request.Content.ReadAsStringAsync(ct);
        return JsonDocument.Parse(json);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<
            HttpRequestMessage,
            int,
            CancellationToken,
            Task<HttpResponseMessage>> _responseFactory;

        public StubHandler(Func<
            HttpRequestMessage,
            int,
            CancellationToken,
            Task<HttpResponseMessage>> responseFactory)
        {
            _responseFactory = responseFactory;
        }

        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return _responseFactory(request, RequestCount++, cancellationToken);
        }
    }
}
