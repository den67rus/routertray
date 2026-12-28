namespace RouterTray;

internal sealed partial class TrayForm
{
    // This snapshot belongs to the active profile and network generation only. The PC's
    // left-click menu always keeps its own selection in _policyCache.
    private DeviceSnapshot? _devices;

    private bool NeedsDevices() =>
        MenuState.CanBrowse && (_flyout.BrowsingDevices || _settings.FindProfile(_activeProfileId)?.PinnedDevices.Count > 0);

    private async Task RefreshDevicesAsync()
    {
        if (_isShuttingDown || !MenuState.CanBrowse || _activeProfileId is not { } profileId ||
            DeviceSnapshot.BeginRefresh(_devices, _connectionCts.Token) is not { } loading) return;

        int generation = _policyCacheGeneration;
        // Retain the current profile's rows while the router replies. A profile or network
        // change always invalidates this snapshot before the next query.
        _devices = loading;
        RefreshFlyout();
        try
        {
            var result = await WithRouterClientAsync(LoadDeviceMenuAsync, _lifetimeCts.Token, profileId);
            if (!IsCurrentPolicyRefresh(generation, profileId)) return;
            _devices = result.Devices;
            if (result.PolicyError != null)
                _logger.Error("Could not refresh policies for router devices.", result.PolicyError);
            else
                ApplyPolicyCache(result.Policies.WithSelectionFrom(_policyCache.Current));
        }
        catch (RouterConnectionChangedException) when (_connectionCts.IsCancellationRequested)
        {
            if (!IsCurrentPolicyRefresh(generation, profileId)) return;
            _devices = null;
        }
        catch (Exception ex)
        {
            if (!IsCurrentPolicyRefresh(generation, profileId)) return;
            _logger.Error("Could not refresh router devices.", ex);
            _devices = new DeviceSnapshot([], Failed: true);
        }
        RefreshFlyout();
    }

    internal sealed record DeviceMenuResult(DeviceSnapshot Devices, PolicyMenuSnapshot Policies,
        Exception? PolicyError = null);

    internal static async Task<DeviceMenuResult> LoadDeviceMenuAsync(
        KeeneticClient client, string localMac, CancellationToken token)
    {
        MacAddressInspector.TryNormalize(localMac, out var local);
        var list = await client.GetDevicesAsync(token);
        var devices = new DeviceSnapshot(list.Where(d => d.MacAddress != local).ToArray());
        // Keep choices disabled until the names and IDs for this load are known.
        // The PC cache can outlive a policy rename on the router.
        try
        {
            var policies = await client.GetPoliciesAsync(token);
            return new(devices, PolicyMenuSnapshot.FromRouter(policies, null));
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is KeeneticRequestException or KeeneticAuthException or HttpRequestException or TaskCanceledException)
        {
            // Keep search and pinning available without offering stale routes.
            return new(devices with { PolicyLoadFailed = true }, PolicyMenuSnapshot.Failed, ex);
        }
    }

    private void SaveDevicePin(TrayItem item)
    {
        var candidate = MenuState.ChangePin(item);
        if (candidate == null) return;
        try
        {
            candidate.Save(_settingsPath);
            _settings = candidate;
            RefreshFlyout();
        }
        catch (Exception ex)
        {
            _logger.Error("Could not save the device pins for this router profile.", ex);
            ShowBalloon(UiText.TrayDevices, UiText.TrayPinFailed, ToolTipIcon.Error);
        }
    }

    private async Task ApplyDevicePolicyAsync(TrayItem item)
    {
        if (item.Target is not { } target || item.Selected || _devices is not { } snapshot ||
            !MenuState.DevicePolicies(target).Contains(item)) return;

        int generation = _policyCacheGeneration;
        _devices = snapshot with { ApplyingMac = target.MacAddress, FailedMac = null };
        RefreshFlyout();
        try
        {
            await WithRouterClientAsync(async (client, localMac, token) =>
            {
                if (!IsCurrentPolicyRefresh(generation, target.ProfileId) ||
                    !MacAddressInspector.TryNormalize(localMac, out var local) || local == target.MacAddress)
                    throw new RouterConnectionChangedException();

                await client.SetDevicePolicyAsync(item.Id, target.MacAddress, token);
                return true;
            }, _lifetimeCts.Token, target.ProfileId);
            if (!IsCurrentPolicyRefresh(generation, target.ProfileId)) return;
            _devices = new DeviceSnapshot(snapshot.Items.Select(device => device.MacAddress == target.MacAddress
                ? device with { PolicyId = item.Id ?? string.Empty } : device).ToArray());
            _flyout.RefreshState(MenuState, target);
        }
        catch (Exception ex)
        {
            if (!IsCurrentPolicyRefresh(generation, target.ProfileId)) return;
            _devices = snapshot with { FailedMac = target.MacAddress };
            RefreshFlyout();
            HandleException(UiText.TrayDevicePolicyFailed, ex);
        }
    }
}
