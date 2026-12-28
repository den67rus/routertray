using System.Drawing;

namespace RouterTray.Tests;

public sealed class TrayDeviceMenuTests
{
    private const string Local = "02:00:00:00:00:01";
    private const string Tv = "02:00:00:00:00:02";
    private const string Phone = "02:00:00:00:00:03";

    private static TrayMenuState CreateState()
    {
        var home = new RouterProfile { Name = "Home" };
        var work = new RouterProfile { Name = "Office" };
        var settings = new AppSettings { Profiles = [home, work], SelectedProfileId = work.Id };
        return new TrayMenuState(settings, home.Id,
            new InterfaceSnapshot([], "wi-fi", Local.Replace(':', '-'), null, null, null), false,
            PolicyMenuSnapshot.FromRouter([new PolicyInfo("P1", "Work"), new PolicyInfo("P2", "Movie")], "P1"),
            Devices: new DeviceSnapshot([
                new(Local, "This PC", "192.168.1.1", "P1", true),
                new(Tv, "TV", "192.168.1.2", "P2", true),
                new(Phone, "Phone", "192.168.1.3", "", true)
            ]));
    }

    [Fact]
    public void HiddenSectionHasNoRowsOrDeviceCommandsAndLeavesPcMenuIntact()
    {
        var state = CreateState();
        state.ActiveProfile!.PinDevice(Tv, "TV");
        var row = Assert.Single(state.PinnedRows());
        var visible = new TrayMenuLayout(state, TrayCommand.Profiles, new Size(400, 600));
        state.Settings.ShowDevicesInTray = false;
        var hidden = new TrayMenuLayout(state, TrayCommand.Profiles, new Size(400, 600),
            page: new(TrayCommand.AllDevices, ""), navigationHeight: visible.Height);
        Assert.Null(hidden.Page);
        Assert.Empty(hidden.Pinned);
        Assert.Equal(TrayMenuLayout.DeviceSectionHeight + TrayMenuLayout.DeviceRowHeight, visible.Height - hidden.Height);
        Assert.Equal(visible.Choices, hidden.Choices);
        Assert.True(state.Header(TrayCommand.Policies).Enabled);
        Assert.Equal(UiText.TrayPolicy, state.Header(TrayCommand.Policies).Text);
        Assert.Equal("Work", state.Header(TrayCommand.Policies).Value);
        Assert.False(state.CanBrowse);
        Assert.Empty(state.DeviceRows());
        Assert.Null(state.ChangePin(row.PinCommand));
        Assert.Empty(state.DevicePolicies(row.Target));
        state.Settings.ShowDevicesInTray = true;
        Assert.Equal(row, Assert.Single(state.PinnedRows()));
    }

    [Theory]
    [InlineData((int)TrayCommand.Profiles, 1.0)]
    [InlineData((int)TrayCommand.None, 2.25)]
    [InlineData((int)TrayCommand.Interfaces, 1.5)]
    public void BrowsingDevicesPinsTheViewportUntilNextOpen(int sectionId, double scale)
    {
        var section = (TrayCommand)sectionId;
        var state = CreateState();
        var available = new Size(500, 640);
        var menu = new TrayMenuLayout(state, section, available);
        var target = new DeviceTarget(state.ProfileId!, Tv);
        var anchor = new Point(1860, 1040);
        var area = new Rectangle(0, 0, 1920, 1040);
        var expected = menu.Position(anchor, area, scale);
        state.ActiveProfile!.PinDevice(Tv, "TV");
        TrayItem?[] pages = [new(TrayCommand.AllDevices, ""),
            new(TrayCommand.Device, "TV", Target: target), null];
        foreach (var page in pages)
        {
            var layout = new TrayMenuLayout(state, section, available, page: page, navigationHeight: menu.Height);
            Assert.Equal(expected, layout.Position(anchor, area, scale));
        }
        Assert.Equal(menu.Height - TrayMenuLayout.DefaultHintHeight + TrayMenuLayout.DeviceRowHeight,
            new TrayMenuLayout(state, section, available).Height);
    }

    [Fact]
    public void HintIsReplacedByActiveProfilePinsAndReturnsAfterUnpinning()
    {
        var state = CreateState();
        var space = new Size(400, 700);
        TrayMenuLayout Layout(TrayMenuState current, bool dismissed = false) =>
            new(current, TrayCommand.Profiles, space, pinHintDismissed: dismissed, hintHeight: 87);
        var empty = Layout(state);
        Assert.True(empty.ShowPinHint);
        Assert.False(empty.CompactPinHint);
        Assert.False(Layout(state, true).ShowPinHint);
        Assert.Equal(87, empty.Height - Layout(state, true).Height);
        var row = state.DeviceRows().First(d => d.Target.MacAddress == Tv);
        var pinned = state with { Settings = state.ChangePin(row.PinCommand)! };
        var populated = Layout(pinned);
        Assert.False(populated.ShowPinHint);
        Assert.Equal(Layout(state, true).Height + TrayMenuLayout.DeviceRowHeight, populated.Height);
        Assert.True(Layout(pinned with { ProfileId = pinned.Settings.SelectedProfileId }).ShowPinHint);
        var unpin = Assert.Single(populated.Pinned).PinCommand;
        var unpinned = pinned with { Settings = pinned.ChangePin(unpin)! };
        Assert.True(Layout(unpinned).ShowPinHint);
        var onReturn = new TrayMenuLayout(unpinned, TrayCommand.Profiles, space, navigationHeight: populated.Height);
        Assert.True(onReturn.ShowPinHint);
        Assert.True(onReturn.CompactPinHint);
        Assert.Equal(populated.Height, onReturn.Height);
        Assert.False(Layout(state with { ProfileId = null }).ShowPinHint);
        state.Settings.ShowDevicesInTray = false;
        Assert.False(Layout(state).ShowPinHint);
    }

    [Fact]
    public void RefreshKeepsDevicePolicyRowsVisibleAndPreventsDuplicateWrites()
    {
        var state = CreateState();
        var target = new DeviceTarget(state.ProfileId!, Tv);
        var current = state.DevicePolicies(target).ToArray();
        foreach (var snapshot in new[] { state.Devices! with { Loading = true }, state.Devices! with { ApplyingMac = Tv } })
        {
            var waiting = state with { Devices = snapshot };
            Assert.Empty(waiting.DevicePolicies(target));
            Assert.Equal(current.Select(p => p with { Enabled = false }), waiting.DevicePolicies(target, includeDisabled: true));
        }
    }

    [Fact]
    public void PinUsesResolvedProfileAndDoesNotMutateTheSource()
    {
        var state = CreateState();
        var tv = state.DeviceRows().Single(r => r.Target.MacAddress == Tv);
        var pinned = state.ChangePin(tv.PinCommand)!;
        Assert.Empty(state.ActiveProfile!.PinnedDevices);
        Assert.Empty(pinned.SelectedProfile!.PinnedDevices);
        Assert.Equal(Tv, Assert.Single(pinned.FindProfile(state.ProfileId)!.PinnedDevices).MacAddress);
        var next = state with { Settings = pinned };
        var row = Assert.Single(next.PinnedRows());
        Assert.Equal("TV", row.Name);
        Assert.Equal("Movie", row.Policy);
        Assert.Equal(TrayCommand.Unpin, row.PinCommand.Command);
        Assert.Null(next.ChangePin(tv.PinCommand));
        Assert.Empty(next.ChangePin(row.PinCommand)!.FindProfile(state.ProfileId)!.PinnedDevices);

        var office = next with { ProfileId = pinned.SelectedProfileId, Devices = null };
        Assert.Empty(office.PinnedRows());
        Assert.Null(office.ChangePin(tv.PinCommand));
        Assert.Null(office.ChangePin(row.PinCommand));
        Assert.Empty(office.DevicePolicies(tv.Target));
        Assert.Equal(row, Assert.Single(next.PinnedRows()));
    }

    [Fact]
    public void SearchFindsNameIpAndMacAndExcludesLocalAdapter()
    {
        var state = CreateState();
        var rows = state.DeviceRows().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.DoesNotContain(rows, row => row.Target.MacAddress == Local);
        foreach (var term in new[] { " tv ", "192.168.1.2", "02-00-00-00-00-02", "020000000002" })
            Assert.Equal(Tv, Assert.Single(rows, row => row.Matches(term)).Target.MacAddress);
        Assert.Empty(state.DevicePolicies(new(state.ProfileId!, Local)));
        Assert.Null(state.ChangePin(new(TrayCommand.Pin, "", Target: new(state.ProfileId!, Local))));
    }

    [Fact]
    public void IndividualPoliciesNeverInheritThePcSelection()
    {
        var state = CreateState();
        var tv = new DeviceTarget(state.ProfileId!, Tv);
        var phone = new DeviceTarget(state.ProfileId!, Phone);
        var choices = state.DevicePolicies(tv).ToArray();
        Assert.All(choices, item => Assert.Equal(tv, item.Target));
        Assert.Equal("P2", Assert.Single(choices, item => item.Selected).Id);
        var reset = Assert.Single(state.DevicePolicies(phone), item => item.Selected);
        Assert.Null(reset.Id);
        Assert.Equal(TrayCommand.DevicePolicy, reset.Command);
        Assert.Equal("P1", Assert.Single(state.Choices(TrayCommand.Policies), p => p.Selected).Id);
        Assert.Equal("Work", state.Header(TrayCommand.Policies).Value);
        Assert.Equal(UiText.PolicyDefaultDisplay, state.DeviceRows().Single(r => r.Target == phone).Policy);
    }

    [Fact]
    public void DevicePolicies_UseIdsButDoNotGuessBetweenDuplicateNames()
    {
        var state = CreateState() with
        {
            Policies = PolicyMenuSnapshot.FromRouter([new("P1", "VPN"), new("P2", "VPN")], "P1"),
            Devices = new DeviceSnapshot([new(Tv, "TV", null, "P2", true), new(Phone, "Phone", null, "VPN", true)])
        };

        state.ActiveProfile!.PinDevice(Tv, "TV");
        var tv = Assert.Single(state.PinnedRows());
        var choices = state.DevicePolicies(tv.Target).ToArray();
        Assert.Equal("[P1] VPN", Assert.Single(choices, row => row.Id == "P1").Text);
        Assert.Equal("[P2] VPN", tv.Policy);
        var selected = Assert.Single(choices, row => row.Selected);
        Assert.Equal("P2", selected.Id);
        Assert.Equal(tv.Policy, selected.Text);
        Assert.DoesNotContain(state.DevicePolicies(new(state.ProfileId!, Phone)), row => row.Selected);
        Assert.Equal("[P1] VPN", state.Header(TrayCommand.Policies).Value);
        Assert.Equal(choices.Select(row => row.Text), state.Choices(TrayCommand.Policies).Select(row => row.Text));
    }

    [Fact]
    public void PolicyNamedLikeDefaultIsDistinctFromTheResetCommand()
    {
        var state = CreateState() with
        {
            Policies = PolicyMenuSnapshot.FromRouter([new("P2", UiText.PolicyDefaultDisplay)], "default")
        };
        var tv = state.DeviceRows().Single(row => row.Target.MacAddress == Tv);
        var choices = state.DevicePolicies(tv.Target).ToArray();
        Assert.Equal(UiText.PolicyDefaultDisplay, Assert.Single(choices, row => row.Id == null).Text);
        Assert.Equal($"[P2] {UiText.PolicyDefaultDisplay}", tv.Policy);
        Assert.Equal(tv.Policy, Assert.Single(choices, row => row.Selected).Text);
        Assert.Equal(TrayCommand.DefaultPolicy, Assert.Single(state.Choices(TrayCommand.Policies), row => row.Selected).Command);
    }

    [Fact]
    public void BlockedMissingAndStaleDevicesCannotReceiveActions()
    {
        var state = CreateState();
        state.ActiveProfile!.PinDevice(Tv, "Screen");
        var target = new DeviceTarget(state.ProfileId!, Tv);
        var unavailable = state with { Devices = new DeviceSnapshot([]) };
        var row = Assert.Single(unavailable.PinnedRows());
        Assert.Equal("Screen", row.Name);
        Assert.Equal(UiText.TrayDeviceMissing, row.Policy);
        Assert.NotNull(unavailable.ChangePin(row.PinCommand));
        Assert.Empty(unavailable.DevicePolicies(target));
        var blocked = state with { Devices = new DeviceSnapshot([new(Tv, "TV", null, "", false)]) };
        Assert.Equal(UiText.TrayDeviceBlocked, Assert.Single(blocked.PinnedRows()).Policy);
        Assert.Empty(blocked.DevicePolicies(target));
        Assert.Empty((state with { ApplyingProfile = true }).DevicePolicies(target));
        var stale = state with { Devices = state.Devices! with { Failed = true } };
        Assert.Empty(stale.DevicePolicies(target, includeDisabled: true));
        Assert.NotNull(stale.ChangePin(row.PinCommand));
    }

    [Fact]
    public void UnknownPolicyIsNotMarkedAsDefault()
    {
        var state = CreateState() with { Devices = new DeviceSnapshot([new(Tv, "TV", null, null, null)]) };
        var row = Assert.Single(state.DeviceRows());
        Assert.Equal(UiText.TrayPolicyUnknown, row.Policy);
        Assert.DoesNotContain(state.DevicePolicies(row.Target), p => p.Selected);
    }

    [Fact]
    public void LongPinnedListDoesNotHideChoicesOrExceedWorkingArea()
    {
        var state = CreateState();
        for (int i = 0; i < 30; i++) state.ActiveProfile!.PinDevice($"02:01:02:03:04:{i:X2}", "Device");
        var layout = new TrayMenuLayout(state, TrayCommand.Profiles, new Size(360, 310), profilePickerOpen: true);
        Assert.Equal(30, layout.Pinned.Count);
        Assert.Equal(310, layout.Height);
        Assert.Equal(2 * TrayMenuLayout.RowHeight, layout.ListHeight);
        Assert.Equal(2, layout.Choices.Count);
    }
}
