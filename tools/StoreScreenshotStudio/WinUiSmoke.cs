using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray.StoreScreenshotStudio;

// Unlike testhost.exe, this executable has the app-local WinRT activation manifest.
// Create hidden islands only. Showing the wizard would start real gateway discovery.
internal static class WinUiSmoke
{
    public static void Run(TrayXamlRuntime xaml)
    {
        using var logger = new FileLogger(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        var settings = new AppSettings();
        using (var wizard = new FirstRunSetupForm(xaml, settings, logger))
        {
            _ = wizard.Handle;
            if (wizard.ResultSettings.SelectedProfile?.AuthMode != RouterAuthMode.AccessToken)
                throw new InvalidOperationException("The wizard did not select token authentication.");
        }

        var home = settings.SelectedProfile!;
        home.Name = "Home";
        settings.SelectedProfileId = home.Id;
        settings.Profiles.Add(new RouterProfile
        {
            Name = "Work", RouterUrl = "https://router.example/", AuthMode = RouterAuthMode.AccessToken
        });
        var managed = AppInstallation.UsesPackageManagedUpdates;
        using (var editor = new SettingsForm(xaml, settings, null,
                   (_, _) => throw new InvalidOperationException("Unexpected update check."), logger, managed))
        {
            _ = editor.Handle;
            var root = editor.View.Root;
            var profiles = (X.ListView)root.FindName("Profiles");
            var password = (X.PasswordBox)root.FindName("Password");
            password.Password = "edited";
            profiles.SelectedIndex = 1;
            if (password.Password.Length != 0 || ((X.TextBlock)root.FindName("Heading")).Text != "Work")
                throw new InvalidOperationException("The profile editor retained the previous credentials.");
            var token = (X.PasswordBox)root.FindName("Token");
            var endpoint = (X.TextBox)root.FindName("Endpoint");
            var paste = (X.Button)root.FindName("Paste");
            if (!token.IsEnabled || !paste.IsEnabled)
                throw new InvalidOperationException("Token input is unavailable at a valid HTTPS endpoint.");
            token.Password = "unsaved-token";
            endpoint.Text = "https://other.example/";
            if (token.Password.Length != 0)
                throw new InvalidOperationException("A token survived a change of router.");
            endpoint.Text = "http://other.example/";
            if (token.IsEnabled || paste.IsEnabled)
                throw new InvalidOperationException("The editor allowed a token over HTTP.");
            profiles.SelectedIndex = 0;
            if (password.Password != "edited" || home.Password.Length != 0)
                throw new InvalidOperationException("Switching profiles lost or committed an unsaved password.");
            editor.View.ShowApplicationPage();
            if (((X.ListView)root.FindName("Bottom")).Items.Count != (managed ? 1 : 2))
                throw new InvalidOperationException("Unexpected update settings for this distribution.");
        }
        using (var about = new AboutForm(xaml))
        {
            _ = about.Handle;
            if (((X.TextBlock)about.Root.FindName("Title")).Text != UiText.AppName)
                throw new InvalidOperationException("The About window has no application title.");
        }

        var state = new TrayMenuState(settings, home.Id, null, false,
            PolicyMenuSnapshot.FromRouter([new PolicyInfo("P1", "VPN")], "P1"));
        using var policies = new PolicyFlyout(xaml);
        policies.RefreshState(state);
        policies.RefreshState(state with { Policies = state.Policies.WithDefaultSelected() });
        using var tray = new TrayFlyout(xaml);
        _ = tray.Handle;
        var view = tray.MenuView;
        view.Update(state, new TrayMenuLayout(state, TrayCommand.Policies, new(400, 600)), opening: true);
        if (((X.TextBlock)view.Root.FindName("PolicyValue")).Text != "VPN")
            throw new InvalidOperationException("The tray did not display the selected policy.");
        Console.WriteLine("WinUI smoke passed for setup, settings, About and both tray menus.");
    }
}
