using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics;

namespace RouterTray;

// WinForms owns the modal dialog, title bar and resize frame. Only its client area is XAML.
internal sealed class SettingsForm : Form
{
    private readonly Icon _formIcon;
    private DesktopWindowXamlSource? _source;
    private AppSettings? _resultSettings;
    private bool _viewDisposed;
    private bool _initialFocusSet;

    internal TrayXamlRuntime Xaml { get; }
    internal SettingsView View { get; }

    public SettingsForm(
        TrayXamlRuntime xaml,
        AppSettings settings,
        RouterNetworkBinding? currentNetwork,
        Func<ApplicationUpdateChannel, CancellationToken, Task<ApplicationUpdateCheckResult>> checkForUpdates,
        FileLogger logger,
        bool updatesManagedByPackage = false)
    {
        xaml.Initialize();
        Xaml = xaml;
        View = new SettingsView(this, settings, currentNetwork, checkForUpdates, logger, updatesManagedByPackage);
        _formIcon = AppIconProvider.CreateIcon();
        Icon = _formIcon;
        Text = $"{UiText.SettingsTitle} — {UiText.AppName}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = LogicalToDeviceUnits(new Size(924, 604));
    }

    public AppSettings ResultSettings => _resultSettings?.Clone() ?? View.ResultSettings;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _source = new DesktopWindowXamlSource();
        _source.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(Handle));
        View.Root.Loaded += OnIslandLoaded;
        View.Root.ActualThemeChanged += OnThemeChanged;
        _source.Content = View.Root;
        ResizeIsland();
        ApplyTheme();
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
        ResizeIsland();
    }

    private void FitToWorkingArea()
    {
        var area = Screen.FromControl(this).WorkingArea;
        var margin = LogicalToDeviceUnits(24);
        var minimum = SizeFromClientSize(LogicalToDeviceUnits(new Size(440, 360)));
        MinimumSize = new Size(Math.Min(minimum.Width, area.Width), Math.Min(minimum.Height, area.Height));
        var width = Math.Clamp(Width, MinimumSize.Width, Math.Max(MinimumSize.Width, area.Width - margin * 2));
        var height = Math.Clamp(Height, MinimumSize.Height, Math.Max(MinimumSize.Height, area.Height - margin * 2));
        if (width != Width || height != Height)
        {
            Bounds = new Rectangle(
                area.Left + (area.Width - width) / 2,
                area.Top + (area.Height - height) / 2,
                width, height);
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FocusIsland();
    }

    private void OnIslandLoaded(object sender, RoutedEventArgs e) => FocusIsland();

    private void FocusIsland()
    {
        if (!_initialFocusSet && !_viewDisposed && Visible && View.Root.IsLoaded)
        {
            _initialFocusSet = true;
            View.FocusInitial();
        }
    }

    private void OnThemeChanged(FrameworkElement sender, object args) => ApplyTheme();

    private void ApplyTheme()
    {
        bool dark = View.Root.ActualTheme == ElementTheme.Dark;
        BackColor = SystemInformation.HighContrast ? SystemColors.Window :
            dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        TrayWindowFrame.SetDarkTitleBar(Handle, dark);
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        ResizeIsland();
    }

    private void ResizeIsland() =>
        _source?.SiteBridge.MoveAndResize(new RectInt32(0, 0, ClientSize.Width, ClientSize.Height));

    protected override void OnHandleDestroyed(EventArgs e)
    {
        View.Root.Loaded -= OnIslandLoaded;
        View.Root.ActualThemeChanged -= OnThemeChanged;
        _source?.Dispose();
        _source = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // ShowDialog destroys the island before returning its result to the tray.
        if (DialogResult == DialogResult.OK)
        {
            _resultSettings = View.ResultSettings;
        }
        DisposeView();
        base.OnFormClosed(e);
    }

    private void DisposeView()
    {
        if (!_viewDisposed)
        {
            _viewDisposed = true;
            View.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeView();
            _formIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
