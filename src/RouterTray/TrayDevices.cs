namespace RouterTray;

// Never infer a remote target from the PC's network adapter or from a row index.
internal sealed record DeviceTarget(string ProfileId, string MacAddress);

internal sealed record DeviceSnapshot(
    IReadOnlyList<RouterDevice> Items, bool Loading = false, bool Failed = false,
    string? ApplyingMac = null, string? FailedMac = null, bool PolicyLoadFailed = false)
{
    public static DeviceSnapshot? BeginRefresh(DeviceSnapshot? previous, CancellationToken connection)
    {
        // Leave the snapshot unset during a network change so reconnect can retry.
        if (connection.IsCancellationRequested || previous is { Loading: true } or { ApplyingMac: not null })
            return null;
        return new DeviceSnapshot(previous?.Items ?? [], Loading: true);
    }
}

internal sealed record DeviceRow(
    DeviceTarget Target, string Name, string? IpAddress, string Policy, bool Pinned)
{
    public string Address => string.IsNullOrWhiteSpace(IpAddress)
        ? Target.MacAddress : $"{IpAddress}  ·  {Target.MacAddress}";

    public TrayItem PinCommand => new(Pinned ? TrayCommand.Unpin : TrayCommand.Pin,
        Pinned ? UiText.TrayUnpin : UiText.TrayPin, Target: Target);

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var term = query.Trim();
        if (Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
            Address.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        var hex = term.Replace(":", "").Replace("-", "").Replace(".", "");
        return hex.Length > 0 && Target.MacAddress.Replace(":", "").Contains(hex, StringComparison.OrdinalIgnoreCase);
    }

    public string Icon
    {
        get
        {
            var name = Name.ToLowerInvariant();
            if (name.Contains("phone") || name.Contains("pixel") || name.Contains("телефон")) return "\uE8EA";
            if (name.Contains("tv") || name.Contains("телевизор")) return "\uE7F4";
            if (name.Contains("xbox") || name.Contains("playstation")) return "\uE7FC";
            if (name.Contains("laptop") || name.Contains("ноутбук")) return "\uE7F8";
            return "\uE772";
        }
    }
}

internal sealed partial record TrayMenuState
{
    public bool ShowDeviceSection => Settings.ShowDevicesInTray && ActiveProfile != null;
    public bool CanBrowse => ShowDeviceSection && !ApplyingProfile;

    public RouterDevice? FindDevice(DeviceTarget target) =>
        CanBrowse && ProfileId == target.ProfileId && !IsLocalDevice(target.MacAddress)
            ? Devices?.Items.FirstOrDefault(d => d.MacAddress == target.MacAddress) : null;

    private bool IsLocalDevice(string mac) =>
        MacAddressInspector.TryNormalize(Interfaces?.ActiveMac, out var local) && local == mac;

    public IEnumerable<DeviceRow> PinnedRows()
    {
        if (!Settings.ShowDevicesInTray || ActiveProfile is not { } profile) yield break;
        foreach (var pin in profile.PinnedDevices)
        {
            if (IsLocalDevice(pin.MacAddress)) continue;
            var target = new DeviceTarget(profile.Id, pin.MacAddress);
            yield return Row(target, FindDevice(target), pin.Name, true);
        }
    }

    public IEnumerable<DeviceRow> DeviceRows()
    {
        if (!CanBrowse || ActiveProfile is not { } profile) yield break;
        // Keep stale pins removable, even if the router is offline or forgot a client.
        var pins = PinnedRows().ToDictionary(row => row.Target.MacAddress);
        foreach (var row in pins.Values) yield return row;
        if (Devices == null) yield break;
        foreach (var device in Devices.Items.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (pins.ContainsKey(device.MacAddress) || IsLocalDevice(device.MacAddress)) continue;
            yield return Row(new DeviceTarget(profile.Id, device.MacAddress), device, null, false);
        }
    }

    private DeviceRow Row(DeviceTarget target, RouterDevice? device, string? savedName, bool pinned)
    {
        var name = !string.IsNullOrWhiteSpace(device?.Name) ? device.Name :
            !string.IsNullOrWhiteSpace(savedName) ? savedName : target.MacAddress;
        string value = device switch
        {
            null when Devices == null || Devices.Loading => "…",
            null when Devices.Failed => UiText.TrayDevicesFailed,
            null => UiText.TrayDeviceMissing,
            { Permitted: false } => UiText.TrayDeviceBlocked,
            _ when Devices?.ApplyingMac == target.MacAddress => UiText.TrayApplying,
            { PolicyId: null } => UiText.TrayPolicyUnknown,
            _ when IsDefault(device.PolicyId) => UiText.PolicyDefaultDisplay,
            _ when Devices?.PolicyLoadFailed == true => device.PolicyId,
            _ => Policies.FindPolicy(device.PolicyId)?.DisplayName ?? device.PolicyId
        };
        return new(target, name, device?.IpAddress, value, pinned);
    }

    private static bool IsDefault(string? policy) => policy == string.Empty || TrayForm.IsDefaultPolicy(policy);

    public IEnumerable<TrayItem> DevicePolicies(DeviceTarget target, bool includeDisabled = false)
    {
        if (FindDevice(target) is not { Permitted: not false } device ||
            Devices is not { Failed: false, PolicyLoadFailed: false } ||
            Policies.State != PolicyMenuLoadState.Loaded) yield break;
        bool ready = Devices.ApplyingMac == null && !Devices.Loading;
        if (!ready && !includeDisabled) yield break;
        bool isDefault = IsDefault(device.PolicyId);
        var current = Policies.FindPolicy(device.PolicyId);
        yield return new(TrayCommand.DevicePolicy, UiText.PolicyDefaultDisplay, Selected: isDefault, Enabled: ready, Target: target);
        foreach (var policy in Policies.Policies)
        {
            yield return new(TrayCommand.DevicePolicy, policy.DisplayName, policy.Id, current == policy, Enabled: ready, Target: target);
        }
    }

    public AppSettings? ChangePin(TrayItem item)
    {
        if (!CanBrowse || item.Target is not { } target || ProfileId != target.ProfileId) return null;
        var candidate = Settings.Clone();
        var profile = candidate.FindProfile(target.ProfileId)!;
        var changed = item.Command switch
        {
            TrayCommand.Pin when FindDevice(target) is { } device => profile.PinDevice(device.MacAddress, device.Name),
            TrayCommand.Unpin => profile.UnpinDevice(target.MacAddress),
            _ => false
        };
        return changed ? candidate : null;
    }
}
