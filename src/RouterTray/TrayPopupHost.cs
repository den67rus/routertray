using System.Diagnostics;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Ui = Microsoft.UI.Xaml;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

// Each tray popup has a two-pixel WinForms anchor. WinUI owns the visible window,
// its shadow and the interaction with nested flyouts.
internal abstract class TrayPopupHost<TPresenter> : Form where TPresenter : Ui.FrameworkElement
{
    private readonly TrayXamlRuntime _runtime;
    private readonly MouseButtons _button;
    private DesktopWindowXamlSource? _source;
    private X.Grid _target = null!;
    private FlyoutBase _flyout = null!;
    private bool _pending, _closing;
    private (long Time, Point Point)? _dismissedOnPress;
    private Popup? _popup;
    private double _endOffset;
    private long _started;

    protected Windows.UI.ViewManagement.UISettings Settings { get; } = new();
    internal TPresenter? Presenter => _popup?.Child as TPresenter;

    protected TrayPopupHost(TrayXamlRuntime runtime, MouseButtons button)
    {
        _runtime = runtime;
        _button = button;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        Text = UiText.AppName;
        SetStyle(ControlStyles.Opaque, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80 | 0x00200000; // WS_EX_TOOLWINDOW | WS_EX_NOREDIRECTIONBITMAP
            return cp;
        }
    }

    protected abstract FlyoutBase CreateFlyout();
    protected abstract void ReleaseFlyout();
    protected abstract void OnPresented();

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _runtime.Initialize();
        _target = new X.Grid();
        _flyout = CreateFlyout();
        _flyout.ShouldConstrainToRootBounds = false;
        _flyout.AreOpenCloseAnimationsEnabled = false;
        _flyout.Opened += OnOpened;
        _flyout.Closing += OnClosingFlyout;
        _flyout.Closed += OnClosedFlyout;
        _source = new DesktopWindowXamlSource();
        _source.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(Handle));
        _source.SiteBridge.MoveAndResize(new RectInt32(0, 0, 2, 2));
        _target.Loaded += OnLoaded;
        _source.Content = _target;
    }

    protected Rectangle PrepareAnchor(Point anchor, Ui.ElementTheme theme)
    {
        // Move to the target monitor before using DeviceDpi for the layout.
        var screen = Screen.FromPoint(anchor);
        if (!Screen.FromHandle(Handle).Equals(screen)) Location = anchor;
        _target.RequestedTheme = theme;
        return screen.WorkingArea;
    }

    protected void Present(int x, int y, FlyoutPlacementMode placement)
    {
        TrayWindowFrame.PositionAnchor(Handle, x, y);
        _flyout.Placement = placement;
        _pending = true;
        Show();
        ShowPending();
    }

    private void OnLoaded(object sender, Ui.RoutedEventArgs args)
    {
        if (_pending) BeginInvoke(ShowPending);
    }

    private void ShowPending()
    {
        if (!_pending || _closing || !_target.IsLoaded) return;
        _pending = false;
        try
        {
            _ = TrayWindowFrame.SetForegroundWindow(Handle);
            Activate();
            _flyout.ShowAt(_target);
        }
        catch
        {
            // On first load the tray click handler may already have returned.
            Hide();
            throw;
        }
    }

    private void OnOpened(object? sender, object args)
    {
        _popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(_target.XamlRoot)
            .FirstOrDefault(p => p.IsOpen && p.Child is TPresenter);
        OnPresented();
        if (_popup != null && Settings.AnimationsEnabled && !SystemInformation.HighContrast)
            CompositionTarget.Rendering += RenderEntrance;
    }

    private void RenderEntrance(object? sender, object args)
    {
        // Opened may precede layout. Animate the entire popup from the tray side,
        // relative to WinUI's final position, even when it flips above the anchor.
        if (_popup == null || Presenter is not { ActualHeight: > 0 }) return;
        if (_started == 0)
        {
            _endOffset = _popup.VerticalOffset;
            _started = Stopwatch.GetTimestamp();
        }
        double t = Stopwatch.GetElapsedTime(_started).TotalMilliseconds / 240;
        if (t >= 1 || !_popup.IsOpen) FinishEntrance();
        else _popup.VerticalOffset = _endOffset + (_endOffset < 0 ? 10 : -10) * Math.Pow(1 - t, 2.4);
    }

    protected void FinishEntrance()
    {
        CompositionTarget.Rendering -= RenderEntrance;
        if (_started != 0 && _popup != null) _popup.VerticalOffset = _endOffset;
        _started = 0;
    }

    // Explorer sends MouseClick on release. Its press may already have dismissed
    // the popup, in which case that release must not reopen it.
    public bool ConsumeDismissClick(Point point)
    {
        var press = _dismissedOnPress;
        _dismissedOnPress = null;
        // Esc can leave the anchor visible until Closed. A fresh click in
        // that interval should queue another opening instead of being lost.
        if (Visible && (!_closing || _pending))
        {
            Dismiss();
            return true;
        }
        return press is { } last && Environment.TickCount64 - last.Time < SystemInformation.DoubleClickTime &&
            Math.Abs(last.Point.X - point.X) < SystemInformation.DoubleClickSize.Width &&
            Math.Abs(last.Point.Y - point.Y) < SystemInformation.DoubleClickSize.Height;
    }

    private void OnClosingFlyout(FlyoutBase sender, FlyoutBaseClosingEventArgs args)
    {
        _closing = true;
        FinishEntrance();
        _popup = null;
        if (MouseButtons == _button)
            _dismissedOnPress = (Environment.TickCount64, Cursor.Position);
    }

    private void OnClosedFlyout(object? sender, object args)
    {
        // Closed can arrive a dispatcher turn after a ListView selection. Queue
        // a new opening until the previous popup has completely detached.
        _closing = false;
        if (_pending) BeginInvoke(ShowPending);
        else if (Visible && !_flyout.IsOpen) Hide();
    }

    public void Dismiss()
    {
        _pending = false;
        if (_source != null && _flyout.IsOpen) _flyout.Hide();
        if (Visible && !_flyout.IsOpen) Hide();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Dismiss();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Dismiss();
        }
        base.OnFormClosing(e);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_source != null)
        {
            _target.Loaded -= OnLoaded;
            _flyout.Opened -= OnOpened;
            _flyout.Closing -= OnClosingFlyout;
            _flyout.Closed -= OnClosedFlyout;
            _pending = _closing = false;
            FinishEntrance();
            _popup = null;
            if (_flyout.IsOpen) _flyout.Hide();
            ReleaseFlyout();
            _source.Dispose();
            _source = null;
        }
        base.OnHandleDestroyed(e);
    }
}
