using System.Drawing;
using System.Xml.Linq;

namespace RouterTray.Tests;

public sealed class TrayMenuTests
{
    private static readonly Size Available = new(520, 420);

    private static TrayMenuState CreateState()
    {
        var settings = new AppSettings
        {
            Profiles = [new() { Name = "Home" }, new() { Name = "Office" }],
            AutomaticProfileSelection = true
        };
        settings.SelectedProfileId = settings.Profiles[0].Id;
        return new(settings, settings.Profiles[1].Id, null, false, PolicyMenuSnapshot.Loading);
    }

    [Fact]
    public void AutomaticToggle_PinsActiveProfileAndCanReenableAutomaticSelection()
    {
        var state = CreateState();
        var menu = new TrayMenuLayout(state, TrayCommand.Profiles, Available, profilePickerOpen: true);
        var toggle = menu.Automatic;
        Assert.True(toggle.Enabled);
        Assert.True(toggle.Selected);
        Assert.Equal(state.ProfileId, Assert.Single(menu.Choices, item => item.Selected).Id);

        var pinned = state.SelectProfile(toggle);
        Assert.NotNull(pinned);
        Assert.False(pinned.AutomaticProfileSelection);
        Assert.Equal(state.ProfileId, pinned.SelectedProfileId);
        Assert.True(state.Settings.AutomaticProfileSelection);
        Assert.NotEqual(state.ProfileId, state.Settings.SelectedProfileId);

        var manual = state with { Settings = pinned };
        var manualMenu = new TrayMenuLayout(manual, TrayCommand.Profiles, Available);
        Assert.False(manualMenu.Automatic.Selected);
        var automatic = manual.SelectProfile(manualMenu.Automatic);
        Assert.NotNull(automatic);
        Assert.True(automatic.AutomaticProfileSelection);
        Assert.False(pinned.AutomaticProfileSelection);
    }

    [Fact]
    public void ProfileSummaryUsesTheResolvedProfileAndExpandsOnDemand()
    {
        var state = CreateState();
        var compact = new TrayMenuLayout(state, TrayCommand.Profiles, Available);
        Assert.Equal(TrayCommand.ProfilePicker, compact.ProfileSummary!.Command);
        Assert.Equal("Office", compact.ProfileSummary.Text);
        Assert.Equal(UiText.ProfilesAutomatic, compact.ProfileSummary.Value);
        Assert.False(compact.ShowProfileChoices);
        Assert.Empty(compact.Choices);
        var expanded = new TrayMenuLayout(state, TrayCommand.Profiles, Available, profilePickerOpen: true);
        Assert.True(expanded.ShowProfileChoices);
        Assert.Equal(state.ProfileId, Assert.Single(expanded.Choices, c => c.Selected).Id);
        var manual = state with { Settings = state.SelectProfile(expanded.Automatic)! };
        Assert.Equal(UiText.ProfilesManual, new TrayMenuLayout(manual, TrayCommand.Profiles, Available).ProfileSummary!.Value);
        Assert.Null(new TrayMenuLayout(state, TrayCommand.None, Available).ProfileSummary);
    }

    [Fact]
    public void NoMatchingProfile_DisablesNetworkActionsButAllowsExplicitSelection()
    {
        var state = CreateState() with { ProfileId = null };
        var menu = new TrayMenuLayout(state, TrayCommand.Policies, Available);

        Assert.Equal(TrayCommand.Profiles, menu.Expanded);
        Assert.True(menu.ShowProfileChoices);
        Assert.Null(menu.ProfileSummary);
        Assert.False(menu.Automatic.Enabled);
        Assert.Null(state.SelectProfile(menu.Automatic));
        Assert.False(state.Header(TrayCommand.Interfaces).Enabled);
        Assert.False(state.Header(TrayCommand.Policies).Enabled);
        Assert.Contains(menu.Choices, item => item.Text == UiText.ProfilesNoneActive && !item.Enabled);
        var profile = menu.Choices.First(item => item.Command == TrayCommand.Profile);
        var manual = state.SelectProfile(profile);
        Assert.NotNull(manual);
        Assert.False(manual.AutomaticProfileSelection);
        Assert.Equal(profile.Id, manual.SelectedProfileId);
    }

    [Theory]
    [InlineData("Policy1")]
    [InlineData("default")]
    [InlineData(null)]
    public void PolicySummary_ReflectsSelectionWithoutTreatingUnknownAsDefault(string? current)
    {
        var state = CreateState() with
        {
            Policies = PolicyMenuSnapshot.FromRouter([new PolicyInfo("Policy1", "VPN")], current)
        };
        var choices = state.Choices(TrayCommand.Policies);
        if (current == null)
        {
            Assert.Equal("—", state.Header(TrayCommand.Policies).Value);
            Assert.DoesNotContain(choices, item => item.Selected);
            return;
        }

        var name = current == "default" ? UiText.PolicyDefaultDisplay : "VPN";
        Assert.Equal(name, state.Header(TrayCommand.Policies).Value);
        Assert.Equal(name, Assert.Single(choices, item => item.Selected).Text);
    }

    [Fact]
    public void AutomaticInterface_DoesNotCheckNetworkMatchAsAManualPreference()
    {
        // A network match is passed to GetSnapshotAsync as its preferred interface.
        var match = new NetworkInterfaceInfo("wifi", "Wi-Fi", "", "00:01", null, null, null,
            IsUp: true, IsActive: true, IsPreferred: true, IsWireless: true);
        var state = CreateState() with
        {
            Interfaces = new InterfaceSnapshot([match], match.Id, match.MacAddress, null, null, null)
        };

        var selected = Assert.Single(state.Choices(TrayCommand.Interfaces), item => item.Selected);
        Assert.Equal(UiText.InterfacesAutomatic, selected.Text);
        Assert.Equal(match.Name, state.Header(TrayCommand.Interfaces).Value);
    }

    [Fact]
    public void InterfaceSummary_ShowsActiveAdapterWhenPreferredAdapterIsOffline()
    {
        var offline = new NetworkInterfaceInfo("wifi", "Wi-Fi", "", "00:01", null, null, null,
            IsUp: false, IsActive: false, IsPreferred: true, IsWireless: true);
        var active = new NetworkInterfaceInfo("lan", "Ethernet", "", "00:02", null, null, null,
            IsUp: true, IsActive: true, IsPreferred: false, IsEthernet: true);
        var state = CreateState() with
        {
            Interfaces = new InterfaceSnapshot([offline, active], active.Id, active.MacAddress, null, null, null)
        };
        state.ActiveProfile!.PreferredInterfaceId = offline.Id;

        var header = state.Header(TrayCommand.Interfaces);
        Assert.Equal(active.Name, header.Value);
        Assert.Equal(TrayGlyph.Wired, header.Glyph);
        var preferred = Assert.Single(state.Choices(TrayCommand.Interfaces), item => item.Selected);
        Assert.Equal(offline.Id, preferred.Id);
        Assert.False(preferred.Enabled);
    }

    [Fact]
    public void ProfileChange_BlocksDependentActionsUntilResolved()
    {
        var state = CreateState() with { ApplyingProfile = true };
        var layout = new TrayMenuLayout(state, TrayCommand.Interfaces, Available, profilePickerOpen: true);
        Assert.Equal(TrayCommand.Profiles, layout.Expanded);
        Assert.False(layout.ProfileSummary!.Enabled);
        Assert.NotEmpty(layout.Choices);
        Assert.False(layout.Automatic.Enabled);
        Assert.False(state.Header(TrayCommand.Interfaces).Enabled);
        Assert.False(state.Header(TrayCommand.Policies).Enabled);
        Assert.All(layout.Choices, item => Assert.False(item.Enabled));
        Assert.All(TrayMenuLayout.Footer, item => Assert.True(item.Enabled));
    }

    [Fact]
    public void LongProfileList_LimitsViewportToWholeRowsAndRetainsEveryChoiceForScrolling()
    {
        var state = CreateState();
        state.Settings.Profiles.InsertRange(0, Enumerable.Range(1, 30).Select(i => new RouterProfile { Name = $"P{i}" }));
        var layout = new TrayMenuLayout(state, TrayCommand.Profiles, new Size(320, 510), profilePickerOpen: true);
        Assert.Equal(320, layout.Width);
        Assert.Equal(90, layout.ListHeight);
        Assert.Equal(490, layout.Height);
        Assert.Equal(state.Settings.Profiles.Select(p => p.Id), layout.Choices.Select(item => item.Id));
        Assert.Equal(state.ProfileId, Assert.Single(layout.Choices, item => item.Selected).Id);
    }

    [Fact]
    public void Layout_OnlyReservesListSpaceForTheExpandedSection()
    {
        var state = CreateState();
        var collapsed = new TrayMenuLayout(state, TrayCommand.None, Available);
        Assert.Empty(collapsed.Choices);
        Assert.Equal(0, collapsed.ListHeight);
        Assert.Equal(TrayMenuLayout.BaseHeight + TrayMenuLayout.DeviceSectionHeight + TrayMenuLayout.DefaultHintHeight,
            collapsed.Height);
        foreach (var section in new[] { TrayCommand.Profiles, TrayCommand.Interfaces, TrayCommand.Policies })
        {
            var layout = new TrayMenuLayout(state, section, new Size(520, 560), profilePickerOpen: true);
            Assert.Equal(section, layout.Expanded);
            Assert.Equal(state.Choices(section), layout.Choices);
            Assert.Equal(30 * layout.Choices.Count, layout.ListHeight);
            int extra = section == TrayCommand.Profiles ? TrayMenuLayout.ProfileSummaryHeight + 46 : 12;
            Assert.Equal(collapsed.Height + extra + layout.ListHeight, layout.Height);
        }
    }

    [Fact]
    public void PolicyMenuItem_InheritsTextSizeAndCanGrowWithSystemText()
    {
        using var stream = typeof(TrayMenuLayout).Assembly.GetManifestResourceStream("RouterTray.PolicyMenuItem.xaml");
        Assert.NotNull(stream);
        var template = XDocument.Load(stream);
        var row = Assert.Single(template.Root!.Elements());
        Assert.Null(row.Attribute("Height"));
        var label = Assert.Single(row.Elements(), e => e.Name.LocalName == "TextBlock");
        Assert.Equal("{TemplateBinding Text}", (string?)label.Attribute("Text"));
        Assert.Null(label.Attribute("FontSize"));
        Assert.Null(label.Attribute("Height"));
    }

    [Fact]
    public void EmbeddedFooter_ConnectsEveryLabeledButtonToItsCommand()
    {
        using var stream = typeof(TrayMenuLayout).Assembly.GetManifestResourceStream("RouterTray.TrayMenu.xaml");
        Assert.NotNull(stream);
        var menu = XDocument.Load(stream);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var footer = menu.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "Footer");
        var buttons = footer.Elements().Where(e => e.Name.LocalName == "Button")
            .OrderBy(e => (int?)e.Attribute("Grid.Column") ?? 0).ToArray();
        var commands = TrayMenuLayout.Footer;
        Assert.Equal([UiText.MenuSettings, UiText.MenuAbout, UiText.MenuExit], commands.Select(item => item.Text));
        Assert.Equal(commands.Select(item => item.Command.ToString()),
            buttons.Select(button => (string?)button.Attribute(x + "Name")));
        foreach (var button in buttons)
        {
            var label = button.Descendants().Single(e => e.Name.LocalName == "TextBlock");
            Assert.Equal(button.Attribute(x + "Name")!.Value + "Label", label.Attribute(x + "Name")?.Value);
        }
    }

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(1.5, 420)]
    [InlineData(2.25, 975)]
    [InlineData(2.25, 1120)]
    [InlineData(1.5, -32)]
    public void Flyout_ReservesRoomForExpandedContentOnTheTraySide(double scale, int anchorY)
    {
        var area = new Rectangle(-1920, -120, 1920, 1080);
        var anchor = new Point(area.Right - 1, area.Top + anchorY);
        var available = TrayMenuLayout.AvailableSize(anchor, area, scale);
        int y = Math.Clamp(anchor.Y, area.Top, area.Bottom);
        int space = Math.Max(area.Bottom - y, y - area.Top);
        Assert.Equal((int)(space / scale) - 2 * TrayMenuLayout.Gap, available.Height);

        var state = CreateState();
        state.Settings.Profiles.AddRange(Enumerable.Range(1, 60).Select(i => new RouterProfile { Name = $"P{i}" }));
        var layout = new TrayMenuLayout(state, TrayCommand.Profiles, available, profilePickerOpen: true);
        var popup = layout.Position(anchor, area, scale);
        Assert.True(area.Contains(popup));
        Assert.True(popup.Bottom < y || popup.Top > y);
        Assert.True(layout.ListHeight < layout.Choices.Count * TrayMenuLayout.RowHeight);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1040, 1.0)]
    [InlineData(-3456, -200, 3456, 2052, 2.25)]
    public void Position_KeepsPopupInsideMonitorAndScalesTaskbarGap(
        int x, int y, int width, int height, double scale)
    {
        var area = new Rectangle(x, y, width, height);
        var layout = new TrayMenuLayout(CreateState(), TrayCommand.Profiles, Available);
        int gap = (int)(12 * scale);
        foreach (var anchorX in new[] { area.Left, area.Right })
        {
            var above = layout.Position(new Point(anchorX, area.Bottom), area, scale);
            var below = layout.Position(new Point(anchorX, area.Top), area, scale);
            Assert.True(area.Contains(above));
            Assert.True(area.Contains(below));
            Assert.Equal(area.Bottom - gap, above.Bottom);
            Assert.Equal(area.Top + gap, below.Top);
            Assert.Equal((int)(360 * scale), above.Width);
            Assert.Equal(above.Size, below.Size);
        }
    }
}
