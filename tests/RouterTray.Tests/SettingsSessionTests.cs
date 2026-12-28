namespace RouterTray.Tests;

public sealed class SettingsSessionTests
{
    private static RouterNetworkBinding Current() => new()
    {
        NetworkId = "aa58ba23-4c18-44c2-a9dd-8c171c526e89",
        NetworkName = "Home Wi-Fi"
    };

    private static AppSettings Sample()
    {
        var home = new RouterProfile
        {
            Name = "Home",
            Login = "user",
            Password = "test",
            Networks = [Current()]
        };
        var office = new RouterProfile
        {
            Name = "Office",
            AuthMode = RouterAuthMode.AccessToken,
            AccessToken = "example",
            RouterUrl = "https://office.example/"
        };
        return new AppSettings
        {
            Profiles = [home, office],
            AutomaticProfileSelection = false,
            SelectedProfileId = office.Id
        };
    }

    [Fact]
    public void EditingNetworkMatchDoesNotModifyInputOrChangeManualSelection()
    {
        var original = Sample();
        var network = Current();
        var session = new SettingsSession(original, network);

        Assert.Equal("Home", session.Editing.Name);
        network.NetworkName = "Changed";
        Assert.Equal("Home Wi-Fi", session.CurrentNetwork!.NetworkName);
        session.Editing.Name = "Edited";
        session.Unbind(Current());
        session.Settings.AutoStart = false;
        session.Select(session.Settings.Profiles[1]);
        session.Select(session.Settings.Profiles[0]);

        Assert.Equal("Edited", session.Editing.Name);
        Assert.Empty(session.Editing.Networks);
        Assert.Equal("Office", session.Settings.SelectedProfile!.Name);
        Assert.Equal("Home", original.Profiles[0].Name);
        Assert.Single(original.Profiles[0].Networks);
        Assert.True(original.AutoStart);
    }

    [Fact]
    public void NoCurrentNetworkOpensSelectedProfileAndBindingIsANoOp()
    {
        var session = new SettingsSession(Sample(), null);
        Assert.Same(session.Settings.SelectedProfile, session.Editing);
        Assert.Null(session.OtherNetworkOwner);
        session.BindCurrent();
        Assert.Empty(session.Editing.Networks);
    }

    [Fact]
    public void CancellingDraftRestoresPreviousEditorAndKeepsUnrelatedChanges()
    {
        var session = new SettingsSession(Sample(), Current());
        var previous = session.Editing;
        previous.Name = UiText.SettingsNewProfileName(3);
        session.Settings.AutoStart = false;
        session.StartDraft();
        var draft = session.Editing;
        Assert.True(session.IsDraft);
        Assert.Equal(RouterAuthMode.AccessToken, draft.AuthMode);
        Assert.Equal(UiText.SettingsNewProfileName(4), draft.Name);
        Assert.DoesNotContain(draft, session.Settings.Profiles);
        Assert.Same(previous, session.OtherNetworkOwner);
        Assert.False(session.RemoveEditing());
        session.BindCurrent();
        session.StartDraft();
        Assert.Same(draft, session.Editing);
        Assert.Single(draft.Networks);
        Assert.Single(previous.Networks);
        session.CancelDraft();

        Assert.False(session.IsDraft);
        Assert.Same(previous, session.Editing);
        Assert.Equal(UiText.SettingsNewProfileName(3), previous.Name);
        Assert.Same(previous, session.Settings.FindProfileForNetwork(Current().NetworkId));
        Assert.False(session.Settings.AutoStart);
        Assert.Equal(2, session.Settings.Profiles.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AcceptingQuickDraftOnlyTransfersNetworkWhenRequested(bool automatic, bool bind)
    {
        var settings = Sample();
        settings.AutomaticProfileSelection = automatic;
        var session = new SettingsSession(settings, Current());
        var home = session.Editing;
        session.StartDraft();
        var draft = session.Editing;
        draft.Name = "Remote";
        draft.AccessToken = "demo";
        draft.RouterUrl = "https://remote.example/";
        session.BindCurrent();
        if (!bind)
        {
            session.Unbind(Current());
        }

        Assert.Null(session.Validate());
        session.AcceptDraft();
        session.AcceptDraft();
        session.Settings.NormalizeAndValidate();

        Assert.False(session.IsDraft);
        Assert.Equal(3, session.Settings.Profiles.Count);
        Assert.Same(draft, session.Settings.Profiles.Last());
        Assert.Same(bind ? draft : home, session.Settings.FindProfileForNetwork(Current().NetworkId));
        Assert.Equal(settings.SelectedProfileId, session.Settings.SelectedProfileId);
        Assert.Equal(automatic, session.Settings.AutomaticProfileSelection);
        Assert.Equal(2, settings.Profiles.Count);
        Assert.Single(settings.Profiles[0].Networks);
    }

    [Fact]
    public void InvalidDraftStaysEditableAndCannotTakeAnotherProfilesNetwork()
    {
        var session = new SettingsSession(Sample(), Current());
        var home = session.Editing;
        session.StartDraft();
        session.BindCurrent();
        session.Editing.Name = "  hOMe ";
        var issue = Assert.IsType<SettingsIssue>(session.Validate());
        Assert.Same(session.Editing, issue.Profile);
        Assert.Equal(nameof(RouterProfile.Name), issue.Field);
        Assert.Equal(UiText.SettingsProfileDuplicateNameMessage, issue.Message);
        Assert.Throws<InvalidOperationException>(session.AcceptDraft);
        Assert.True(session.IsDraft);
        Assert.Equal(2, session.Settings.Profiles.Count);
        Assert.Same(home, session.Settings.FindProfileForNetwork(Current().NetworkId));
    }

    [Fact]
    public void ExistingBindingTransfersOnceAndKeepsOtherNetworks()
    {
        var network = Current();
        network.NetworkId = Guid.Parse(network.NetworkId).ToString("N").ToUpperInvariant();
        network.NetworkName = "Renamed";
        var session = new SettingsSession(Sample(), network);
        var home = session.Editing;
        var wired = new RouterNetworkBinding { NetworkId = Guid.NewGuid().ToString(), NetworkName = "LAN" };
        home.Networks.Add(wired);
        session.Select(session.Settings.Profiles[1]);
        Assert.Same(home, session.OtherNetworkOwner);
        session.BindCurrent();
        session.BindCurrent();
        Assert.Null(session.OtherNetworkOwner);
        Assert.Equal("Renamed", Assert.Single(session.Editing.Networks).NetworkName);
        Assert.Same(wired, Assert.Single(home.Networks));
        session.Settings.NormalizeAndValidate();
        session.Unbind(network);
        Assert.Empty(session.Editing.Networks);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RemovingProfilePreservesOrReplacesSelectionAndGuardsLastProfile(int index)
    {
        var session = new SettingsSession(Sample(), Current());
        var remaining = session.Settings.Profiles[1 - index];
        session.Select(session.Settings.Profiles[index]);
        Assert.True(session.RemoveEditing());
        Assert.Same(remaining, session.Editing);
        Assert.Equal(remaining.Id, session.Settings.SelectedProfileId);
        Assert.False(session.RemoveEditing());
        Assert.Single(session.Settings.Profiles);
    }

    [Fact]
    public void WizardUsesAnIsolatedCopyOfQuickEntryUntilAccepted()
    {
        var session = new SettingsSession(Sample(), Current());
        session.StartDraft();
        session.Editing.Name = "Lab";
        session.Editing.RouterUrl = "https://lab.example/";
        session.Editing.AccessToken = "demo";
        session.BindCurrent();

        var (settings, profile) = FirstRunSetupForm.CreateNewProfileDraft(session.Settings, session.Editing);
        Assert.Same(profile, settings.SelectedProfile);
        Assert.NotSame(profile, session.Editing);
        Assert.Equal("Lab", profile.Name);
        Assert.Equal("https://lab.example/", profile.RouterUrl);
        Assert.Equal("demo", profile.AccessToken);
        Assert.Equal(RouterAuthMode.AccessToken, profile.AuthMode);
        Assert.True(profile.IsBoundTo(Current().NetworkId));

        profile.Name = "Changed by wizard";
        profile.Networks.Clear();
        profile.AccessToken = "";
        Assert.Equal("Lab", session.Editing.Name);
        Assert.True(session.Editing.IsBoundTo(Current().NetworkId));
        Assert.Equal("demo", session.Editing.AccessToken);
        Assert.Equal("Home", session.OtherNetworkOwner!.Name);
        Assert.Equal(2, session.Settings.Profiles.Count);
    }

    [Fact]
    public void AcceptedWizardReplacesDraftWithItsSelectedProfileAndSettings()
    {
        var session = new SettingsSession(Sample(), Current());
        session.StartDraft();
        var (result, created) = FirstRunSetupForm.CreateNewProfileDraft(session.Settings);
        result.AutoStart = false;
        created.Name = "Lab";
        created.RouterUrl = "https://lab.example/";
        created.AccessToken = "demo";
        session.AcceptWizard(result);
        created.Name = "External edit";

        Assert.False(session.IsDraft);
        Assert.Equal(3, session.Settings.Profiles.Count);
        Assert.Same(session.Editing, session.Settings.SelectedProfile);
        Assert.Equal("Lab", session.Editing.Name);
        Assert.False(session.Settings.AutoStart);
        Assert.Null(session.Validate());
    }

    [Fact]
    public void EquivalentRouterAddressKeepsTheUncommittedToken()
    {
        var session = new SettingsSession(Sample(), null);

        session.EditRouterAddress(" https://OFFICE.example:443 ", "edited");

        Assert.Equal("edited", session.Editing.AccessToken);
        Assert.Null(session.Validate());
    }

    [Theory]
    [InlineData("https://office.example/", "https://another.example/")]
    [InlineData("https://office.example/", "https://office.example:8443/")]
    [InlineData("https://office.example/proxy/", "https://office.example/other/")]
    [InlineData("", "https://discovered.example/")]
    public void ChangingRouterAddressRequiresANewToken(string previous, string next)
    {
        var original = Sample();
        original.SelectedProfile!.RouterUrl = previous;
        var session = new SettingsSession(original, null);

        session.EditRouterAddress(next, "pending");

        Assert.Empty(session.Editing.AccessToken);
        Assert.Equal(nameof(RouterProfile.AccessToken), session.Validate()!.Field);
        Assert.Equal("example", original.SelectedProfile.AccessToken);
        session.EditRouterAddress(next, "confirmed");
        Assert.Equal("confirmed", session.Editing.AccessToken);
        Assert.Null(session.Validate());
    }

    [Fact]
    public void EditingAnAddressInPasswordModeAlsoInvalidatesTheHiddenToken()
    {
        var session = new SettingsSession(Sample(), null);
        session.Editing.AuthMode = RouterAuthMode.Password;
        session.Editing.Password = "password";

        session.EditRouterAddress("https://", session.Editing.AccessToken);

        Assert.Empty(session.Editing.AccessToken);
        Assert.Equal("password", session.Editing.Password);
    }

    [Fact]
    public void ValidationTargetsFirstInvalidFieldIncludingInactiveProfiles()
    {
        var session = new SettingsSession(Sample(), null);
        var home = session.Settings.Profiles[0];
        var office = session.Editing;
        home.Name = " ";
        home.Login = "";
        home.Password = " ";
        home.RouterUrl = "ftp://invalid/";
        office.AccessToken = "";
        office.RouterUrl = "http://office.example/";

        Assert.Equal(nameof(RouterProfile.Name), session.Validate()!.Field);
        home.Name = "Home";
        var issue = Assert.IsType<SettingsIssue>(session.Validate());
        Assert.Same(home, issue.Profile);
        Assert.Equal(nameof(RouterProfile.Login), issue.Field);
        home.Login = "user";
        Assert.Equal(nameof(RouterProfile.Password), session.Validate()!.Field);
        home.Password = "test";
        Assert.Equal(nameof(RouterProfile.RouterUrl), session.Validate()!.Field);
        home.RouterUrl = "";
        var invalidTokenAddress = Assert.IsType<SettingsIssue>(session.Validate());
        Assert.Same(office, invalidTokenAddress.Profile);
        Assert.Equal(nameof(RouterProfile.RouterUrl), invalidTokenAddress.Field);
        office.RouterUrl = "";
        Assert.Equal(nameof(RouterProfile.RouterUrl), session.Validate()!.Field);
        office.RouterUrl = "https://office.example/";
        Assert.Equal(nameof(RouterProfile.AccessToken), session.Validate()!.Field);
        office.AccessToken = "demo";
        Assert.Null(session.Validate());
    }
}
