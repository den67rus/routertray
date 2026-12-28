namespace RouterTray.Tests;

public sealed class PinnedDevicesTests : IDisposable
{
    private const string Tv = "02:AA:BB:CC:DD:01";
    private const string Phone = "02:AA:BB:CC:DD:02";
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void PinAndUnpinUseNormalizedMacRatherThanName()
    {
        var profile = new RouterProfile();
        Assert.True(profile.PinDevice("02-aa-bb-cc-dd-01", "  TV  "));
        Assert.True(profile.IsDevicePinned("02aa.bbcc.dd01"));
        Assert.False(profile.PinDevice(Tv, "Renamed"));
        Assert.Equal(new PinnedDevice(Tv, "TV"), Assert.Single(profile.PinnedDevices));

        Assert.True(profile.PinDevice(Phone, "TV"));
        Assert.True(profile.UnpinDevice("02aabbccdd01"));
        Assert.False(profile.UnpinDevice(Tv));
        Assert.False(profile.IsDevicePinned(Tv));
        Assert.Equal(Phone, Assert.Single(profile.PinnedDevices).MacAddress);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a MAC")]
    [InlineData("00:00:00:00:00:00")]
    [InlineData("FF:FF:FF:FF:FF:FF")]
    public void InvalidAddressCannotModifyPins(string invalid)
    {
        var profile = new RouterProfile();
        Assert.True(profile.PinDevice(Tv, "TV"));
        Assert.False(profile.PinDevice(invalid, "TV"));
        Assert.False(profile.IsDevicePinned(invalid));
        Assert.False(profile.UnpinDevice(invalid));
        Assert.Equal(Tv, Assert.Single(profile.PinnedDevices).MacAddress);
    }

    [Fact]
    public void SaveAndLoadPreserveOrderAndKeepPinsSeparateByProfile()
    {
        var settings = new AppSettings();
        var home = settings.SelectedProfile!;
        var office = new RouterProfile { Name = "Office" };
        settings.Profiles.Add(office);
        home.PinDevice(Phone, "Phone");
        home.PinDevice(Tv, "Телевизор");
        office.PinDevice(Tv, "Projector");
        settings.Save(_path, createBackup: false);

        var loaded = AppSettings.Load(_path);
        Assert.Equal(new[] { new PinnedDevice(Phone, "Phone"), new PinnedDevice(Tv, "Телевизор") },
            loaded.FindProfile(home.Id)!.PinnedDevices);
        var other = loaded.FindProfile(office.Id)!;
        Assert.Equal(new PinnedDevice(Tv, "Projector"), Assert.Single(other.PinnedDevices));
        Assert.True(other.UnpinDevice(Tv));
        loaded.Save(_path, createBackup: false);
        Assert.Empty(AppSettings.Load(_path).FindProfile(office.Id)!.PinnedDevices);
    }

    [Fact]
    public void SettingsSessionKeepsPinsIsolatedAcrossClonesAndNewProfiles()
    {
        var settings = new AppSettings();
        settings.SelectedProfile!.PinDevice(Tv, "TV");
        var session = new SettingsSession(settings, null);
        session.Editing.Name = "Renamed";
        Assert.True(session.Editing.IsDevicePinned(Tv));
        session.StartDraft();
        Assert.Empty(session.Editing.PinnedDevices);
        session.CancelDraft();
        Assert.True(session.Editing.UnpinDevice(Tv));
        Assert.True(settings.SelectedProfile.IsDevicePinned(Tv));
    }

    [Fact]
    public void LoadIgnoresDamagedPinsAndKeepsFirstValidOccurrence()
    {
        File.WriteAllText(_path, $$"""
            {
              "Profiles": [
                {
                  "Id": "{{Guid.NewGuid()}}", "Name": "Home",
                  "PinnedDevices": [
                    null, false, {}, { "MacAddress": 7 }, { "MacAddress": "invalid" },
                    { "macAddress": "02-aa-bb-cc-dd-01", "name": " TV " },
                    { "MacAddress": "{{Tv}}", "Name": "Duplicate" },
                    { "MacAddress": "{{Phone}}", "Name": null }
                  ]
                },
                { "Id": "{{Guid.NewGuid()}}", "Name": "Office", "PinnedDevices": {} },
                { "Id": "{{Guid.NewGuid()}}", "Name": "Legacy" }
              ]
            }
            """);

        var settings = AppSettings.Load(_path);
        Assert.Equal(new[] { new PinnedDevice(Tv, "TV"), new PinnedDevice(Phone, Phone) },
            settings.Profiles[0].PinnedDevices);
        Assert.Empty(settings.Profiles[1].PinnedDevices);
        Assert.Empty(settings.Profiles[2].PinnedDevices);
    }
}
