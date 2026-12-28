using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage.Streams;
using Ui = Microsoft.UI.Xaml;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray.StoreScreenshotStudio;

internal static class CampaignCapture
{
    private const string Tv = "02:00:00:00:01:21";
    private const string Phone = "02:00:00:00:01:22";
    private const string Laptop = "02:00:00:00:01:24";

    internal static void Run(TrayXamlRuntime xaml, string output, CampaignLocale language)
    {
        xaml.Initialize();
        var wifi = new NetworkInterfaceInfo("wifi", "Wi-Fi", "", "02:00:00:00:01:20", "192.168.1.1",
            "demo", language.Home, IsUp: true, IsActive: true, IsPreferred: false, IsWireless: true);
        var network = new InterfaceSnapshot([wifi], wifi.Id, wifi.MacAddress, wifi.Gateway, wifi.NetworkId, wifi.NetworkName);
        var home = new RouterProfile { Name = "Keenetic Giga" };
        home.PinDevice(Tv, language.Television);
        home.PinDevice(Phone, language.Phone);
        home.PinDevice(Laptop, language.Laptop);
        var settings = new AppSettings
        {
            Profiles = [home, new RouterProfile { Name = language.Office }, new RouterProfile { Name = language.Cottage }],
            SelectedProfileId = home.Id, AutomaticProfileSelection = true, ShowDevicesInTray = true
        };
        var policies = PolicyMenuSnapshot.FromRouter(
            [new PolicyInfo("home", language.HomeVpn), new PolicyInfo("work", language.WorkVpn),
                new PolicyInfo("direct", language.Direct)], "default");
        var devices = new DeviceSnapshot([
            new(Tv, language.Television, "192.168.1.21", "home", true),
            new(Phone, language.Phone, "192.168.1.22", "", true),
            new("02:00:00:00:01:23", language.Tablet, "192.168.1.23", "direct", true),
            new(Laptop, language.Laptop, "192.168.1.24", "work", true)
        ]);
        var state = new TrayMenuState(settings, home.Id, network, false, policies, Devices: devices);

        // Render the actual app controls in a separate, never activated island. No desktop
        // pixels, router credentials or data from the user's installation enter the images.
        using var host = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None };
        using var source = new DesktopWindowXamlSource();
        source.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(host.Handle));
        source.SiteBridge.OverrideScale = 3f; // Rasterize fonts at the target density, independent of desktop DPI.
        source.SiteBridge.MoveAndResize(new RectInt32(0, 0, 3000, 2400));
        var view = new TrayMenuView();
        var root = view.Root;
        view.SetAcrylic(false);
        view.MeasureMenu(560);
        source.Content = root;

        void Menu(string name, Ui.ElementTheme theme, TrayItem? page = null, bool profiles = false)
        {
            root.RequestedTheme = theme;
            var layout = new TrayMenuLayout(state, TrayCommand.Profiles, new Size(560, 900),
                Math.Max(380, view.PreferredWidth), page, profilePickerOpen: profiles);
            root.Width = layout.Width;
            root.Height = layout.Height;
            view.Update(state, layout, opening: true);
            WaitUntil(() => root.IsLoaded && root.ActualTheme == theme);
            root.UpdateLayout();
            if (profiles) Settle(370); // Wait for list entrance and toggle animations.
            while (TrimmedLabel(root) is { } clipped)
            {
                if (root.Width >= 480)
                    throw new InvalidOperationException($"Truncated text in {language.Locale}/{name}: {clipped}");
                root.Width += 20;
                root.UpdateLayout();
            }
            if (page?.Command == TrayCommand.AllDevices)
            {
                // The live popup keeps its height when navigating. Fit every row in
                // the snapshot, including the last pin when the TV sorts last.
                var scroll = (X.ScrollViewer)root.FindName("DeviceScroll");
                root.Height += Math.Ceiling(scroll.ScrollableHeight) + 6;
                root.UpdateLayout();
            }
            Save(root, output, name);
        }

        Menu("home-dark", Ui.ElementTheme.Dark);
        Menu("home-light", Ui.ElementTheme.Light);
        Menu("devices", Ui.ElementTheme.Dark, new(TrayCommand.AllDevices, UiText.TrayAllDevices));
        // The real device list is sorted by localized name. Record the actual row instead
        // of assuming the TV will be the third entry in every language.
        var rows = (X.StackPanel)root.FindName("DeviceRows");
        var row = rows.Children.OfType<X.Grid>().Single(r => r.Tag is DeviceRow { Target.MacAddress: Tv });
        var bounds = new
        {
            Y = row.TransformToVisual(root).TransformPoint(default).Y / root.ActualHeight,
            Height = row.ActualHeight / root.ActualHeight
        };
        File.WriteAllText(Path.Combine(output, "devices-row.json"), JsonSerializer.Serialize(bounds));
        Menu("tv", Ui.ElementTheme.Light, new(TrayCommand.Device, language.Television,
            Target: new DeviceTarget(home.Id, Tv)));
        home.Name = language.Home;
        Menu("profiles", Ui.ElementTheme.Light, profiles: true);
        Menu("profiles-dark", Ui.ElementTheme.Dark, profiles: true);

        using var quick = new PolicyFlyout(xaml);
        quick.RefreshState(state with { Policies = policies.WithPolicySelected("work") });
        var panel = new X.StackPanel
        {
            RequestedTheme = Ui.ElementTheme.Light,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 247, 247, 247)),
            Padding = new Ui.Thickness(0, 4, 0, 4),
            HorizontalAlignment = Ui.HorizontalAlignment.Left,
            VerticalAlignment = Ui.VerticalAlignment.Top
        };
        foreach (var entry in PolicyMenu(quick).Items) panel.Children.Add(entry);
        source.Content = panel;
        Save(panel, output, "quick");
        source.Content = null;

        // The form itself is never shown: OnShown starts live gateway discovery.
        using var logger = new FileLogger(Path.Combine(output, "setup.log"));
        using var wizard = new FirstRunSetupForm(xaml, new AppSettings(), logger);
        Snapshot(wizard) = network;
        Discovery(wizard) = new RouterHttpsResult(Brand: RouterBrand.Keenetic, ModelName: "Keenetic Giga");
        Detecting(wizard) = false;
        UpdateWelcomePage(wizard);
        var setup = WizardRoot(wizard);
        setup.Width = 940;
        setup.Height = 700;
        setup.RequestedTheme = Ui.ElementTheme.Light;
        source.Content = setup;
        var welcome = (Ui.FrameworkElement)((X.ScrollViewer)setup.FindName("WelcomePage")).Content;
        var check = (X.FontIcon)welcome.FindName("PreviewCheck");
        var pointer = (Ui.FrameworkElement)welcome.FindName("PreviewPointer");
        WaitUntil(() => setup.IsLoaded && X.Grid.GetRow(check) == 3 && pointer.Opacity == 0);
        Save(setup, output, "setup");
        source.Content = null;
    }

    private static void Save(Ui.FrameworkElement root, string output, string name)
    {
        WaitUntil(() => root.IsLoaded && root.ActualWidth > 0 && root.ActualHeight > 0);
        root.UpdateLayout();
        Settle(75);
        var target = new RenderTargetBitmap();
        var render = target.RenderAsync(root).AsTask();
        WaitUntil(() => render.IsCompleted);
        render.GetAwaiter().GetResult();
        var pixels = target.GetPixelsAsync().AsTask();
        WaitUntil(() => pixels.IsCompleted);
        var buffer = pixels.GetAwaiter().GetResult();
        using var reader = DataReader.FromBuffer(buffer);
        var bytes = new byte[checked(target.PixelWidth * target.PixelHeight * 4)];
        reader.ReadBytes(bytes);
        using var bitmap = new Bitmap(target.PixelWidth, target.PixelHeight, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try { Marshal.Copy(bytes, 0, data.Scan0, bytes.Length); }
        finally { bitmap.UnlockBits(data); }
        bitmap.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
        Console.WriteLine($"  {name} {bitmap.Width} × {bitmap.Height}");
    }

    private static string? TrimmedLabel(Ui.DependencyObject element)
    {
        if (element is Ui.UIElement ui && (ui.Visibility != Ui.Visibility.Visible || ui.Opacity == 0))
            return null;
        if (element is X.TextBlock { IsTextTrimmed: true, ActualWidth: > 0 } text)
            return text.Text;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (TrimmedLabel(VisualTreeHelper.GetChild(element, i)) is { } clipped) return clipped;
        return null;
    }

    private static void Settle(int milliseconds)
    {
        long until = Environment.TickCount64 + milliseconds;
        WaitUntil(() => Environment.TickCount64 >= until);
    }

    private static void WaitUntil(Func<bool> ready)
    {
        long deadline = Environment.TickCount64 + 10000;
        while (!ready())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("WinUI did not finish rendering.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    // Keep synthetic discovery and flyout access confined to the studio.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_menu")]
    private static extern ref X.MenuFlyout PolicyMenu(PolicyFlyout flyout);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_root")]
    private static extern ref X.Grid WizardRoot(FirstRunSetupForm wizard);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_snapshot")]
    private static extern ref InterfaceSnapshot? Snapshot(FirstRunSetupForm wizard);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_routerDiscovery")]
    private static extern ref RouterHttpsResult? Discovery(FirstRunSetupForm wizard);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_detectingNetwork")]
    private static extern ref bool Detecting(FirstRunSetupForm wizard);
    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void UpdateWelcomePage(FirstRunSetupForm wizard);
}
