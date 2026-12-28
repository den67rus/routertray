using System.Diagnostics;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Windows.Graphics;
using Windows.System;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed class AboutForm : Form
{
    private static readonly Size PreferredClientSize = new(560, 316);
    private readonly Icon _formIcon;
    private readonly AboutIllustration _illustration;
    private DesktopWindowXamlSource? _source;
    internal X.Grid Root { get; }

    public AboutForm(TrayXamlRuntime xaml)
    {
        xaml.Initialize();
        _formIcon = AppIconProvider.CreateIcon();
        Icon = _formIcon;
        Text = UiText.AboutTitle;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = LogicalToDeviceUnits(PreferredClientSize);

        using var stream = typeof(AboutForm).Assembly.GetManifestResourceStream("RouterTray.About.xaml")!;
        using var reader = new StreamReader(stream);
        Root = (X.Grid)XamlReader.Load(reader.ReadToEnd());
        var assembly = typeof(AboutForm).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        Find<X.TextBlock>("Title").Text = UiText.AppName;
        Find<X.TextBlock>("Version").Text = UiText.AboutVersion(DisplayVersion(version, assembly.GetName().Version));
        Find<X.TextBlock>("Description").Text = UiText.AboutDescription;
        Find<X.TextBlock>("Copyright").Text = string.IsNullOrWhiteSpace(copyright) ? UiText.AboutCopyright : copyright;

        Link("Project", UiText.AboutWebsiteText, UiText.AboutWebsiteUrl);
        Link("License", UiText.AboutLicenseText, UiText.AboutLicenseUrl);
        Link("Privacy", UiText.AboutPrivacyPolicy, Path.Combine(AppContext.BaseDirectory, "privacy.html"), external: false);
        _illustration = new AboutIllustration(Find<X.Image>("Diagram"), Find<X.Button>("Laptop"),
            Find<X.Border>("Wifi"), Find<X.Button>("Router"));
        var close = Find<X.Button>("Close");
        close.Content = UiText.AboutOk;
        close.Click += (_, _) => RequestClose();
        Root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                RequestClose();
            }
        };
        Root.Loaded += (_, _) =>
        {
            close.Focus(FocusState.Programmatic);
            _illustration.Start();
        };
        Root.ActualThemeChanged += (_, _) => ApplyTheme();
        Root.SizeChanged += (_, e) => ArrangeHeader(e.NewSize.Width);
    }

    private T Find<T>(string name) where T : FrameworkElement => (T)Root.FindName(name);

    internal static string DisplayVersion(string? version, Version? fallback) =>
        string.IsNullOrWhiteSpace(version) ? fallback?.ToString() ?? "0.0.0" : version.Split('+', 2)[0];

    private void Link(string name, string text, string target, bool external = true)
    {
        var link = Find<X.HyperlinkButton>(name);
        var content = new X.Grid();
        content.Children.Add(new X.TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15,
            Margin = new Thickness(0, 0, external ? 24 : 0, 0)
        });
        if (external)
        {
            content.Children.Add(new X.FontIcon
            {
                Glyph = "\uE8A7", FontSize = 14, HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Right
            });
        }
        link.Content = content;
        AutomationProperties.SetName(link, text);
        link.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
    }

    private void ArrangeHeader(double width)
    {
        var header = Find<X.Grid>("Header");
        var network = Find<X.Viewbox>("Network");
        bool stack = width < 540;
        header.Padding = stack ? new Thickness(28, 16, 24, 0) : new Thickness(28, 0, 12, 0);
        X.Grid.SetRow(network, stack ? 1 : 0);
        X.Grid.SetColumn(network, stack ? 0 : 1);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _source = new DesktopWindowXamlSource();
        _source.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(Handle));
        _source.Content = Root;
        ResizeIsland();
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        if (!IsHandleCreated) return;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        BackColor = SystemInformation.HighContrast ? SystemColors.Window :
            dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        TrayWindowFrame.SetDarkTitleBar(Handle, dark);
        _illustration.Refresh();
    }

    protected override void OnLoad(EventArgs e)
    {
        FitToWorkingArea();
        base.OnLoad(e);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitToWorkingArea();
        _illustration.Refresh();
    }

    private void FitToWorkingArea()
    {
        var area = Screen.FromControl(this).WorkingArea;
        int margin = LogicalToDeviceUnits(24);
        var preferred = SizeFromClientSize(LogicalToDeviceUnits(PreferredClientSize));
        Size = new Size(Math.Min(preferred.Width, Math.Max(1, area.Width - 2 * margin)),
            Math.Min(preferred.Height, Math.Max(1, area.Height - 2 * margin)));
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        ResizeIsland();
    }

    private void ResizeIsland() =>
        _source?.SiteBridge.MoveAndResize(new RectInt32(0, 0, ClientSize.Width, ClientSize.Height));

    private void RequestClose()
    {
        // Release the island after the XAML input callback returns.
        if (IsHandleCreated && !Disposing) BeginInvoke(Close);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _illustration.Stop();
        _source?.Dispose();
        _source = null;
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _illustration.Dispose();
            _formIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
