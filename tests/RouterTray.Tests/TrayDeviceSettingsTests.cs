using System.Text.Json;

namespace RouterTray.Tests;

public sealed class TrayDeviceSettingsTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData("""{"RouterUrl":"http://192.168.1.1/"}""")]
    [InlineData("""{"Profiles":[{"Id":"dfd9b44c-0ae9-42b2-a578-e15f11491c2f","Name":"Home"}]}""")]
    public void MissingPreferenceInOlderSettingsShowsDevices(string json)
    {
        File.WriteAllText(_path, json);
        Assert.True(AppSettings.Load(_path).ShowDevicesInTray);
    }

    [Fact]
    public void HidingAndRestoringDevicesPreservesPinsForEveryProfile()
    {
        var settings = new AppSettings();
        var home = settings.SelectedProfile!;
        var office = new RouterProfile { Name = "Office" };
        settings.Profiles.Add(office);
        home.PinDevice("02:11:22:33:44:55", "TV");
        home.PinDevice("02:11:22:33:44:66", "Phone");
        office.PinDevice("02:11:22:33:44:77", "Printer");
        var homePins = home.PinnedDevices.ToArray();
        var officePins = office.PinnedDevices.ToArray();

        foreach (var visible in new[] { false, true })
        {
            settings.ShowDevicesInTray = visible;
            settings.Save(_path, createBackup: false);
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            var root = document.RootElement;
            Assert.Equal(visible, root.GetProperty("ShowDevicesInTray").GetBoolean());
            Assert.All(root.GetProperty("Profiles").EnumerateArray(),
                profile => Assert.False(profile.TryGetProperty("ShowDevicesInTray", out _)));

            settings = AppSettings.Load(_path);
            Assert.Equal(visible, settings.ShowDevicesInTray);
            Assert.Equal(homePins, settings.FindProfile(home.Id)!.PinnedDevices);
            Assert.Equal(officePins, settings.FindProfile(office.Id)!.PinnedDevices);
        }
    }

    [Fact]
    public void SettingsSessionKeepsVisibilityThroughWizardWithoutChangingSource()
    {
        var original = new AppSettings { ShowDevicesInTray = false };
        var session = new SettingsSession(original, null);
        Assert.False(session.Settings.ShowDevicesInTray);

        session.StartDraft();
        var (wizardSettings, _) = FirstRunSetupForm.CreateNewProfileDraft(session.Settings, session.Editing);
        Assert.False(wizardSettings.ShowDevicesInTray);
        session.AcceptWizard(wizardSettings);
        Assert.False(session.Settings.ShowDevicesInTray);

        session.Settings.ShowDevicesInTray = true;
        Assert.False(original.ShowDevicesInTray);
        Assert.False(wizardSettings.ShowDevicesInTray);
        Assert.True(session.Settings.Clone().ShowDevicesInTray);
    }
}
