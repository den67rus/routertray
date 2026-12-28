namespace RouterTray;

internal enum PolicyMenuLoadState
{
    Loading,
    Loaded,
    Failed
}

internal sealed class PolicyMenuSnapshot
{
    private readonly PolicyMenuEntry[] _policies;

    private PolicyMenuSnapshot(
        PolicyMenuLoadState state,
        bool isDefaultSelected,
        IEnumerable<PolicyMenuEntry> policies)
    {
        State = state;
        IsDefaultSelected = isDefaultSelected;
        _policies = policies.ToArray();
    }

    public static PolicyMenuSnapshot Loading { get; } = new(
        PolicyMenuLoadState.Loading,
        isDefaultSelected: false,
        Array.Empty<PolicyMenuEntry>());

    public static PolicyMenuSnapshot Failed { get; } = new(
        PolicyMenuLoadState.Failed,
        isDefaultSelected: false,
        Array.Empty<PolicyMenuEntry>());

    public PolicyMenuLoadState State { get; }

    public bool IsDefaultSelected { get; }

    public IReadOnlyList<PolicyMenuEntry> Policies => _policies;

    public static PolicyMenuSnapshot FromRouter(
        IEnumerable<PolicyInfo> policies,
        string? currentPolicy)
    {
        ArgumentNullException.ThrowIfNull(policies);

        var snapshot = new PolicyMenuSnapshot(
            PolicyMenuLoadState.Loaded,
            TrayForm.IsDefaultPolicy(currentPolicy),
            CreateEntries(policies));
        return snapshot.FindPolicy(currentPolicy) is { } selected
            ? snapshot.WithPolicySelected(selected.Id)
            : snapshot;
    }

    private static IEnumerable<PolicyMenuEntry> CreateEntries(IEnumerable<PolicyInfo> policies)
    {
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UiText.PolicyDefaultDisplay };
        var duplicates = new HashSet<string>(labels.Comparer);
        var entries = new List<(string Id, string Name, string Label)>();
        foreach (var policy in policies)
        {
            var name = string.IsNullOrWhiteSpace(policy.Name) ? policy.Id : policy.Name.Trim();
            // Put the ID first so it survives truncation. Reserve the qualified
            // label too, in case another policy has that literal name.
            var label = $"[{policy.Id}] {name}";
            if (!labels.Add(name)) duplicates.Add(name);
            if (!labels.Add(label)) duplicates.Add(label);
            entries.Add((policy.Id, name, label));
        }

        foreach (var (id, name, label) in entries)
        {
            yield return new PolicyMenuEntry(id, name, duplicates.Contains(name) ? label : name, IsSelected: false);
        }
    }

    public PolicyMenuEntry? FindPolicy(string? policy)
    {
        if (string.IsNullOrWhiteSpace(policy) || TrayForm.IsDefaultPolicy(policy))
        {
            return null;
        }

        // The router can return an ID or a display name. A name is only useful
        // when it is unambiguous and does not shadow another policy's ID.
        var value = policy.Trim();
        PolicyMenuEntry? byName = null;
        var ambiguous = false;
        foreach (var entry in _policies)
        {
            if (entry.Id.Equals(value, StringComparison.OrdinalIgnoreCase)) return entry;
            if (!entry.Name.Equals(value, StringComparison.OrdinalIgnoreCase)) continue;
            ambiguous = byName != null;
            byName = entry;
        }

        return ambiguous ? null : byName;
    }

    public PolicyMenuSnapshot WithDefaultSelected()
    {
        return new PolicyMenuSnapshot(
            State,
            isDefaultSelected: true,
            _policies.Select(static policy => policy with { IsSelected = false }));
    }

    public PolicyMenuSnapshot WithPolicySelected(string policyId)
    {
        return new PolicyMenuSnapshot(
            State,
            isDefaultSelected: false,
            _policies.Select(policy => policy with
            {
                IsSelected = string.Equals(
                    policy.Id,
                    policyId,
                    StringComparison.OrdinalIgnoreCase)
            }));
    }

    public PolicyMenuSnapshot WithSelectionFrom(PolicyMenuSnapshot previous)
    {
        ArgumentNullException.ThrowIfNull(previous);

        if (previous.IsDefaultSelected)
        {
            return WithDefaultSelected();
        }

        var selectedPolicy = previous._policies.FirstOrDefault(
            static policy => policy.IsSelected);
        return selectedPolicy is null
            ? this
            : WithPolicySelected(selectedPolicy.Id);
    }

    public bool ContentEquals(PolicyMenuSnapshot other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (!HasSameStructure(other) ||
            IsDefaultSelected != other.IsDefaultSelected)
        {
            return false;
        }

        for (var index = 0; index < _policies.Length; index++)
        {
            if (_policies[index].IsSelected != other._policies[index].IsSelected)
            {
                return false;
            }
        }

        return true;
    }

    public bool HasSameStructure(PolicyMenuSnapshot other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (State != other.State || _policies.Length != other._policies.Length)
        {
            return false;
        }

        for (var index = 0; index < _policies.Length; index++)
        {
            var left = _policies[index];
            var right = other._policies[index];
            if (!string.Equals(left.Id, right.Id, StringComparison.Ordinal) ||
                !string.Equals(left.Name, right.Name, StringComparison.Ordinal) ||
                !string.Equals(left.DisplayName, right.DisplayName, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

internal sealed record PolicyMenuEntry(
    string Id,
    string Name,
    string DisplayName,
    bool IsSelected);

internal sealed class ProfilePolicyCache
{
    private readonly Dictionary<string, PolicyMenuSnapshot> _snapshots = new(
        StringComparer.OrdinalIgnoreCase);

    public string? ActiveProfileId { get; private set; }

    public PolicyMenuSnapshot Current { get; private set; } = PolicyMenuSnapshot.Loading;

    public void Clear()
    {
        _snapshots.Clear();
        Current = PolicyMenuSnapshot.Loading;
    }

    public bool Activate(string? profileId)
    {
        if (string.Equals(
                ActiveProfileId,
                profileId,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        ActiveProfileId = profileId;
        Current = profileId is not null && _snapshots.TryGetValue(profileId, out var cached)
            ? cached
            : PolicyMenuSnapshot.Loading;
        return true;
    }

    public bool Update(PolicyMenuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (Current.ContentEquals(snapshot))
        {
            return false;
        }

        Current = snapshot;
        if (ActiveProfileId is not null && snapshot.State == PolicyMenuLoadState.Loaded)
        {
            _snapshots[ActiveProfileId] = snapshot;
        }

        return true;
    }
}
