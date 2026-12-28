using System.Net.Http;
using System.Net.NetworkInformation;

namespace RouterTray;

internal sealed partial class TrayForm : Form
{
    private const string DefaultPolicyId = "default";
    private const int NetworkProfileRefreshAttempts = 6;
    private const int NetworkProfileStableSamples = 2;
    private static readonly TimeSpan NetworkChangeDebounce = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan NetworkProfileRefreshDelay = TimeSpan.FromMilliseconds(500);

    private AppSettings _settings;
    private readonly string _settingsPath;
    private readonly FileLogger _logger;
    private readonly NetworkInterfaceService _interfaceService;
    private readonly AutoStartService _autoStartService;
    private readonly AppUpdateService _updateService;
    private readonly NotifyIcon _notifyIcon;
    private readonly TrayXamlRuntime _xaml;
    private readonly TrayFlyout _flyout;
    private InterfaceSnapshot? _menuInterfaces;
    private bool _interfaceError;
    private bool _interfaceRefreshPending;
    private bool _applyingProfile;
    private readonly PolicyFlyout _policyFlyout;
    private readonly SemaphoreSlim _interfaceLoadLock = new(1, 1);
    private readonly SemaphoreSlim _policyLoadLock = new(1, 1);
    private readonly SemaphoreSlim _routerOperationLock = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCts = new();
    private CancellationTokenSource _connectionCts = new();
    private readonly TrayIcons _trayIcons = new();
    private readonly System.Windows.Forms.Timer _trayIconTimer = new();
    private readonly bool _usesPackageManagedUpdates;

    private KeeneticClient? _client;
    private Uri? _clientEndpoint;
    private string? _clientInterfaceId;
    private string? _clientGateway;
    private string? _clientProfileId;
    private string? _activeProfileId;
    private readonly ProfilePolicyCache _policyCache = new();
    private int _policyCacheGeneration;
    private int _policyRefreshRunningGeneration = -1;
    private bool _policyRefreshPending;
    private bool _policyRefreshNotifyOnFailure;
    private long _networkChangeVersion;
    private AboutForm? _aboutForm;
    private SettingsForm? _settingsForm;
    private Action? _scheduledUpdateApply;
    private bool _isShuttingDown;
    private bool _shutdownComplete;
    private bool _resourcesDisposed;

    public TrayForm(AppSettings settings, string settingsPath, FileLogger logger, TrayXamlRuntime xaml)
    {
        _settings = settings;
        _settingsPath = settingsPath;
        _logger = logger;
        _usesPackageManagedUpdates = AppInstallation.UsesPackageManagedUpdates;
        _interfaceService = new NetworkInterfaceService();
        _autoStartService = new AutoStartService(
            "RouterTray",
            Application.ExecutablePath,
            _usesPackageManagedUpdates);
        _updateService = new AppUpdateService(
            logger,
            ScheduleUpdateApply,
            settings.CheckForUpdatesAutomatically,
            settings.UpdateChannel,
            packageManaged: _usesPackageManagedUpdates);

        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;

        _xaml = xaml;
        _flyout = new TrayFlyout(_xaml);
        _flyout.Invoked += OnTrayItemInvoked;
        _flyout.Expanded += OnSectionExpanded;
        _policyFlyout = new PolicyFlyout(_xaml);
        _policyFlyout.Invoked += OnTrayItemInvoked;

        if (!_settings.AutomaticProfileSelection)
        {
            _activeProfileId = _settings.SelectedProfile?.Id;
        }

        _policyCache.Activate(_activeProfileId);

        _notifyIcon = new NotifyIcon { Text = UiText.AppName };
        _notifyIcon.MouseClick += OnNotifyIconMouseClick;
        _trayIconTimer.Tick += (_, _) => RefreshTrayIcon();
        RefreshTrayIcon();
        _trayIconTimer.Start();
        _notifyIcon.Visible = true;

        FormClosing += OnFormClosing;
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;

    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Hide();
        await ApplyAutoStartAsync(_settings.AutoStart, showNotification: false);
        _updateService.Start();

        try
        {
            var resolution = await ResolveStableProfileAsync(
                minimumAttempts: NetworkProfileStableSamples,
                isCurrent: null,
                ct: _lifetimeCts.Token);
            if (resolution is not null)
            {
                SetActiveProfile(resolution.Profile);
                StartPolicyRefresh(showFailureNotification: false);
            }
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to select the initial router profile.", ex);
        }
    }

    private async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_shutdownComplete)
        {
            return;
        }

        _isShuttingDown = true;
        _policyFlyout.Dismiss();
        _flyout.Dismiss();
        _trayIconTimer.Stop();
        _notifyIcon.Visible = false;
        _updateService.Dispose();
        _lifetimeCts.Cancel();
        _connectionCts.Cancel();

        if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
        {
            _shutdownComplete = true;
            return;
        }

        e.Cancel = true;
        await ShutdownRouterClientAsync();
        _shutdownComplete = true;
        Close();
    }

    private async Task ShutdownRouterClientAsync()
    {
        await _routerOperationLock.WaitAsync();
        try
        {
            DisposeRouterClient();
        }
        finally
        {
            _routerOperationLock.Release();
        }

        // Let menu refresh continuations leave their finally blocks before the
        // semaphores and controls are disposed by the second Close call.
        await _policyLoadLock.WaitAsync();
        _policyLoadLock.Release();
        await _interfaceLoadLock.WaitAsync();
        _interfaceLoadLock.Release();
    }

    private TrayMenuState MenuState => new(
        _settings, _activeProfileId, _menuInterfaces, _interfaceError, _policyCache.Current, _applyingProfile, _devices);

    private void RefreshFlyout()
    {
        if (!_isShuttingDown && _flyout.Visible)
        {
            _flyout.RefreshState(MenuState);
        }
    }

    private void OnSectionExpanded(TrayCommand section)
    {
        if (section == TrayCommand.Policies)
        {
            StartPolicyRefresh(showFailureNotification: true);
        }
        else
        {
            _ = RefreshInterfacesAsync();
        }
    }

    private async void OnTrayItemInvoked(TrayItem item)
    {
        if (_isShuttingDown || (_applyingProfile && !item.IsFooter))
        {
            return;
        }

        try
        {
            switch (item.Command)
            {
                case TrayCommand.AllDevices or TrayCommand.Device or TrayCommand.RefreshDevices:
                    await RefreshDevicesAsync();
                    break;
                case TrayCommand.Pin or TrayCommand.Unpin:
                    SaveDevicePin(item);
                    break;
                case TrayCommand.DevicePolicy:
                    await ApplyDevicePolicyAsync(item);
                    break;
                case TrayCommand.Profile:
                case TrayCommand.AutomaticProfile:
                    var candidate = MenuState.SelectProfile(item);
                    if (candidate != null && (candidate.AutomaticProfileSelection != _settings.AutomaticProfileSelection ||
                        candidate.SelectedProfileId != _settings.SelectedProfileId))
                    {
                        await ApplyProfileSelectionAsync(candidate);
                        if (_flyout.Visible)
                        {
                            await RefreshInterfacesAsync();
                        }
                    }
                    break;
                case TrayCommand.Interface:
                    await SelectInterfaceAsync(item.Id!);
                    break;
                case TrayCommand.DefaultPolicy:
                    await ClearPolicyAsync();
                    break;
                case TrayCommand.Policy:
                    await ApplyPolicyAsync(item.Id!, item.Text);
                    break;
                case TrayCommand.Settings:
                    await ShowSettingsAsync();
                    break;
                case TrayCommand.About:
                    ShowAbout();
                    break;
                case TrayCommand.Exit:
                    BeginInvoke(Close);
                    break;
            }
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
        }
        catch (Exception ex)
        {
            HandleException(UiText.AppName, ex);
        }
    }

    private async Task ApplyProfileSelectionAsync(AppSettings candidate)
    {
        try
        {
            candidate.Save(_settingsPath);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to save router profile selection.", ex);
            RefreshFlyout();
            ShowBalloon(UiText.MenuProfiles, UiText.SettingsSaveFailedMessage, ToolTipIcon.Error);
            return;
        }

        _settings = candidate;
        MarkPolicyCacheStale();
        _applyingProfile = true;
        try
        {
            RefreshFlyout();
            await ResetRouterClientAsync();
            await RefreshActiveProfileAsync(_lifetimeCts.Token);
            StartPolicyRefresh(showFailureNotification: false);
            _logger.Info(_settings.AutomaticProfileSelection
                ? "Automatic router profile selection enabled."
                : $"Router profile selected manually: {_settings.SelectedProfile?.Name}.");
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to apply router profile selection.", ex);
            HandleException(UiText.MenuProfiles, ex);
        }
        finally
        {
            _applyingProfile = false;
            RefreshFlyout();
        }
    }

    private async Task RefreshActiveProfileAsync(CancellationToken ct)
    {
        var snapshot = await _interfaceService.GetSnapshotAsync(ct: ct);
        var resolution = ResolveProfile(snapshot);
        SetActiveProfile(resolution.Profile);
    }

    private async Task<bool> RefreshActiveProfileAfterNetworkChangeAsync(
        long changeVersion,
        CancellationToken ct)
    {
        var minimumAttempts = _settings.AutomaticProfileSelection
            ? NetworkProfileRefreshAttempts
            : NetworkProfileStableSamples;
        var resolution = await ResolveStableProfileAsync(
            minimumAttempts,
            () => changeVersion == Interlocked.Read(ref _networkChangeVersion),
            ct);
        if (resolution is null)
        {
            return false;
        }

        SetActiveProfile(resolution.Profile);
        if (resolution.Profile is null)
        {
            _logger.Info(
                "No stable matching router profile after network change; " +
                "passive notification was suppressed.");
        }

        return true;
    }

    private Task<RouterProfileSelection?> ResolveStableProfileAsync(
        int minimumAttempts,
        Func<bool>? isCurrent,
        CancellationToken ct)
    {
        return RouterProfileConvergence.ResolveAsync(
            token => _interfaceService.GetSnapshotAsync(ct: token),
            ResolveProfile,
            NetworkProfileRefreshAttempts,
            NetworkProfileStableSamples,
            minimumAttempts,
            NetworkProfileRefreshDelay,
            isCurrent,
            ct);
    }

    private RouterProfileSelection ResolveProfile(InterfaceSnapshot snapshot) =>
        RouterProfileSelector.Resolve(_settings, snapshot);

    private async Task<InterfaceSnapshot> GetProfileSnapshotAsync(
        RouterProfileSelection resolution,
        InterfaceSnapshot selectionSnapshot,
        CancellationToken ct)
    {
        var profile = resolution.Profile;
        if (profile is null)
        {
            return selectionSnapshot;
        }

        var configuredUri = RouterEndpoint.GetConfiguredUri(profile.RouterUrl);
        var preferredInterfaceId = !string.IsNullOrWhiteSpace(profile.PreferredInterfaceId)
            ? profile.PreferredInterfaceId
            : resolution.MatchedInterfaceId;
        if (string.IsNullOrWhiteSpace(preferredInterfaceId) && configuredUri is null)
        {
            return selectionSnapshot;
        }

        return await _interfaceService.GetSnapshotAsync(
            preferredInterfaceId,
            configuredUri,
            ct);
    }

    private bool SetActiveProfile(RouterProfile? profile)
    {
        var profileId = profile?.Id;
        var changed = !string.Equals(
            _activeProfileId,
            profileId,
            StringComparison.OrdinalIgnoreCase);
        _activeProfileId = profileId;
        RefreshTrayIcon();

        var notifyText = profile is null
            ? UiText.AppName
            : $"{UiText.AppName} — {profile.Name}";
        _notifyIcon.Text = notifyText.Length <= 63 ? notifyText : notifyText[..63];

        if (!changed)
        {
            return false;
        }

        ActivatePolicyCache(profileId);
        RefreshFlyout();

        if (profile is null)
        {
            _logger.Info("No router profile matches the current network.");
        }
        else
        {
            _logger.Info($"Active router profile changed to {profile.Name} ({profile.Id}).");
        }

        return true;
    }

    private void RefreshTrayIcon()
    {
        var now = DateTime.Now;
        _notifyIcon.Icon = _trayIcons.Get(now, _activeProfileId is not null);
        _trayIconTimer.Interval = (int)Math.Ceiling((TimeSpan.FromDays(1) - now.TimeOfDay).TotalMilliseconds);
    }

    protected override void WndProc(ref Message m)
    {
        const int timeChange = 0x001E, powerBroadcast = 0x0218, resumeAutomatic = 0x12;
        base.WndProc(ref m);

        // Sleep or a clock adjustment can move us past a local midnight.
        if ((m.Msg == timeChange || (m.Msg == powerBroadcast && m.WParam == resumeAutomatic)) &&
            _trayIconTimer.Enabled)
        {
            RefreshTrayIcon();
        }
    }

    private async Task RefreshInterfacesAsync()
    {
        if (_isShuttingDown || _applyingProfile)
        {
            return;
        }

        if (!_interfaceLoadLock.Wait(0))
        {
            _interfaceRefreshPending = true;
            return;
        }

        var settings = _settings;
        var version = Interlocked.Read(ref _networkChangeVersion);
        bool Current() => !_isShuttingDown && settings == _settings &&
                          version == Interlocked.Read(ref _networkChangeVersion);
        try
        {
            var token = _lifetimeCts.Token;
            var selection = await _interfaceService.GetSnapshotAsync(ct: token);
            if (!Current())
            {
                return;
            }

            var resolution = ResolveProfile(selection);
            var snapshot = await GetProfileSnapshotAsync(resolution, selection, token);
            if (!Current())
            {
                return;
            }

            if (SetActiveProfile(resolution.Profile))
            {
                await ResetRouterClientAsync();
                if (!Current())
                {
                    return;
                }
                StartPolicyRefresh(showFailureNotification: false);
            }

            _menuInterfaces = snapshot;
            _interfaceError = false;
            RefreshFlyout();
            if (_flyout.Visible && _devices == null && NeedsDevices())
            {
                _ = RefreshDevicesAsync();
            }
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to load interfaces.", ex);
            if (Current())
            {
                _menuInterfaces = null;
                _interfaceError = true;
                RefreshFlyout();
            }
        }
        finally
        {
            _interfaceLoadLock.Release();
            if (_interfaceRefreshPending)
            {
                _interfaceRefreshPending = false;
                if (_flyout.Visible && !_isShuttingDown)
                {
                    _ = RefreshInterfacesAsync();
                }
            }
        }
    }

    private async Task SelectInterfaceAsync(string interfaceId)
    {
        var selectedProfileId = _activeProfileId;
        var selectionSnapshot = await _interfaceService.GetSnapshotAsync(ct: _lifetimeCts.Token);
        var resolution = ResolveProfile(selectionSnapshot);
        var profile = resolution.Profile;
        if (profile is null || !string.Equals(profile.Id, selectedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            ShowBalloon(
                UiText.MenuProfiles,
                UiText.RouterProfileUnavailableMessage,
                ToolTipIcon.Warning);
            return;
        }

        if (string.Equals(
                profile.PreferredInterfaceId,
                interfaceId,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var candidate = _settings.Clone();
        var candidateProfile = candidate.FindProfile(profile.Id);
        if (candidateProfile is null)
        {
            return;
        }

        candidateProfile.PreferredInterfaceId = interfaceId;
        try
        {
            candidate.Save(_settingsPath);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to save preferred network interface.", ex);
            ShowBalloon(UiText.MenuInterfaces, UiText.SettingsSaveFailedMessage, ToolTipIcon.Error);
            return;
        }

        _settings = candidate;
        MarkPolicyCacheStale();
        try
        {
            await ResetRouterClientAsync();
            StartPolicyRefresh(showFailureNotification: false);
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
            return;
        }

        _logger.Info(string.IsNullOrEmpty(interfaceId)
            ? "Automatic network interface selection enabled."
            : $"Preferred network interface changed to {interfaceId}.");
    }

    private async void OnNotifyIconMouseClick(object? sender, MouseEventArgs e)
    {
        if (_isShuttingDown)
        {
            return;
        }

        var anchor = Cursor.Position;
        if (e.Button == MouseButtons.Right)
        {
            if (_flyout.ConsumeDismissClick(anchor)) return;
            try
            {
                _policyFlyout.Dismiss();
                // Don't reuse a discovery list from an earlier visit to "All devices".
                if (_devices is { ApplyingMac: null, Loading: false } &&
                    _settings.FindProfile(_activeProfileId)?.PinnedDevices.Count is not > 0) _devices = null;
                _flyout.Open(anchor, MenuState);
                if (NeedsDevices()) _ = RefreshDevicesAsync();
                await RefreshInterfacesAsync();
            }
            catch (Exception ex)
            {
                _flyout.Dismiss();
                HandleException(UiText.AppName, ex);
            }
            return;
        }

        if (e.Button != MouseButtons.Left || _activeProfileId is null || _applyingProfile)
        {
            return;
        }

        if (_policyFlyout.ConsumeDismissClick(anchor)) return;

        _flyout.Dismiss();
        try
        {
            // Start router I/O in the background and show the cached choices immediately.
            StartPolicyRefresh(showFailureNotification: true);
            _policyFlyout.Open(anchor, MenuState);
        }
        catch (Exception ex)
        {
            _policyFlyout.Dismiss();
            _logger.Error("Failed to show the policy flyout.", ex);
            HandleException(UiText.MenuPolicies, ex);
        }
    }

    private void StartPolicyRefresh(bool showFailureNotification)
    {
        if (_isShuttingDown || _activeProfileId is null)
        {
            return;
        }

        _policyRefreshNotifyOnFailure |= showFailureNotification;

        if (_policyCache.Current.State == PolicyMenuLoadState.Failed)
        {
            ApplyPolicyCache(PolicyMenuSnapshot.Loading);
        }

        var generation = _policyCacheGeneration;
        if (!_policyLoadLock.Wait(0))
        {
            if (_policyRefreshRunningGeneration != generation)
            {
                _policyRefreshPending = true;
            }

            return;
        }

        _policyRefreshRunningGeneration = generation;
        var activeProfileId = _activeProfileId;
        var refreshTask = Task.Run(
            () => LoadPolicyRefreshResultAsync(activeProfileId, _lifetimeCts.Token),
            CancellationToken.None);
        _ = ObservePolicyRefreshAsync(
            refreshTask,
            generation,
            activeProfileId);
    }

    private Task<PolicyRefreshResult> LoadPolicyRefreshResultAsync(string profileId, CancellationToken ct)
    {
        return WithRouterClientAsync(async (client, mac, requestCt) =>
        {
            // Authenticate once before the recoverable current-policy probe.
            // Authentication and connectivity failures must abort the refresh
            // instead of causing another login through GetPoliciesAsync.
            await client.EnsureAuthenticatedAsync(requestCt).ConfigureAwait(false);

            string? currentPolicy = null;
            try
            {
                currentPolicy = await client
                    .GetCurrentPolicyAsync(mac, requestCt)
                    .ConfigureAwait(false);
            }
            catch (KeeneticRequestException ex) when (client.IsAuthenticated)
            {
                _logger.Error(
                    "Failed to read current policy; continuing with an unknown selection.",
                    ex);
            }

            var policies = await client.GetPoliciesAsync(requestCt).ConfigureAwait(false);
            return new PolicyRefreshResult(policies, currentPolicy);
        }, ct, profileId, updateActiveProfile: false);
    }

    private async Task ObservePolicyRefreshAsync(
        Task<PolicyRefreshResult> refreshTask,
        int generation,
        string activeProfileId)
    {
        try
        {
            var result = await refreshTask;
            if (IsCurrentPolicyRefresh(generation, activeProfileId))
            {
                var refreshedSnapshot = PolicyMenuSnapshot.FromRouter(
                    result.Policies,
                    result.CurrentPolicy);
                if (result.CurrentPolicy is null &&
                    _policyCache.Current.State == PolicyMenuLoadState.Loaded)
                {
                    // A failed current-policy probe must not erase a still-useful
                    // cached check mark when the policy list itself was refreshed.
                    refreshedSnapshot = refreshedSnapshot.WithSelectionFrom(_policyCache.Current);
                }

                ApplyPolicyCache(refreshedSnapshot);
            }
        }
        catch (OperationCanceledException) when (
            _isShuttingDown ||
            !IsCurrentPolicyRefresh(generation, activeProfileId))
        {
        }
        catch (Exception ex)
        {
            if (IsCurrentPolicyRefresh(generation, activeProfileId))
            {
                if (_policyCache.Current.State != PolicyMenuLoadState.Loaded)
                {
                    ApplyPolicyCache(PolicyMenuSnapshot.Failed);
                }

                if (_policyRefreshNotifyOnFailure)
                {
                    HandleException(UiText.MenuPolicies, ex);
                }
                else
                {
                    _logger.Error("Failed to refresh policies in the background.", ex);
                }
            }
        }
        finally
        {
            _policyRefreshRunningGeneration = -1;
            _policyLoadLock.Release();

            var restart = _policyRefreshPending &&
                          !_isShuttingDown &&
                          _activeProfileId is not null;
            var notifyOnFailure = _policyRefreshNotifyOnFailure;
            _policyRefreshPending = false;
            _policyRefreshNotifyOnFailure = false;

            if (restart)
            {
                StartPolicyRefresh(notifyOnFailure);
            }
        }
    }

    private bool IsCurrentPolicyRefresh(int generation, string activeProfileId)
    {
        return !_isShuttingDown &&
               generation == _policyCacheGeneration &&
               string.Equals(
                   activeProfileId,
                   _activeProfileId,
                   StringComparison.OrdinalIgnoreCase);
    }

    private void MarkPolicyCacheStale()
    {
        _policyFlyout.Dismiss();
        _policyCacheGeneration = unchecked(_policyCacheGeneration + 1);
        _menuInterfaces = null;
        _interfaceError = false;
        _devices = null;
    }

    private void ActivatePolicyCache(string? profileId)
    {
        var previousSnapshot = _policyCache.Current;
        if (!_policyCache.Activate(profileId))
        {
            return;
        }

        MarkPolicyCacheStale();
        var activeSnapshot = _policyCache.Current;
        if (!previousSnapshot.ContentEquals(activeSnapshot))
        {
            RenderPolicyCacheChange();
        }
    }

    private void ApplyPolicyCache(PolicyMenuSnapshot snapshot)
    {
        if (_policyCache.Update(snapshot))
        {
            RenderPolicyCacheChange();
        }
    }

    private void RenderPolicyCacheChange()
    {
        _policyFlyout.RefreshState(MenuState);
        RefreshFlyout();
    }

    private Task ClearPolicyAsync() => ApplyPolicyAsync(null, UiText.PolicyDefaultDisplay);

    private async Task ApplyPolicyAsync(string? policyId, string displayName)
    {
        if (_activeProfileId is not { } profileId)
        {
            return;
        }

        int generation = _policyCacheGeneration;
        try
        {
            await WithRouterClientAsync(async (client, mac, requestCt) =>
            {
                // The request may have waited behind another operation while
                // the profile kept its ID but changed router or adapter.
                if (!IsCurrentPolicyRefresh(generation, profileId))
                {
                    throw new RouterConnectionChangedException();
                }

                if (policyId == null)
                {
                    await client.ClearPolicyAsync(mac, requestCt);
                }
                else
                {
                    await client.SetPolicyAsync(policyId, mac, requestCt);
                }
                return true;
            }, _lifetimeCts.Token, profileId);
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
            return;
        }
        catch (Exception ex)
        {
            HandleException(UiText.PolicyTitle, ex);
            return;
        }

        if (_isShuttingDown) return;
        _logger.Info($"Policy set to {displayName}.");
        if (IsCurrentPolicyRefresh(generation, profileId))
        {
            ApplyPolicyCache(policyId == null ? _policyCache.Current.WithDefaultSelected() :
                _policyCache.Current.WithPolicySelected(policyId));
        }
    }

    private async Task<T> WithRouterClientAsync<T>(
        Func<KeeneticClient, string, CancellationToken, Task<T>> action,
        CancellationToken ct,
        string expectedProfileId,
        bool updateActiveProfile = true)
    {
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token, ct);
        await _routerOperationLock.WaitAsync(waitCts.Token);
        try
        {
            if (_connectionCts.IsCancellationRequested)
            {
                throw new RouterConnectionChangedException(
                    "Network profile selection is still being refreshed.");
            }

            using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCts.Token,
                _connectionCts.Token,
                ct);
            var requestToken = requestCts.Token;
            requestToken.ThrowIfCancellationRequested();

            var selectionSnapshot = await _interfaceService.GetSnapshotAsync(ct: requestToken);
            requestToken.ThrowIfCancellationRequested();
            var settings = _settings;
            var resolution = RouterProfileSelector.Resolve(settings, selectionSnapshot);
            var profile = resolution.Profile;
            if (updateActiveProfile)
            {
                SetActiveProfile(profile);
            }

            if (profile is null)
            {
                DisposeRouterClient();
                throw new RouterProfileUnavailableException();
            }

            // A network transition may have resolved a different router while a menu was open.
            if (!string.Equals(expectedProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new RouterConnectionChangedException("The selected router profile changed.");
            }

            if (profile.AuthMode == RouterAuthMode.Password &&
                (string.IsNullOrWhiteSpace(profile.Login) ||
                 string.IsNullOrWhiteSpace(profile.Password)))
            {
                throw new KeeneticAuthException("Router login and password are required.");
            }

            if (profile.AuthMode == RouterAuthMode.AccessToken &&
                string.IsNullOrWhiteSpace(profile.AccessToken))
            {
                throw new KeeneticAuthException("Router access token is required.");
            }

            var snapshot = await GetProfileSnapshotAsync(
                resolution,
                selectionSnapshot,
                requestToken);
            requestToken.ThrowIfCancellationRequested();
            var endpoint = NetworkInterfaceService.ResolveRouterUri(
                profile, snapshot, settings.AutomaticProfileSelection);
            if (endpoint is null ||
                string.IsNullOrWhiteSpace(snapshot.ActiveMac) ||
                string.IsNullOrWhiteSpace(snapshot.ActiveInterfaceId))
            {
                throw new RouterEndpointUnavailableException();
            }

            if (_client is null ||
                !string.Equals(_clientProfileId, profile.Id, StringComparison.OrdinalIgnoreCase) ||
                !RouterEndpoint.Equals(_clientEndpoint, endpoint) ||
                !string.Equals(
                    _clientInterfaceId,
                    snapshot.ActiveInterfaceId,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(
                    _clientGateway,
                    snapshot.ActiveGateway,
                    StringComparison.OrdinalIgnoreCase))
            {
                DisposeRouterClient();
                _client = new KeeneticClient(
                    endpoint,
                    profile.AuthMode,
                    profile.Login,
                    profile.Password,
                    profile.AccessToken);
                _clientEndpoint = endpoint;
                _clientInterfaceId = snapshot.ActiveInterfaceId;
                _clientGateway = snapshot.ActiveGateway;
                _clientProfileId = profile.Id;
            }

            try
            {
                return await action(_client, snapshot.ActiveMac, requestToken);
            }
            catch (OperationCanceledException ex)
                when (_connectionCts.IsCancellationRequested &&
                      !_lifetimeCts.IsCancellationRequested &&
                      !ct.IsCancellationRequested)
            {
                throw new RouterConnectionChangedException(ex);
            }
        }
        finally
        {
            _routerOperationLock.Release();
        }
    }

    private async Task ResetRouterClientAsync()
    {
        await _connectionCts.CancelAsync();
        await _routerOperationLock.WaitAsync(_lifetimeCts.Token);
        try
        {
            DisposeRouterClient();
            ReplaceConnectionToken();
        }
        finally
        {
            _routerOperationLock.Release();
        }
    }

    private void ReplaceConnectionToken()
    {
        _connectionCts.Dispose();
        _connectionCts = new CancellationTokenSource();
    }

    private void DisposeRouterClient()
    {
        _client?.Dispose();
        _client = null;
        _clientEndpoint = null;
        _clientInterfaceId = null;
        _clientGateway = null;
        _clientProfileId = null;
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        if (_isShuttingDown || !IsHandleCreated || IsDisposed)
        {
            return;
        }

        var changeVersion = Interlocked.Increment(ref _networkChangeVersion);
        try
        {
            _connectionCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A concurrent reset replaced the token. Still queue this network
            // version so the new session is converged against the latest NLM state.
        }

        try
        {
            BeginInvoke(new Action<long>(ResetRouterClientAfterNetworkChange), changeVersion);
        }
        catch (InvalidOperationException)
        {
            // The form was disposed between the checks and BeginInvoke.
        }
    }

    private async void ResetRouterClientAfterNetworkChange(long changeVersion)
    {
        if (_isShuttingDown)
        {
            return;
        }

        try
        {
            MarkPolicyCacheStale();
            RefreshFlyout();
            await Task.Delay(NetworkChangeDebounce, _lifetimeCts.Token);
            if (changeVersion != Interlocked.Read(ref _networkChangeVersion))
            {
                return;
            }

            if (!await RefreshActiveProfileAfterNetworkChangeAsync(
                    changeVersion,
                    _lifetimeCts.Token))
            {
                return;
            }

            await ResetRouterClientAsync();
            if (changeVersion != Interlocked.Read(ref _networkChangeVersion))
            {
                try
                {
                    _connectionCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                return;
            }

            StartPolicyRefresh(showFailureNotification: false);
            if (_flyout.Visible)
            {
                // A device page opened during network convergence deferred its first read.
                // Resume it even if the profile ID stayed the same or the interface UI fails.
                if (_devices == null && NeedsDevices()) _ = RefreshDevicesAsync();
                await RefreshInterfacesAsync();
            }

            _logger.Info("Network configuration changed; router session and profile were refreshed.");
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to reset router client after a network change.", ex);
        }
    }

    private void HandleException(string title, Exception ex)
    {
        if (_isShuttingDown)
        {
            return;
        }

        switch (ex)
        {
            case KeeneticAuthException authEx:
                _logger.Error("Authentication failed.", authEx);
                ShowBalloon(title, UiText.AuthFailedMessage(authEx), ToolTipIcon.Error);
                break;
            case RouterProfileUnavailableException profileEx:
                _logger.Error("No router profile matches the current network.", profileEx);
                ShowBalloon(title, UiText.RouterProfileUnavailableMessage, ToolTipIcon.Warning);
                break;
            case RouterEndpointUnavailableException endpointEx:
                _logger.Error("Router endpoint or active interface unavailable.", endpointEx);
                ShowBalloon(title, UiText.RouterEndpointUnavailableMessage, ToolTipIcon.Error);
                break;
            case RouterConnectionChangedException changedEx:
                _logger.Error("Network changed during router request.", changedEx);
                ShowBalloon(title, UiText.RouterUnreachableMessage, ToolTipIcon.Warning);
                break;
            case TaskCanceledException canceledEx:
                _logger.Error("Request timed out.", canceledEx);
                ShowBalloon(title, UiText.RequestTimeoutMessage, ToolTipIcon.Warning);
                break;
            case HttpRequestException httpEx:
                _logger.Error("Router unreachable.", httpEx);
                ShowBalloon(title, UiText.RouterUnreachableMessage, ToolTipIcon.Error);
                break;
            case KeeneticRequestException requestEx:
                _logger.Error("Router API error.", requestEx);
                ShowBalloon(title, UiText.RouterApiErrorMessage, ToolTipIcon.Error);
                break;
            default:
                _logger.Error("Unexpected error.", ex);
                ShowBalloon(title, UiText.UnexpectedErrorMessage, ToolTipIcon.Error);
                break;
        }
    }

    internal static bool IsDefaultPolicy(string? policy)
    {
        return !string.IsNullOrWhiteSpace(policy) &&
               string.Equals(policy.Trim(), DefaultPolicyId, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ShowSettingsAsync()
    {
        if (_settingsForm is not null)
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }

            _settingsForm.Activate();
            return;
        }

        RouterNetworkBinding? currentNetwork = null;
        try
        {
            var snapshot = await _interfaceService.GetSnapshotAsync(ct: _lifetimeCts.Token);
            if (!string.IsNullOrWhiteSpace(snapshot.ActiveNetworkId))
            {
                currentNetwork = new RouterNetworkBinding
                {
                    NetworkId = snapshot.ActiveNetworkId,
                    NetworkName = snapshot.ActiveNetworkName ?? string.Empty
                };
            }
        }
        catch (OperationCanceledException) when (_isShuttingDown)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to identify the current Windows network for Settings.", ex);
        }

        // The network lookup yields to the UI thread. Another request can finish first.
        if (_isShuttingDown || _settingsForm != null)
        {
            return;
        }

        using var form = new SettingsForm(
            _xaml,
            _settings,
            currentNetwork,
            _updateService.CheckNowAsync,
            _logger,
            _usesPackageManagedUpdates)
        {
            StartPosition = FormStartPosition.CenterScreen
        };
        _settingsForm = form;

        try
        {
            var result = form.ShowDialog(this);
            if (result != DialogResult.OK)
            {
                return;
            }

            var candidate = form.ResultSettings;
            // A pin may have changed in the tray while the settings editor held a draft.
            foreach (var profile in candidate.Profiles)
            {
                if (_settings.FindProfile(profile.Id) is { } current)
                    profile.PinnedDevices = [.. current.PinnedDevices];
            }

            try
            {
                candidate.Save(_settingsPath);
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to save settings.", ex);
                ShowBalloon(UiText.SettingsTitle, UiText.SettingsSaveFailedMessage, ToolTipIcon.Error);
                return;
            }

            var previousAutoStart = _settings.AutoStart;
            _settings = candidate;
            _updateService.SetConfiguration(
                _settings.CheckForUpdatesAutomatically,
                _settings.UpdateChannel);

            // Editing the router URL or credentials retains the profile ID.
            // Do not offer the previous router's policy IDs after saving.
            _policyCache.Clear();
            MarkPolicyCacheStale();
            RefreshFlyout();
            try
            {
                await ResetRouterClientAsync();
                await RefreshActiveProfileAsync(_lifetimeCts.Token);
                StartPolicyRefresh(showFailureNotification: false);
            }
            catch (OperationCanceledException) when (_isShuttingDown)
            {
                return;
            }

            _logger.Info("Settings saved and router session reset.");

            if (previousAutoStart != _settings.AutoStart)
            {
                await ApplyAutoStartAsync(_settings.AutoStart, showNotification: true);
            }
        }
        finally
        {
            _settingsForm = null;
            TryApplyScheduledUpdate();
        }
    }

    private async Task ApplyAutoStartAsync(bool enabled, bool showNotification)
    {
        try
        {
            var result = await _autoStartService.EnsureEnabledAsync(enabled);
            if (result != AutoStartApplyResult.Applied)
            {
                _logger.Info($"Auto start request was rejected by Windows ({result}).");
                if (showNotification)
                {
                    ShowBalloon(
                        UiText.SettingsTitle,
                        UiText.AutoStartFailedMessage,
                        ToolTipIcon.Error);
                }

                return;
            }

            _logger.Info($"Auto start {(enabled ? "enabled" : "disabled")}.");

            if (showNotification)
            {
                var message = enabled ? UiText.AutoStartEnabledMessage : UiText.AutoStartDisabledMessage;
                ShowBalloon(UiText.SettingsTitle, message, ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to update auto start.", ex);
            if (showNotification)
            {
                ShowBalloon(UiText.SettingsTitle, UiText.AutoStartFailedMessage, ToolTipIcon.Error);
            }
        }
    }

    private void ShowAbout()
    {
        if (_aboutForm is not null)
        {
            if (_aboutForm.WindowState == FormWindowState.Minimized)
            {
                _aboutForm.WindowState = FormWindowState.Normal;
            }

            _aboutForm.Activate();
            return;
        }

        _aboutForm = new AboutForm(_xaml);
        _aboutForm.FormClosed += (_, _) =>
        {
            _aboutForm = null;
            TryApplyScheduledUpdate();
        };
        _aboutForm.Show(this);
    }

    private void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (_isShuttingDown || _resourcesDisposed)
        {
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = icon;
        _notifyIcon.ShowBalloonTip(3000);
    }

    private void ScheduleUpdateApply(Action applyUpdate)
    {
        if (_isShuttingDown || _resourcesDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(() =>
            {
                if (_isShuttingDown || _resourcesDisposed)
                {
                    return;
                }

                _scheduledUpdateApply = applyUpdate;
                TryApplyScheduledUpdate();
            }));
        }
        catch (InvalidOperationException) when (_isShuttingDown || IsDisposed)
        {
        }
    }

    private void TryApplyScheduledUpdate()
    {
        if (_scheduledUpdateApply is null ||
            _settingsForm is not null ||
            _aboutForm is not null ||
            _isShuttingDown ||
            _resourcesDisposed)
        {
            return;
        }

        var applyUpdate = _scheduledUpdateApply;
        _scheduledUpdateApply = null;
        try
        {
            applyUpdate();
            Close();
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to start the downloaded application update.", ex);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_resourcesDisposed)
        {
            _resourcesDisposed = true;
            _updateService.Dispose();
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            _notifyIcon.Visible = false;
            _notifyIcon.MouseClick -= OnNotifyIconMouseClick;
            _trayIconTimer.Dispose();
            _notifyIcon.Dispose();
            _trayIcons.Dispose();
            _flyout.Dispose();
            _policyFlyout.Dispose();
            DisposeRouterClient();
            _connectionCts.Dispose();
            _lifetimeCts.Dispose();
            _interfaceLoadLock.Dispose();
            _policyLoadLock.Dispose();
            _routerOperationLock.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed record PolicyRefreshResult(
        IReadOnlyList<PolicyInfo> Policies,
        string? CurrentPolicy);

}

internal sealed class RouterProfileUnavailableException : Exception
{
    public RouterProfileUnavailableException()
        : base("No router profile matches the current network.")
    {
    }
}

internal sealed class RouterEndpointUnavailableException : Exception
{
    public RouterEndpointUnavailableException()
        : base("Router address or active network interface is unavailable.")
    {
    }

    public RouterEndpointUnavailableException(string message)
        : base(message)
    {
    }

    public RouterEndpointUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

internal sealed class RouterConnectionChangedException : Exception
{
    public RouterConnectionChangedException()
    {
    }

    public RouterConnectionChangedException(string message)
        : base(message)
    {
    }

    public RouterConnectionChangedException(Exception innerException)
        : base("Network configuration changed during the router request.", innerException)
    {
    }

    public RouterConnectionChangedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
