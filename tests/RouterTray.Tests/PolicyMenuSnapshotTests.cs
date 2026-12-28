namespace RouterTray.Tests;

public sealed class PolicyMenuSnapshotTests
{
    [Fact]
    public void FromRouter_PrefersAnIdMatchOverANameMatch()
    {
        var snapshot = PolicyMenuSnapshot.FromRouter(
            new[]
            {
                new PolicyInfo("Policy0", "Policy1"),
                new PolicyInfo("Policy1", "Direct")
            },
            " policy1 ");

        Assert.False(snapshot.IsDefaultSelected);
        Assert.False(snapshot.Policies[0].IsSelected);
        Assert.True(snapshot.Policies[1].IsSelected);
    }

    [Fact]
    public void FromRouter_MarksDefaultWithoutSelectingAListedPolicy()
    {
        var snapshot = PolicyMenuSnapshot.FromRouter(
            [new PolicyInfo("Policy0", "Default")],
            " DEFAULT ");

        Assert.True(snapshot.IsDefaultSelected);
        Assert.False(snapshot.Policies[0].IsSelected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("VPN")]
    public void FromRouter_UnknownOrAmbiguousSelectionDoesNotGuessAPolicy(string? current)
    {
        var snapshot = PolicyMenuSnapshot.FromRouter(
            [new PolicyInfo("Policy0", "VPN"), new PolicyInfo("Policy1", "vpn")], current);

        Assert.False(snapshot.IsDefaultSelected);
        Assert.DoesNotContain(snapshot.Policies, policy => policy.IsSelected);
    }

    [Fact]
    public void DisambiguatedLabelsAreNeverUsedForRouterLookup()
    {
        var snapshot = PolicyMenuSnapshot.FromRouter(
            [new("P1", "VPN"), new("P2", " vpn "), new("P3", ""), new("P4", "Direct")], "[P1] VPN");

        Assert.Equal(new[] { "[P1] VPN", "[P2] vpn", "P3", "Direct" },
            snapshot.Policies.Select(policy => policy.DisplayName));
        Assert.DoesNotContain(snapshot.Policies, policy => policy.IsSelected);
        Assert.Null(snapshot.FindPolicy("VPN"));
        Assert.Equal("P4", snapshot.FindPolicy("direct")?.Id);
    }

    [Fact]
    public void DisambiguationReservesNamesThatAlreadyContainAnId()
    {
        var snapshot = PolicyMenuSnapshot.FromRouter(
            [new("P1", "VPN"), new("P2", "VPN"), new("P3", "[P1] VPN")], "[P1] VPN");

        Assert.Equal(new[] { "[P1] VPN", "[P2] VPN", "[P3] [P1] VPN" },
            snapshot.Policies.Select(policy => policy.DisplayName));
        Assert.Equal("P3", Assert.Single(snapshot.Policies, policy => policy.IsSelected).Id);
    }

    [Fact]
    public void ContentEquals_ComparesValuesInsteadOfPolicyInstances()
    {
        var first = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "VPN") },
            "Policy0");
        var equivalent = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "VPN") },
            "VPN");
        var changed = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "VPN") },
            "default");

        Assert.True(first.ContentEquals(equivalent));
        Assert.False(first.ContentEquals(changed));
    }

    [Fact]
    public void WithPolicySelected_UpdatesOnlyTheSelection()
    {
        var snapshot = PolicyMenuSnapshot.FromRouter(
            new[]
            {
                new PolicyInfo("Policy0", "VPN"),
                new PolicyInfo("Policy1", "Direct")
            },
            "default");

        var updated = snapshot.WithPolicySelected("policy0");

        Assert.False(updated.IsDefaultSelected);
        Assert.True(updated.Policies[0].IsSelected);
        Assert.False(updated.Policies[1].IsSelected);
        Assert.True(snapshot.HasSameStructure(updated));
        Assert.False(snapshot.ContentEquals(updated));
    }

    [Fact]
    public void HasSameStructure_DetectsAVisiblePolicyNameChange()
    {
        var first = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "VPN") },
            "Policy0");
        var renamed = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "Work VPN") },
            "Policy0");

        Assert.False(first.HasSameStructure(renamed));
    }

    [Fact]
    public void PolicyChoices_PreserveIdsAndLiteralNamesThroughSelectionChanges()
    {
        var settings = new AppSettings { Profiles = [new() { Name = "Home" }] };
        var loaded = PolicyMenuSnapshot.FromRouter(
            [new PolicyInfo("Policy0", "VPN & Work"), new PolicyInfo("Policy1", "Direct")], "Policy0");
        var state = new TrayMenuState(settings, settings.Profiles[0].Id, null, false, loaded);
        var rows = state.Choices(TrayCommand.Policies).ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal(TrayCommand.DefaultPolicy, rows[0].Command);
        Assert.Equal("VPN & Work", Assert.Single(rows, row => row.Selected).Text);

        state = state with { Policies = loaded.WithPolicySelected("Policy1") };
        var selected = Assert.Single(state.Choices(TrayCommand.Policies), row => row.Selected);
        Assert.Equal(TrayCommand.Policy, selected.Command);
        Assert.Equal("Policy1", selected.Id);
        Assert.Equal("Direct", selected.Text);
    }

    [Fact]
    public void PolicyChoices_KeepDefaultActionAndDisableStatusRows()
    {
        var settings = new AppSettings { Profiles = [new() { Name = "Home" }] };
        foreach (var (snapshot, message) in new[]
        {
            (PolicyMenuSnapshot.Loading, UiText.Loading),
            (PolicyMenuSnapshot.Failed, UiText.PoliciesLoadFailedMenu),
            (PolicyMenuSnapshot.FromRouter([], "default"), UiText.PoliciesNone)
        })
        {
            var state = new TrayMenuState(settings, settings.Profiles[0].Id, null, false, snapshot);
            var rows = state.Choices(TrayCommand.Policies).ToArray();
            Assert.Equal(2, rows.Length);
            Assert.Equal(new TrayItem(TrayCommand.DefaultPolicy, UiText.PolicyDefaultDisplay,
                Selected: snapshot.IsDefaultSelected), rows[0]);
            Assert.Equal(new TrayItem(TrayCommand.None, message, Enabled: false), rows[1]);
        }
    }

    [Fact]
    public void WithSelectionFrom_PreservesASelectionWhenTheProbeIsUnknown()
    {
        var cached = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "VPN") },
            "Policy0");
        var refreshedWithoutSelection = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "Renamed VPN") },
            currentPolicy: null);

        var merged = refreshedWithoutSelection.WithSelectionFrom(cached);

        Assert.False(merged.IsDefaultSelected);
        Assert.True(merged.Policies[0].IsSelected);
        Assert.Equal("Renamed VPN", merged.Policies[0].DisplayName);
    }

    [Fact]
    public void ProfileCache_RestoresTheLastLoadedSnapshotWhenProfileReturns()
    {
        var cache = new ProfilePolicyCache();
        var home = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "Home VPN") },
            "Policy0");
        var work = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy1", "Work VPN") },
            "default");

        Assert.True(cache.Activate("home"));
        Assert.True(cache.Update(home));
        Assert.True(cache.Activate("work"));
        Assert.Same(PolicyMenuSnapshot.Loading, cache.Current);
        Assert.True(cache.Update(work));

        Assert.True(cache.Activate("HOME"));
        Assert.Same(home, cache.Current);
    }

    [Fact]
    public void ProfileCache_DoesNotReplaceLoadedValuesWithAnErrorState()
    {
        var cache = new ProfilePolicyCache();
        var loaded = PolicyMenuSnapshot.FromRouter(
            new[] { new PolicyInfo("Policy0", "VPN") },
            "Policy0");

        cache.Activate("home");
        cache.Update(loaded);
        cache.Update(PolicyMenuSnapshot.Failed);
        cache.Activate("work");
        cache.Activate("home");

        Assert.Same(loaded, cache.Current);
    }
}
