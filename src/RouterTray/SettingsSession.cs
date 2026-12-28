namespace RouterTray;

internal sealed record SettingsIssue(RouterProfile Profile, string Field, string Message);

internal sealed class SettingsSession
{
    private RouterProfile? _beforeDraft;

    public SettingsSession(AppSettings settings, RouterNetworkBinding? currentNetwork)
    {
        Settings = settings.Clone();
        CurrentNetwork = currentNetwork?.Clone();
        Editing = Settings.FindProfileForNetwork(CurrentNetwork?.NetworkId) ?? Settings.SelectedProfile!;
    }

    public AppSettings Settings { get; private set; }
    public RouterProfile Editing { get; private set; }
    public RouterNetworkBinding? CurrentNetwork { get; }
    public bool IsDraft => _beforeDraft is not null;
    public RouterProfile? OtherNetworkOwner => Settings.Profiles.FirstOrDefault(profile =>
        profile != Editing && profile.IsBoundTo(CurrentNetwork?.NetworkId));

    public void Select(RouterProfile profile)
    {
        if (profile == Editing)
        {
            return;
        }

        if (IsDraft || !Settings.Profiles.Contains(profile))
        {
            throw new InvalidOperationException("Select a saved profile after completing or cancelling the draft.");
        }

        Editing = profile;
    }

    // The token editor can contain uncommitted text when the address changes.
    // A manual edit and a discovery result must obey the same endpoint boundary.
    public void EditRouterAddress(string address, string token)
    {
        var previous = Editing.RouterUrl;
        Editing.RouterUrl = address;
        Editing.AccessToken = token;
        if (token.Length > 0 && previous != address && !SameTokenEndpoint(previous, address))
        {
            Editing.AccessToken = string.Empty;
        }
    }

    private static bool SameTokenEndpoint(string previous, string address)
    {
        try
        {
            var endpoint = RouterEndpoint.GetConfiguredUri(address);
            return RouterEndpoint.SupportsAccessToken(endpoint) &&
                   RouterEndpoint.Equals(RouterEndpoint.GetConfiguredUri(previous), endpoint);
        }
        catch (InvalidOperationException)
        {
            // An in-progress address edit may be incomplete.
            return false;
        }
    }

    public void StartDraft()
    {
        if (!IsDraft)
        {
            _beforeDraft = Editing;
            Editing = FirstRunSetupForm.CreateNewProfileDraft(Settings).Profile;
        }
    }

    public void CancelDraft()
    {
        if (_beforeDraft is not null)
        {
            Editing = _beforeDraft;
            _beforeDraft = null;
        }
    }

    public void AcceptDraft()
    {
        if (!IsDraft)
        {
            return;
        }

        if (Validate() is { } issue)
        {
            throw new InvalidOperationException(issue.Message);
        }

        // A draft only records the intended binding. Keep the original owner until acceptance.
        if (CurrentNetwork is not null && Editing.IsBoundTo(CurrentNetwork.NetworkId))
        {
            RemoveBinding(OtherNetworkOwner, CurrentNetwork);
        }

        Settings.Profiles.Add(Editing);
        _beforeDraft = null;
    }

    public void AcceptWizard(AppSettings result)
    {
        Settings = result.Clone();
        Editing = Settings.SelectedProfile!;
        _beforeDraft = null;
    }

    public bool RemoveEditing()
    {
        if (IsDraft || Settings.Profiles.Count <= 1)
        {
            return false;
        }

        var index = Settings.Profiles.IndexOf(Editing);
        var selected = Settings.SelectedProfile == Editing;
        Settings.Profiles.RemoveAt(index);
        Editing = Settings.Profiles[Math.Min(index, Settings.Profiles.Count - 1)];
        if (selected)
        {
            Settings.SelectedProfileId = Editing.Id;
        }
        return true;
    }

    public void BindCurrent()
    {
        if (CurrentNetwork is null || !Guid.TryParse(CurrentNetwork.NetworkId, out _))
        {
            return;
        }

        if (!IsDraft)
        {
            RemoveBinding(OtherNetworkOwner, CurrentNetwork);
        }
        RemoveBinding(Editing, CurrentNetwork);
        Editing.Networks.Add(CurrentNetwork.Clone());
    }

    public void Unbind(RouterNetworkBinding binding) => RemoveBinding(Editing, binding);

    private static void RemoveBinding(RouterProfile? profile, RouterNetworkBinding binding)
    {
        if (profile is not null && Guid.TryParse(binding.NetworkId, out var id))
        {
            profile.Networks.RemoveAll(item => Guid.TryParse(item.NetworkId, out var other) && other == id);
        }
    }

    public SettingsIssue? Validate()
    {
        var profiles = IsDraft ? Settings.Profiles.Append(Editing) : Settings.Profiles;
        var unnamed = profiles.FirstOrDefault(profile => string.IsNullOrWhiteSpace(profile.Name));
        if (unnamed is not null)
        {
            return new(unnamed, nameof(RouterProfile.Name), UiText.SettingsProfileNameValidationMessage);
        }

        var duplicate = profiles.GroupBy(profile => profile.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            var offending = duplicate.Contains(Editing) ? Editing : duplicate.First();
            return new(offending, nameof(RouterProfile.Name), UiText.SettingsProfileDuplicateNameMessage);
        }

        foreach (var profile in profiles)
        {
            SettingsIssue Issue(string field, string message) =>
                new(profile, field, UiText.SettingsProfileValidation(profile.Name, message));

            if (profile.AuthMode == RouterAuthMode.Password)
            {
                if (string.IsNullOrWhiteSpace(profile.Login))
                {
                    return Issue(nameof(RouterProfile.Login), UiText.SettingsValidationMessage);
                }
                if (string.IsNullOrWhiteSpace(profile.Password))
                {
                    return Issue(nameof(RouterProfile.Password), UiText.SettingsValidationMessage);
                }
            }

            if (!RouterEndpoint.IsValidForAuthMode(profile.RouterUrl, profile.AuthMode))
            {
                return Issue(nameof(RouterProfile.RouterUrl), profile.AuthMode == RouterAuthMode.AccessToken
                    ? UiText.TokenHttpsRequiredMessage
                    : UiText.SettingsRouterUrlValidationMessage);
            }
            if (profile.AuthMode == RouterAuthMode.AccessToken && string.IsNullOrWhiteSpace(profile.AccessToken))
            {
                return Issue(nameof(RouterProfile.AccessToken), UiText.SettingsAccessTokenValidationMessage);
            }
        }
        return null;
    }
}
