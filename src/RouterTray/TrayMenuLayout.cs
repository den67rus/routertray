namespace RouterTray;

internal enum TrayCommand
{
    None, Profiles, ProfilePicker, Interfaces, Policies, AutomaticProfile, Profile, Interface,
    DefaultPolicy, Policy, Settings, About, Exit,
    AllDevices, DismissPinHint, Device, Pin, Unpin, DevicePolicy, RefreshDevices, Back
}

internal enum TrayGlyph
{
    Router, Wireless, Wired, Policy, Settings, Exit, About
}

internal sealed record TrayItem(
    TrayCommand Command, string Text, string? Id = null, bool Selected = false, bool Enabled = true,
    string? Value = null, TrayGlyph? Glyph = null, DeviceTarget? Target = null)
{
    public bool IsSection => Command is TrayCommand.Profiles or TrayCommand.Interfaces or TrayCommand.Policies;
    public bool IsFooter => Command is TrayCommand.Settings or TrayCommand.About or TrayCommand.Exit;
    public string Caption => string.IsNullOrEmpty(Value) ? Text : $"{Text} — {Value}";
}

internal sealed partial record TrayMenuState(
    AppSettings Settings, string? ProfileId, InterfaceSnapshot? Interfaces, bool InterfaceError,
    PolicyMenuSnapshot Policies, bool ApplyingProfile = false, DeviceSnapshot? Devices = null)
{
    public RouterProfile? ActiveProfile => Settings.FindProfile(ProfileId);

    public TrayItem Header(TrayCommand section)
    {
        var adapter = Interfaces?.Interfaces.FirstOrDefault(i => i.IsActive);
        var policy = Policies.IsDefaultSelected ? UiText.PolicyDefaultDisplay :
            Policies.Policies.FirstOrDefault(p => p.IsSelected)?.DisplayName;
        return section switch
        {
            TrayCommand.Profiles => new(section, UiText.MenuProfiles, Glyph: TrayGlyph.Router),
            TrayCommand.Interfaces => new(section, UiText.TrayInterface, Enabled: ActiveProfile != null && !ApplyingProfile,
                Value: ActiveProfile == null ? "—" : adapter?.Name ?? (Interfaces == null && !InterfaceError ? "…" : "—"),
                Glyph: adapter?.IsEthernet == true ? TrayGlyph.Wired : TrayGlyph.Wireless),
            TrayCommand.Policies => new(section, ShowDeviceSection ? UiText.TrayPcPolicy : UiText.TrayPolicy,
                Enabled: ActiveProfile != null && !ApplyingProfile,
                Value: ActiveProfile == null ? "—" : policy ?? (Policies.State == PolicyMenuLoadState.Loading ? "…" : "—"),
                Glyph: TrayGlyph.Policy),
            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
    }

    public IEnumerable<TrayItem> Choices(TrayCommand section)
    {
        static TrayItem Message(string text) => new(TrayCommand.None, text, Enabled: false);
        switch (section)
        {
            case TrayCommand.Profiles:
                if (ActiveProfile == null)
                {
                    yield return Message(UiText.ProfilesNoneActive);
                }

                foreach (var profile in Settings.Profiles)
                {
                    yield return new(TrayCommand.Profile, profile.Name, profile.Id,
                        string.Equals(profile.Id, ProfileId, StringComparison.OrdinalIgnoreCase), !ApplyingProfile);
                }
                break;

            case TrayCommand.Interfaces when ActiveProfile is { } profile:
                yield return new(TrayCommand.Interface, UiText.InterfacesAutomatic, string.Empty,
                    string.IsNullOrWhiteSpace(profile.PreferredInterfaceId));
                if (Interfaces == null || Interfaces.Interfaces.Count == 0)
                {
                    yield return Message(InterfaceError ? UiText.InterfacesLoadFailedMenu :
                        Interfaces == null ? UiText.Loading : UiText.InterfacesNone);
                    break;
                }

                foreach (var adapter in Interfaces.Interfaces)
                {
                    yield return new(TrayCommand.Interface, $"{adapter.Name} ({adapter.MacAddress})",
                        adapter.Id, string.Equals(profile.PreferredInterfaceId, adapter.Id,
                            StringComparison.OrdinalIgnoreCase), adapter.IsUp);
                }
                break;

            case TrayCommand.Policies when ActiveProfile != null:
                yield return new(TrayCommand.DefaultPolicy, UiText.PolicyDefaultDisplay,
                    Selected: Policies.IsDefaultSelected);
                if (Policies.Policies.Count == 0)
                {
                    yield return Message(Policies.State switch
                    {
                        PolicyMenuLoadState.Loading => UiText.Loading,
                        PolicyMenuLoadState.Failed => UiText.PoliciesLoadFailedMenu,
                        _ => UiText.PoliciesNone
                    });
                }

                foreach (var policy in Policies.Policies)
                {
                    yield return new(TrayCommand.Policy, policy.DisplayName, policy.Id, policy.IsSelected);
                }
                break;
        }
    }

    public AppSettings? SelectProfile(TrayItem item)
    {
        var automatic = item.Command == TrayCommand.AutomaticProfile && !Settings.AutomaticProfileSelection;
        var id = item.Command == TrayCommand.Profile ? item.Id : ProfileId;
        if (!automatic && Settings.FindProfile(id) == null)
        {
            return null;
        }

        var candidate = Settings.Clone();
        candidate.AutomaticProfileSelection = automatic;
        if (!automatic)
        {
            candidate.SelectedProfileId = id!;
        }
        return candidate;
    }
}

// Dimensions are in effective pixels. The island owns item layout, focus and scrolling.
internal sealed class TrayMenuLayout
{
    public const int Gap = 12;
    public const int RowHeight = 30;
    public const int DeviceRowHeight = 34;
    public const int DeviceSectionHeight = 52;
    public const int ProfileSummaryHeight = 48;
    public const int DefaultHintHeight = 76;
    // Fixed header, dividers, network rows and footer. Optional rows are added below.
    public const int BaseHeight = 46 + 8 + 34 + 34 + 8 + 48;
    public int Width { get; }
    public int Height { get; }
    public int ListHeight { get; }
    public TrayCommand Expanded { get; }
    public IReadOnlyList<TrayItem> Choices { get; }
    public TrayItem Automatic { get; }
    public TrayItem? ProfileSummary { get; }
    public bool ShowProfileChoices { get; }
    public bool ShowPinHint { get; }
    public bool CompactPinHint { get; }
    public TrayItem? Page { get; }
    public IReadOnlyList<DeviceRow> Pinned { get; }

    public static TrayItem[] Footer =>
    [
        new(TrayCommand.Settings, UiText.MenuSettings, Glyph: TrayGlyph.Settings),
        new(TrayCommand.About, UiText.MenuAbout, Glyph: TrayGlyph.About),
        new(TrayCommand.Exit, UiText.MenuExit, Glyph: TrayGlyph.Exit)
    ];

    public TrayMenuLayout(TrayMenuState state, TrayCommand expanded, Size available, int preferredWidth = 360,
        TrayItem? page = null, int? navigationHeight = null, bool profilePickerOpen = false,
        bool pinHintDismissed = false, int hintHeight = DefaultHintHeight)
    {
        Page = state.CanBrowse ? page : null;
        Pinned = state.PinnedRows().ToArray();
        Expanded = expanded != TrayCommand.None && !state.Header(expanded).Enabled
            ? TrayCommand.Profiles : expanded;
        if (Expanded == TrayCommand.Profiles && state.ActiveProfile is { } profile)
        {
            ProfileSummary = new(TrayCommand.ProfilePicker, profile.Name, Enabled: !state.ApplyingProfile,
                Value: state.Settings.AutomaticProfileSelection ? UiText.ProfilesAutomatic : UiText.ProfilesManual);
        }
        ShowProfileChoices = Expanded == TrayCommand.Profiles && (ProfileSummary == null || profilePickerOpen);
        Choices = ProfileSummary != null && !ShowProfileChoices ? [] : state.Choices(Expanded).ToArray();
        ShowPinHint = state.ShowDeviceSection && Pinned.Count == 0 && !pinHintDismissed;
        Automatic = new(TrayCommand.AutomaticProfile, UiText.ProfilesAutomatic,
            Selected: state.Settings.AutomaticProfileSelection,
            Enabled: !state.ApplyingProfile && (!state.Settings.AutomaticProfileSelection || state.ActiveProfile != null));

        Width = Math.Min(preferredWidth, available.Width);
        int fixedHeight = BaseHeight + (ProfileSummary == null ? 0 : ProfileSummaryHeight);
        fixedHeight += Expanded switch
        {
            TrayCommand.Profiles when ShowProfileChoices => 46,
            TrayCommand.Interfaces or TrayCommand.Policies => 12,
            _ => 0
        };
        int devices = state.ShowDeviceSection
            ? DeviceSectionHeight + (ShowPinHint ? hintHeight : Pinned.Count * DeviceRowHeight)
            : 0;
        int room = Math.Max(0, available.Height - fixedHeight - devices);
        // Keep the active section usable on small screens. The surrounding menu can scroll
        // independently of a long list of profiles, while the footer stays in place.
        ListHeight = Math.Min(Choices.Count, Math.Max(3, room / RowHeight)) * RowHeight;
        int contentHeight = fixedHeight + ListHeight + devices;
        int height = state.CanBrowse && navigationHeight.HasValue ? navigationHeight.Value : contentHeight;
        Height = Math.Min(height, available.Height);
        // Returning after unpinning the last shortcut can leave just one row for the hint.
        CompactPinHint = ShowPinHint && navigationHeight.HasValue && Height < contentHeight;
    }

    // WinUI opens on the roomier side of the anchor. The cursor may be on a
    // taskbar outside the working area or inside the expanded tray overflow.
    public static Size AvailableSize(Point anchor, Rectangle area, double scale)
    {
        int y = Math.Clamp(anchor.Y, area.Top, area.Bottom);
        int room = Math.Max(y - area.Top, area.Bottom - y);
        return new Size(Math.Max(1, (int)(area.Width / scale) - 2 * Gap),
            Math.Max(1, (int)(room / scale) - 2 * Gap));
    }

    public Rectangle Position(Point anchor, Rectangle area, double scale)
    {
        int width = (int)Math.Ceiling(Width * scale);
        int height = (int)Math.Ceiling(Height * scale);
        int gap = (int)Math.Round(Gap * scale);
        int x = anchor.X - width / 2;
        int y = anchor.Y >= area.Top + area.Height / 2 ? anchor.Y - height - gap : anchor.Y + gap;
        return new Rectangle(
            Math.Clamp(x, area.Left + gap, Math.Max(area.Left + gap, area.Right - width - gap)),
            Math.Clamp(y, area.Top + gap, Math.Max(area.Top + gap, area.Bottom - height - gap)),
            width, height);
    }
}
