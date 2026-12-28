using System.Drawing;

namespace RouterTray.Tests;

public sealed class FirstRunSetupFormTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void StepRail_ChecksOnlyTheCompletedStepAndFillsItsConnector(int step)
    {
        var start = new FirstRunSetupForm.StepRailFrame(step);
        var middle = new FirstRunSetupForm.StepRailFrame(step + .5f);
        var end = new FirstRunSetupForm.StepRailFrame(step + 1);

        Assert.Equal(1f, start.Number(step));
        Assert.Equal(0f, start.Connector(step));
        Assert.Equal(0f, start.Check(step));
        Assert.Equal(0f, middle.Number(step));
        Assert.InRange(middle.Check(step), .01f, .99f);
        Assert.InRange(middle.Connector(step), .01f, .99f);
        Assert.Equal(1f, end.Check(step));
        Assert.Equal(1f, end.Connector(step));
        Assert.Equal(1f, end.Badge(step + 1));
        Assert.Equal(1f, end.Number(step + 1));
        Assert.Equal(0f, end.Check(step + 1));
        Assert.Equal(step + 1, end.ActiveStep);
    }

    [Fact]
    public void StepRail_GoingBackRestoresTheNumberAndKeepsEarlierStepsComplete()
    {
        var previous = new FirstRunSetupForm.StepRailFrame(2);
        for (var tick = 1; tick <= 100; tick++)
        {
            var frame = new FirstRunSetupForm.StepRailFrame(2 - tick / 100f);
            Assert.Equal(1f, frame.Connector(0));
            Assert.Equal(1f, frame.Check(0));
            Assert.InRange(frame.Connector(1), 0f, previous.Connector(1));
            Assert.InRange(frame.Check(1), 0f, previous.Check(1));
            Assert.InRange(frame.Number(1), previous.Number(1), 1f);
            Assert.Equal(0f, frame.Number(1) * frame.Check(1));
            Assert.InRange(frame.Badge(2), 0f, previous.Badge(2));
            previous = frame;
        }

        Assert.Equal(0f, previous.Connector(1));
        Assert.Equal(0f, previous.Check(1));
        Assert.Equal(1f, previous.Number(1));
        Assert.Equal(0f, previous.Badge(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(105)]
    [InlineData(180)]
    [InlineData(255)]
    [InlineData(300)]
    public void StepTravel_ReversesAtThePaintedFrameAndOnlyRetracesTheElapsedPart(int elapsed)
    {
        const int duration = FirstRunSetupForm.StepTransitionFrame.Duration;
        var outward = new FirstRunSetupForm.StepTravel();
        var progress = elapsed / (double)duration;
        var back = outward.Reverse(progress);

        Assert.Equal(300, outward.Duration);
        Assert.Equal(elapsed, back.Duration);
        Assert.True(back.Reversed);
        Assert.Equal(outward.Phase(progress), back.Phase(0));
        Assert.Equal(0, back.Phase(1));
        for (int i = 0; i <= 10; i++)
        {
            var fraction = i / 10d;
            Assert.Equal(outward.Phase(progress * (1 - fraction)), back.Phase(fraction), 10);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(1, 0)]
    public void StepTravel_OnlyAllowsReturningToTheDepartingPageDuringASlide(int from, int to)
    {
        var travel = new FirstRunSetupForm.StepTravel();
        var reversed = travel.Reverse(.5);
        var resumed = reversed.Reverse(.5);
        var direction = to - from;

        Assert.True(travel.IsReturnTo(from, to, from));
        Assert.False(travel.IsReturnTo(from, to, to + direction));
        Assert.True(reversed.IsReturnTo(from, to, to));
        Assert.False(reversed.IsReturnTo(from, to, from - direction));
        Assert.True(resumed.IsReturnTo(from, to, from));
        Assert.False(resumed.IsReturnTo(from, to, to + direction));
    }

    [Fact]
    public void StepTravel_RepeatedReversalsPreserveThePageAndRailPositions()
    {
        var travel = new FirstRunSetupForm.StepTravel();
        double fromStep = 1, toStep = 2;
        foreach (var progress in new[] { .6, .5, .25, 0, .85, .2 })
        {
            var phase = travel.Phase(progress);
            var rail = double.Lerp(fromStep, toStep, progress);
            Assert.Equal(1 + phase, rail, 10);
            var reversed = travel.Reverse(progress);
            Assert.Equal(phase, reversed.Phase(0));
            Assert.NotEqual(travel.Reversed, reversed.Reversed);
            Assert.Equal(reversed.Reversed ? 0d : 1d, reversed.Phase(1));
            travel = reversed;
            fromStep = rail;
            toStep = travel.Reversed ? 1 : 2;
        }
    }

    [Theory]
    [InlineData(24)]
    [InlineData(54)]
    public void StepTransition_ReversesDirectionAndSettlesOnWholePixels(int distance)
    {
        var start = new FirstRunSetupForm.StepTransitionFrame(0, distance);
        var middle = new FirstRunSetupForm.StepTransitionFrame(90, distance);
        var back = new FirstRunSetupForm.StepTransitionFrame(90, -distance);
        var end = new FirstRunSetupForm.StepTransitionFrame(FirstRunSetupForm.StepTransitionFrame.Duration, distance);

        Assert.Equal(0, start.OutgoingX);
        Assert.Equal(1f, start.OutgoingOpacity);
        Assert.Equal(0f, start.IncomingOpacity);
        Assert.InRange(middle.OutgoingX, -distance, -1);
        Assert.InRange(middle.IncomingX, 1, distance);
        Assert.Equal(-middle.OutgoingX, back.OutgoingX);
        Assert.Equal(-middle.IncomingX, back.IncomingX);
        Assert.Equal(0, end.IncomingX);
        Assert.Equal(1f, end.IncomingOpacity);
        Assert.Equal(0f, end.OutgoingOpacity);
    }

    [Fact]
    public void StepTransition_FastResponseCannotReplaceAPaintedDestination()
    {
        const int duration = FirstRunSetupForm.StepTransitionFrame.Duration;
        var start = new FirstRunSetupForm.StepTransitionFrame(0, 24);
        Assert.Equal(FirstRunSetupForm.TransitionAction.RefreshDestination,
            start.Next(resultPending: true, destinationShown: false));
        foreach (var ms in new[] { 105, 145, 180, duration - 1 })
        {
            var frame = new FirstRunSetupForm.StepTransitionFrame(ms, 24);
            Assert.Equal(FirstRunSetupForm.TransitionAction.Continue,
                frame.Next(resultPending: true, destinationShown: true));
        }

        var end = new FirstRunSetupForm.StepTransitionFrame(duration, 24);
        Assert.Equal(0, end.IncomingX);
        Assert.Equal(1f, end.IncomingOpacity);
        Assert.Equal(FirstRunSetupForm.TransitionAction.AnimateResult,
            end.Next(resultPending: true, destinationShown: true));
        Assert.Equal(FirstRunSetupForm.TransitionAction.Finish,
            end.Next(resultPending: false, destinationShown: true));
    }

    [Theory]
    [InlineData(380)]
    [InlineData(500)]
    public void SignalPass_EndsTheCurrentSweepWithoutStartingAnotherDuringAPause(int duration)
    {
        const long start = 10000;
        var pass = new FirstRunSetupForm.SignalPass(start, duration);
        Assert.Equal(start + duration, pass.Finish(start - 10));
        Assert.Equal(start + duration, pass.Finish(start + 1));
        Assert.Equal(start + duration, pass.Finish(start + duration - 1));
        var quiet = start + duration + 35;
        Assert.True(pass.Progress(quiet) < 0);
        Assert.Equal(quiet, pass.Finish(quiet));
        var repeat = start + 2 * duration;
        Assert.InRange(pass.Progress(repeat), .01f, .99f);
        Assert.Equal(start + 3 * duration, pass.Finish(repeat));
        Assert.Equal(start + 5 * duration, pass.Finish(repeat + 2 * duration));
    }

    [Fact]
    public void StepTransition_FadesWithoutBlankFramesOrTwoProminentTitles()
    {
        var previous = new FirstRunSetupForm.StepTransitionFrame(0, 24);
        for (var ms = 1; ms <= FirstRunSetupForm.StepTransitionFrame.Duration + 50; ms++)
        {
            var frame = new FirstRunSetupForm.StepTransitionFrame(ms, 24);
            Assert.InRange(frame.OutgoingOpacity, 0f, previous.OutgoingOpacity);
            Assert.InRange(frame.IncomingOpacity, previous.IncomingOpacity, 1f);
            Assert.True(frame.OutgoingOpacity + frame.IncomingOpacity > 0.25f);
            Assert.True(Math.Min(frame.OutgoingOpacity, frame.IncomingOpacity) < 0.2f);
            Assert.True(frame.IncomingX <= previous.IncomingX);
            previous = frame;
        }
    }

    [Theory]
    [InlineData(1f, 180)]
    [InlineData(2.25f, 228)]
    public void TrayPreview_PressesTheIconBeforeSelectingTheLocalizedPolicy(float scale, int targetX)
    {
        var icon = new PointF(142 * scale, 215 * scale);
        var policy = new PointF(targetX * scale, 131 * scale);
        var click = new FirstRunSetupForm.TrayPreviewFrame(920);
        var open = new FirstRunSetupForm.TrayPreviewFrame(1250);
        var select = new FirstRunSetupForm.TrayPreviewFrame(2520);

        Assert.Equal(icon, click.CursorPosition(icon, policy, scale));
        Assert.Equal(1f, click.IconPress);
        Assert.Equal(0f, click.MenuOpacity);
        Assert.Equal(1f, open.MenuOpacity);
        Assert.False(open.WorkSelected);
        Assert.Equal(policy, select.CursorPosition(icon, policy, scale));
        Assert.Equal(1f, select.RowPress);
        Assert.False(select.WorkSelected);
        Assert.True(new FirstRunSetupForm.TrayPreviewFrame(2700).WorkSelected);
    }

    [Fact]
    public void TrayPreview_LeavesTheResultVisibleEvenIfTheFinalTickIsLate()
    {
        var frame = new FirstRunSetupForm.TrayPreviewFrame(FirstRunSetupForm.TrayPreviewFrame.Duration + 1500);

        Assert.Equal(3500, frame.NextTickDelay);
        Assert.Equal(1f, frame.MenuOpacity);
        Assert.True(frame.WorkSelected);
        Assert.Equal(0f, frame.CursorOpacity);
        Assert.Equal(0f, frame.RowHighlight);
        Assert.Equal(0f, frame.IconHover);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(100)]
    public void TrayPreview_HoldsForFiveSecondsThenReplaysWithoutTheInitialDelay(int cycle)
    {
        const int period = FirstRunSetupForm.TrayPreviewFrame.Duration + 5000;
        var replay = cycle * period;
        var settled = new FirstRunSetupForm.TrayPreviewFrame(replay - 5000);
        var waiting = new FirstRunSetupForm.TrayPreviewFrame(replay - 1);
        var closing = new FirstRunSetupForm.TrayPreviewFrame(replay + 90);
        var press = new FirstRunSetupForm.TrayPreviewFrame(replay + 920);
        var open = new FirstRunSetupForm.TrayPreviewFrame(replay + 1250);

        Assert.Equal(5000, settled.NextTickDelay);
        Assert.Equal(1, waiting.NextTickDelay);
        Assert.True(waiting.WorkSelected);
        Assert.Equal(1f, waiting.MenuOpacity);
        Assert.Equal(0f, waiting.CursorOpacity);
        Assert.True(closing.WorkSelected);
        Assert.InRange(closing.MenuOpacity, 0.01f, 0.99f);
        Assert.Equal(0f, closing.RowHighlight);
        Assert.Equal(1f, press.IconPress);
        Assert.Equal(0f, press.MenuOpacity);
        Assert.Equal(1f, open.MenuOpacity);
        Assert.False(open.WorkSelected);
        Assert.True(new FirstRunSetupForm.TrayPreviewFrame(replay + 2700).WorkSelected);
    }

    [Fact]
    public void CreateWelcomeStatus_DetectingDoesNotRevealThePreviousNetworkOnRetry()
    {
        var found = new RouterHttpsResult(Brand: RouterBrand.Keenetic);
        var initial = FirstRunSetupForm.CreateWelcomeStatus(null, null, detectingNetwork: true, searching: false);
        var retry = FirstRunSetupForm.CreateWelcomeStatus(WelcomeNetwork(), found, detectingNetwork: true, searching: false);

        Assert.Equal(initial, retry);
        Assert.Equal(FirstRunSetupForm.WelcomePhase.Detecting, retry.Phase);
        Assert.Equal(FirstRunSetupForm.WelcomeLink.Unknown, retry.Link);
        Assert.Equal(UiText.SetupWelcomeDetecting, retry.Connection);
        Assert.Equal(UiText.SetupStepRouter, retry.Router);
        Assert.Empty(retry.NetworkName);
        Assert.Empty(retry.Gateway);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void CreateWelcomeStatus_SearchingAndMissingKeepTheLinkButHideTheGateway(bool wifi, bool wired)
    {
        var network = WelcomeNetwork(wifi, wired);
        var pending = FirstRunSetupForm.CreateWelcomeStatus(network, null, detectingNetwork: false, searching: true);
        var missing = FirstRunSetupForm.CreateWelcomeStatus(network, new RouterHttpsResult(),
            detectingNetwork: false, searching: false);

        Assert.Equal(FirstRunSetupForm.WelcomePhase.Searching, pending.Phase);
        Assert.Equal(wifi ? FirstRunSetupForm.WelcomeLink.Wifi :
            wired ? FirstRunSetupForm.WelcomeLink.Ethernet : FirstRunSetupForm.WelcomeLink.Unknown, pending.Link);
        Assert.Equal(wifi ? UiText.SetupWelcomeWifi : wired ? "Ethernet" : UiText.SetupWelcomeConnection, pending.Connection);
        Assert.Equal(wifi ? "Home" : string.Empty, pending.NetworkName);
        Assert.Equal(UiText.SetupWelcomeSearching, pending.Router);
        Assert.Empty(pending.Gateway);
        Assert.Equal(pending with { Phase = FirstRunSetupForm.WelcomePhase.Missing, Router = UiText.SetupWelcomeMissing }, missing);
    }

    [Fact]
    public void CreateWelcomeStatus_NoGatewayNeverShowsSuccess()
    {
        var network = WelcomeNetwork() with { ActiveGateway = null };
        var found = new RouterHttpsResult(Brand: RouterBrand.Keenetic);
        var status = FirstRunSetupForm.CreateWelcomeStatus(network, found, detectingNetwork: false, searching: false);

        Assert.Equal(FirstRunSetupForm.WelcomePhase.Missing, status.Phase);
        Assert.Equal(UiText.SetupWelcomeMissing, status.Router);
        Assert.Empty(status.Gateway);
    }

    [Theory]
    [InlineData("  Home Wi-Fi  ", "Home Wi-Fi")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void CreateWelcomeStatus_WifiShowsTheModelAndNeverSubstitutesANetworkId(
        string? networkName, string expectedName)
    {
        var network = WelcomeNetwork() with { ActiveNetworkName = networkName };
        var found = new RouterHttpsResult(Brand: RouterBrand.Keenetic, ModelName: "Keenetic Giga");

        var status = FirstRunSetupForm.CreateWelcomeStatus(network, found, detectingNetwork: false, searching: false);

        Assert.Equal(FirstRunSetupForm.WelcomePhase.Found, status.Phase);
        Assert.Equal(FirstRunSetupForm.WelcomeLink.Wifi, status.Link);
        Assert.Equal(UiText.SetupWelcomeWifi, status.Connection);
        Assert.Equal(expectedName, status.NetworkName);
        Assert.Equal("Keenetic Giga", status.Router);
        Assert.Equal(network.ActiveGateway, status.Gateway);
    }

    [Fact]
    public void CreateWelcomeStatus_EthernetUsesBrandAndOmitsWindowsNetworkName()
    {
        var network = WelcomeNetwork(wireless: false, ethernet: true);
        var found = new RouterHttpsResult(Brand: RouterBrand.Netcraze);

        var status = FirstRunSetupForm.CreateWelcomeStatus(network, found, detectingNetwork: false, searching: false);

        Assert.Equal(FirstRunSetupForm.WelcomePhase.Found, status.Phase);
        Assert.Equal(FirstRunSetupForm.WelcomeLink.Ethernet, status.Link);
        Assert.Equal("Ethernet", status.Connection);
        Assert.Empty(status.NetworkName);
        Assert.Equal("Netcraze", status.Router);
    }

    [Fact]
    public void CreateWelcomeStatus_UnknownAdapterAndBrandUseNeutralLabels()
    {
        var network = WelcomeNetwork(wireless: false, ethernet: false);
        var found = new RouterHttpsResult(Endpoint: new Uri("https://router.example/"));

        var status = FirstRunSetupForm.CreateWelcomeStatus(network, found, detectingNetwork: false, searching: false);

        Assert.Equal(FirstRunSetupForm.WelcomePhase.Found, status.Phase);
        Assert.Equal(FirstRunSetupForm.WelcomeLink.Unknown, status.Link);
        Assert.Equal(UiText.SetupWelcomeConnection, status.Connection);
        Assert.Empty(status.NetworkName);
        Assert.Equal(UiText.SetupRouterFound, status.Router);
        Assert.Equal(network.ActiveGateway, status.Gateway);
    }

    private static InterfaceSnapshot WelcomeNetwork(bool wireless = true, bool ethernet = false)
    {
        var adapter = new NetworkInterfaceInfo(
            "active", "Adapter", "Adapter", "02:11:22:33:44:55", "192.168.10.1",
            Guid.NewGuid().ToString("D"), "Home", IsUp: true, IsActive: true, IsPreferred: false,
            IsWireless: wireless, IsEthernet: ethernet);
        return new InterfaceSnapshot([adapter], adapter.Id, adapter.MacAddress, adapter.Gateway,
            adapter.NetworkId, adapter.NetworkName);
    }

    [Fact]
    public void ResolveAddressEdit_ConfirmingTheSameGatewayKeepsAutomaticDiscovery()
    {
        var gateway = new Uri("http://192.168.10.1/");
        var result = FirstRunSetupForm.ResolveAddressEdit(" http://192.168.10.1:80 ", gateway);

        Assert.True(result.Valid);
        Assert.Null(result.Replacement);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://")]
    [InlineData("file:///C:/router")]
    [InlineData("https://username:password@router.example/")]
    [InlineData("https://router.example/?id=1")]
    public void ResolveAddressEdit_RejectsInvalidDraftWithoutReplacingTheRouter(string draft)
    {
        var result = FirstRunSetupForm.ResolveAddressEdit(draft, new Uri("https://router.example/"));

        Assert.False(result.Valid);
        Assert.Null(result.Replacement);
    }

    [Theory]
    [InlineData(null, "https://router.example:8443", "https://router.example:8443/")]
    [InlineData("https://router.example/", "http://router.example", "http://router.example/")]
    [InlineData("https://router.example/", "https://router.example/other", "https://router.example/other/")]
    public void ResolveAddressEdit_RequiresFreshCredentialsForAnotherRoute(
        string? previous, string draft, string expected)
    {
        var result = FirstRunSetupForm.ResolveAddressEdit(draft, RouterEndpoint.GetConfiguredUri(previous));

        Assert.True(result.Valid);
        Assert.Equal(expected, result.Replacement?.AbsoluteUri);
    }

    [Fact]
    public void CreateNewProfileDraft_PreservesSourceAndSelectsUniqueProfile()
    {
        var settings = new AppSettings();
        settings.Profiles[0].Name = "Home";
        settings.Profiles.Add(new RouterProfile
        {
            Name = UiText.SettingsNewProfileName(3)
        });
        settings.SelectedProfileId = settings.Profiles[0].Id;

        var (draft, newProfile) = FirstRunSetupForm.CreateNewProfileDraft(settings);

        Assert.Equal(2, settings.Profiles.Count);
        Assert.Equal(settings.Profiles[0].Id, settings.SelectedProfileId);
        Assert.Equal(RouterAuthMode.Password, settings.Profiles[0].AuthMode);
        Assert.Equal(RouterAuthMode.Password, draft.Profiles[0].AuthMode);
        Assert.Equal(RouterAuthMode.AccessToken, newProfile.AuthMode);
        Assert.Equal(3, draft.Profiles.Count);
        Assert.Same(newProfile, draft.Profiles[^1]);
        Assert.Equal(newProfile.Id, draft.SelectedProfileId);
        Assert.DoesNotContain(
            draft.Profiles.Take(draft.Profiles.Count - 1),
            profile => string.Equals(
                profile.Name,
                newProfile.Name,
                StringComparison.OrdinalIgnoreCase));
        Assert.True(Guid.TryParseExact(newProfile.Id, "D", out _));
    }

    [Fact]
    public void IsProfileNameDuplicate_IgnoresCurrentProfileAndMatchesTrimmedName()
    {
        var currentProfile = new RouterProfile { Name = "Home" };
        var otherProfile = new RouterProfile { Name = "Office" };
        var profiles = new[] { currentProfile, otherProfile };

        Assert.False(FirstRunSetupForm.IsProfileNameDuplicate(
            profiles,
            currentProfile,
            " home "));
        Assert.True(FirstRunSetupForm.IsProfileNameDuplicate(
            profiles,
            currentProfile,
            " office "));
        Assert.False(FirstRunSetupForm.IsProfileNameDuplicate(
            profiles,
            currentProfile,
            "Travel"));
    }

    [Fact]
    public void SuggestProfileName_UsesModelNameAndIgnoresCurrentProfile()
    {
        var current = new RouterProfile { Name = "Keenetic Giga" };
        var other = new RouterProfile { Name = "Office" };

        var name = FirstRunSetupForm.SuggestProfileName([current, other], current, "Keenetic Giga");

        Assert.Equal("Keenetic Giga", name);
    }

    [Theory]
    [InlineData("Office", "Keenetic Giga (2)")]
    [InlineData("  KEENETIC Giga (2) ", "Keenetic Giga (3)")]
    [InlineData("Keenetic Giga (3)", "Keenetic Giga (2)")]
    public void SuggestProfileName_UsesFirstFreeNumberWithoutRenamingProfiles(string otherName, string expected)
    {
        var current = new RouterProfile { Name = "Router 2" };
        var profiles = new[]
        {
            current,
            new RouterProfile { Name = " keenetic GIGA " },
            new RouterProfile { Name = otherName }
        };
        var originalNames = profiles.Select(profile => profile.Name).ToArray();

        var name = FirstRunSetupForm.SuggestProfileName(profiles, current, "Keenetic Giga");

        Assert.Equal(expected, name);
        Assert.Equal(originalNames, profiles.Select(profile => profile.Name));
    }

    [Fact]
    public void ResolveNetworkLookupUri_UsesDiscoveryOnlyForAutomaticTokenLogin()
    {
        var discovered = new Uri("https://router.netcraze.link:8443/");
        const string manual = "http://manual.example";

        Assert.Equal(discovered, FirstRunSetupForm.ResolveNetworkLookupUri(true, manual, discovered));
        Assert.Equal("http://manual.example/", FirstRunSetupForm.ResolveNetworkLookupUri(false, manual, discovered)?.AbsoluteUri);
        Assert.Null(FirstRunSetupForm.ResolveNetworkLookupUri(true, discovered.AbsoluteUri, null));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ResolveTokenEntryState_ManualAddressIgnoresDiscovery(bool searching, bool canConfigure)
    {
        FirstRunSetupForm.TokenEntryState Resolve(Uri? endpoint) =>
            FirstRunSetupForm.ResolveTokenEntryState(false, endpoint, searching, canConfigure);

        Assert.Equal(FirstRunSetupForm.TokenEntryState.Ready, Resolve(new Uri("https://router.example:8443/")));
        Assert.Equal(FirstRunSetupForm.TokenEntryState.ManualHttpsRequired, Resolve(new Uri("http://router.example/")));
        Assert.Equal(FirstRunSetupForm.TokenEntryState.ManualHttpsRequired, Resolve(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveTokenEntryState_AutomaticAddressWaitsForCurrentSearchBeforeUsingHttps(bool canConfigure)
    {
        var endpoint = new Uri("https://router.example/");

        Assert.Equal(FirstRunSetupForm.TokenEntryState.Searching, FirstRunSetupForm.ResolveTokenEntryState(
            automaticAddress: true, endpoint, searching: true, canConfigure));
        Assert.Equal(FirstRunSetupForm.TokenEntryState.Ready, FirstRunSetupForm.ResolveTokenEntryState(
            automaticAddress: true, endpoint, searching: false, canConfigure));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://router.example/")]
    public void ResolveTokenEntryState_AutomaticAddressOffersSetupOnlyWhenAvailable(string? address)
    {
        var endpoint = address is null ? null : new Uri(address);

        Assert.Equal(FirstRunSetupForm.TokenEntryState.Searching, FirstRunSetupForm.ResolveTokenEntryState(
            automaticAddress: true, endpoint, searching: true, canConfigure: true));
        Assert.Equal(FirstRunSetupForm.TokenEntryState.ConfigureDomain, FirstRunSetupForm.ResolveTokenEntryState(
            automaticAddress: true, endpoint, searching: false, canConfigure: true));
        Assert.Equal(FirstRunSetupForm.TokenEntryState.Retry, FirstRunSetupForm.ResolveTokenEntryState(
            automaticAddress: true, endpoint, searching: false, canConfigure: false));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ResolveDeviceStepState_RegisteredDeviceNeedsAcknowledgementOnlyForTemporaryMac(
        bool temporaryMac, bool acknowledged, bool canContinue)
    {
        var state = FirstRunSetupForm.ResolveDeviceStepState(
            busy: false, currentCheck: true, registered: true, hasMac: true, temporaryMac, acknowledged);

        Assert.True(state.IsRegistered);
        Assert.False(state.CanRegister);
        Assert.Equal(temporaryMac, state.ShowMacWarning);
        Assert.Equal(canContinue, state.CanContinue);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ResolveDeviceStepState_UnknownDeviceCanRegisterBeforeAcknowledgingMac(
        bool temporaryMac, bool acknowledged)
    {
        var state = FirstRunSetupForm.ResolveDeviceStepState(
            busy: false, currentCheck: true, registered: false, hasMac: true, temporaryMac, acknowledged);

        Assert.False(state.IsRegistered);
        Assert.True(state.CanRegister);
        Assert.Equal(temporaryMac, state.ShowMacWarning);
        Assert.False(state.CanContinue);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    public void ResolveDeviceStepState_StaleCheckOrMissingMacBlocksBothActions(
        bool currentCheck, bool hasMac, bool registered)
    {
        var state = FirstRunSetupForm.ResolveDeviceStepState(
            busy: false, currentCheck, registered, hasMac, temporaryMac: true, acknowledged: true);

        Assert.False(state.IsRegistered);
        Assert.False(state.CanRegister);
        Assert.Equal(hasMac, state.ShowMacWarning);
        Assert.False(state.CanContinue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveDeviceStepState_BusyBlocksBothActionsWithoutLosingRegistration(bool registered)
    {
        var state = FirstRunSetupForm.ResolveDeviceStepState(
            busy: true, currentCheck: true, registered, hasMac: true, temporaryMac: true, acknowledged: true);

        Assert.Equal(registered, state.IsRegistered);
        Assert.False(state.CanRegister);
        Assert.True(state.ShowMacWarning);
        Assert.False(state.CanContinue);
    }

    [Fact]
    public void DeviceRegistration_KeepsTheEditorLockedUntilTheHostIsConfirmed()
    {
        var ready = FirstRunSetupForm.ResolveDeviceStepState(
            busy: false, currentCheck: true, registered: false, hasMac: true, temporaryMac: false, acknowledged: false);
        var waiting = FirstRunSetupForm.ResolveDeviceStepState(
            busy: true, currentCheck: false, registered: false, hasMac: true, temporaryMac: false, acknowledged: false);
        var confirmed = FirstRunSetupForm.ResolveDeviceStepState(
            busy: true, currentCheck: true, registered: true, hasMac: true, temporaryMac: false, acknowledged: false);

        Assert.True(ready.ShowRegistration(registering: false));
        Assert.True(ready.CanRegister);
        Assert.False(waiting.ShowRegistration(registering: false));
        Assert.True(waiting.ShowRegistration(registering: true));
        Assert.False(waiting.CanRegister);
        Assert.False(waiting.CanContinue);
        Assert.False(confirmed.ShowRegistration(registering: true));
        Assert.True(confirmed.IsRegistered);
        Assert.False(confirmed.CanContinue);
    }

    [Fact]
    public void ReviewPolicies_ReportsTheCountOrOffersToCreatePolicies()
    {
        var connected = FirstRunSetupForm.ReviewPolicies(3);
        Assert.Equal(FirstRunSetupForm.TestStatus.Success, connected.Status);
        Assert.Equal(UiText.SetupReviewConnected, connected.Title);
        Assert.Equal(UiText.SetupReviewPolicies(3), connected.Description);

        var empty = FirstRunSetupForm.ReviewPolicies(0);
        Assert.Equal(FirstRunSetupForm.TestStatus.Warning, empty.Status);
        Assert.Equal(UiText.SetupReviewNoPolicies, empty.Title);
        Assert.Equal(UiText.SetupReviewCreatePolicies, empty.Description);
    }

    [Fact]
    public void ReviewFailure_TimeoutNamesTheNetworkOnlyWhenKnown()
    {
        var timeout = new TaskCanceledException();
        var result = FirstRunSetupForm.ReviewFailure(timeout, "Home Wi-Fi");

        Assert.Equal(FirstRunSetupForm.TestStatus.Error, result.Status);
        Assert.Equal(UiText.SetupReviewTimeout, result.Title);
        Assert.Equal(UiText.SetupReviewCheckNetwork("Home Wi-Fi"), result.Description);
        Assert.Equal(UiText.SetupConnectionTimeout, FirstRunSetupForm.ReviewFailure(timeout, null).Description);
    }

    [Fact]
    public void ReviewFailure_ShowsSpecificGuidanceWithoutExposingExceptionMessages()
    {
        var auth = new KeeneticAuthException("sensitive response");
        AssertFailure(auth, UiText.SetupConnectionAuthFailed(auth));
        AssertFailure(KeeneticAuthException.TokenHttpsRequired(), UiText.TokenHttpsRequiredMessage);
        AssertFailure(new HttpRequestException("sensitive response"), UiText.SetupConnectionUnreachable);
        AssertFailure(new KeeneticRequestException("sensitive response"), UiText.SetupConnectionApiFailed);
        AssertFailure(new Exception("sensitive response"), UiText.UnexpectedErrorMessage);

        static void AssertFailure(Exception exception, string expectedDescription)
        {
            var result = FirstRunSetupForm.ReviewFailure(exception, "Home Wi-Fi");

            Assert.Equal(FirstRunSetupForm.TestStatus.Error, result.Status);
            Assert.Equal(UiText.SetupReviewError, result.Title);
            Assert.Equal(expectedDescription, result.Description);
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void CreateReviewSummary_UsesGatewayAndActiveBindingWithoutRevealingPassword(
        bool automatic, bool bound, bool expectedAutoSelect)
    {
        var id = Guid.NewGuid().ToString("D");
        var profile = new RouterProfile
        {
            Login = "example-admin",
            Password = "private-password",
            Networks = [new RouterNetworkBinding { NetworkId = bound ? id : Guid.NewGuid().ToString("D") }]
        };
        const string mac = "02:11:22:33:44:55";
        var snapshot = new InterfaceSnapshot([], "wifi", mac, "192.168.10.1", id, "Home Wi-Fi");

        var summary = FirstRunSetupForm.CreateReviewSummary(profile, snapshot, automatic);

        Assert.Equal("http://192.168.10.1/", summary.Address);
        Assert.Contains(UiText.SettingsAuthModePassword, summary.Authentication);
        Assert.Contains(profile.Login, summary.Authentication);
        Assert.DoesNotContain(profile.Password, summary.Authentication);
        Assert.Equal(expectedAutoSelect ? UiText.SetupReviewNetwork("Home Wi-Fi") : UiText.SetupNetworkNotBound,
            summary.Network);
    }

    [Fact]
    public void CreateReviewSummary_UsesConfiguredEndpointAndHidesTokenAndPreviousLogin()
    {
        var profile = new RouterProfile
        {
            RouterUrl = "https://router.example:8443/",
            AuthMode = RouterAuthMode.AccessToken,
            Login = "previous-login",
            AccessToken = "private-token"
        };
        const string mac = "02:11:22:33:44:55";
        var snapshot = new InterfaceSnapshot([], "lan", mac, "192.168.10.1", null, null);

        var summary = FirstRunSetupForm.CreateReviewSummary(profile, snapshot, true);

        Assert.Equal(profile.RouterUrl, summary.Address);
        Assert.Equal(UiText.SettingsAuthModeAccessToken, summary.Authentication);
        Assert.Equal(UiText.SetupNetworkNotBound, summary.Network);
    }

    [Fact]
    public void IsSameRouterNetwork_DisallowsReusingAnAddressAfterANetworkChange()
    {
        var original = new InterfaceSnapshot([], "wifi", null, "192.168.1.1", "home", "Home");
        Assert.True(FirstRunSetupForm.IsSameRouterNetwork(original, original with { ActiveNetworkName = "New name" }));
        Assert.False(FirstRunSetupForm.IsSameRouterNetwork(original, original with { ActiveNetworkId = "office" }));
        Assert.False(FirstRunSetupForm.IsSameRouterNetwork(original, original with { ActiveInterfaceId = "lan" }));
        Assert.False(FirstRunSetupForm.IsSameRouterNetwork(original, original with { ActiveGateway = "192.168.2.1" }));
        Assert.False(FirstRunSetupForm.IsSameRouterNetwork(original, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstRun_SwitchingNetworksDuringReviewOnlySavesTheFinalChoice(bool bindOffice)
    {
        var settings = new AppSettings();
        var profile = settings.SelectedProfile!;
        var draft = new FirstRunSetupForm.NetworkBindingDraft(profile, isAddingProfile: false);
        var home = new InterfaceSnapshot([], "wifi", null, "192.168.1.1", Guid.NewGuid().ToString("D"), "Home");
        var office = home with { ActiveNetworkId = Guid.NewGuid().ToString("D"), ActiveNetworkName = "Office" };

        draft.Apply(home, bind: true);
        settings.NormalizeAndValidate();
        Assert.True(profile.IsBoundTo(home.ActiveNetworkId));
        Assert.False(draft.HasSavedBindings);

        // The gateway and adapter are unchanged, but Finish detected another Wi-Fi network.
        draft.Apply(office, bindOffice);
        settings.NormalizeAndValidate();
        draft.Apply(office, bindOffice);
        settings.NormalizeAndValidate();

        Assert.False(profile.IsBoundTo(home.ActiveNetworkId));
        Assert.Equal(bindOffice, profile.IsBoundTo(office.ActiveNetworkId));
        if (bindOffice)
        {
            Assert.Equal("Office", Assert.Single(profile.Networks).NetworkName);
            Assert.Null(RouterProfileSelector.Resolve(settings, home).Profile);
            Assert.Same(profile, RouterProfileSelector.Resolve(settings, office).Profile);
        }
        else
        {
            Assert.Empty(profile.Networks);
        }
    }

    [Fact]
    public void FirstRun_LosingNetworkIdentityDiscardsOnlyTheTemporaryBinding()
    {
        var saved = new RouterNetworkBinding { NetworkId = Guid.NewGuid().ToString("D"), NetworkName = "Saved" };
        var profile = new RouterProfile { Networks = [saved] };
        var draft = new FirstRunSetupForm.NetworkBindingDraft(profile, isAddingProfile: false);
        var current = new InterfaceSnapshot([], "wifi", null, "192.168.1.1", Guid.NewGuid().ToString("D"), "Other");

        draft.Apply(current, bind: true);
        Assert.True(profile.IsBoundTo(current.ActiveNetworkId));
        draft.Apply(current with { ActiveNetworkId = null }, bind: false);

        Assert.Equal(saved.NetworkId, Assert.Single(profile.Networks).NetworkId);
        draft.Apply(current with { ActiveNetworkId = saved.NetworkId }, bind: false);
        Assert.Empty(profile.Networks);
    }

    [Fact]
    public void NewProfile_QuickEntryBindingDoesNotFollowAnotherNetworkIntoTheWizard()
    {
        var home = new RouterNetworkBinding { NetworkId = Guid.NewGuid().ToString("D"), NetworkName = "Home" };
        var quickEntry = new RouterProfile { Name = "New", Networks = [home] };
        var (_, profile) = FirstRunSetupForm.CreateNewProfileDraft(new AppSettings(), quickEntry);
        var draft = new FirstRunSetupForm.NetworkBindingDraft(profile, isAddingProfile: true);
        var office = new InterfaceSnapshot([], "wifi", null, "192.168.1.1", Guid.NewGuid().ToString("D"), "Office");

        Assert.True(profile.IsBoundTo(home.NetworkId));
        draft.Apply(office, bind: true);

        Assert.Equal(office.ActiveNetworkId, Assert.Single(profile.Networks).NetworkId);
        Assert.Equal(home.NetworkId, Assert.Single(quickEntry.Networks).NetworkId);
    }

    [Theory]
    [InlineData(false, false, true, false, false, false)]
    [InlineData(true, false, true, true, true, true)]
    public void ResolveNetworkBindingChoice_PreservesRememberedChoice(
        bool rememberedChoice,
        bool isAlreadyBound,
        bool profileHasNoBindings,
        bool isAddingProfile,
        bool isBoundToAnotherProfile,
        bool expected)
    {
        var actual = FirstRunSetupForm.ResolveNetworkBindingChoice(
            rememberedChoice,
            isAlreadyBound,
            profileHasNoBindings,
            isAddingProfile,
            isBoundToAnotherProfile);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, true, true, true)]
    public void ResolveNetworkBindingChoice_ComputesDefaultForUnseenNetwork(
        bool isAlreadyBound,
        bool profileHasNoBindings,
        bool isAddingProfile,
        bool isBoundToAnotherProfile,
        bool expected)
    {
        var actual = FirstRunSetupForm.ResolveNetworkBindingChoice(
            rememberedChoice: null,
            isAlreadyBound,
            profileHasNoBindings,
            isAddingProfile,
            isBoundToAnotherProfile);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void PendingNetworkBindingMove_RestoresBindingAfterActiveNetworkChanges()
    {
        var sourceProfile = new RouterProfile { Name = "Home" };
        var newProfile = new RouterProfile { Name = "Travel" };
        var displacedBinding = new RouterNetworkBinding
        {
            NetworkId = Guid.NewGuid().ToString("D"),
            NetworkName = "Home Wi-Fi"
        };
        var settings = new AppSettings
        {
            Profiles = new List<RouterProfile> { sourceProfile, newProfile },
            SelectedProfileId = newProfile.Id
        };
        var pendingMove = new PendingNetworkBindingMove(
            sourceProfile.Id,
            displacedBinding);
        newProfile.Networks.Add(displacedBinding.Clone());

        var unchanged = pendingMove.TryRestoreAfterNetworkChange(
            settings,
            newProfile,
            displacedBinding.NetworkId);

        Assert.False(unchanged);
        Assert.Empty(sourceProfile.Networks);
        Assert.True(newProfile.IsBoundTo(displacedBinding.NetworkId));

        var restored = pendingMove.TryRestoreAfterNetworkChange(
            settings,
            newProfile,
            Guid.NewGuid().ToString("D"));

        Assert.True(restored);
        var restoredBinding = Assert.Single(sourceProfile.Networks);
        Assert.Equal(displacedBinding.NetworkId, restoredBinding.NetworkId);
        Assert.Equal(displacedBinding.NetworkName, restoredBinding.NetworkName);
        Assert.False(newProfile.IsBoundTo(displacedBinding.NetworkId));
    }
}
