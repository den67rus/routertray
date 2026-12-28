using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    private readonly X.Grid _root;
    private readonly X.ScrollViewer[] _pages;
    private readonly X.InfoBar _errorBanner;
    private readonly X.TextBlock _progressLabel;
    private readonly X.Button _backButton;
    private readonly X.Button _nextButton;
    private readonly X.Button _cancelButton;
    private DesktopWindowXamlSource? _source;
    private bool _initialFocusSet;

    private static FrameworkElement LoadXaml(string name)
    {
        using var stream = typeof(FirstRunSetupForm).Assembly.GetManifestResourceStream($"RouterTray.{name}.xaml")!;
        using var reader = new StreamReader(stream);
        return (FrameworkElement)XamlReader.Load(reader.ReadToEnd());
    }

    private X.ScrollViewer LoadPage(string name)
    {
        var page = (X.ScrollViewer)_root.FindName(name + "Page");
        page.Content = LoadXaml("Setup" + name);
        page.RenderTransform = new TranslateTransform();
        return page;
    }

    private T Find<T>(string name) where T : FrameworkElement
    {
        if (_root.FindName(name) is T element) return element;
        foreach (var page in _pages)
        {
            if (((FrameworkElement)page.Content).FindName(name) is T child) return child;
        }
        throw new InvalidOperationException($"Missing setup control {name} ({typeof(T).Name}).");
    }

    private static void Show(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void InitializeNavigation()
    {
        Find<X.TextBlock>("CancelText").Text = _isAddingProfile ? UiText.SettingsCancel : UiText.SetupCancel;
        _backButton.Content = UiText.SetupBack;
        _cancelButton.Click += (_, _) => Post(Close);
        _backButton.Click += (_, _) => Back();
        _nextButton.Click += (_, _) => Post(Next);
        _root.PreviewKeyDown += OnSetupKeyDown;
        _root.SizeChanged += (_, e) => ArrangeSetup(e.NewSize.Width, e.NewSize.Height);
        _root.Loaded += (_, _) =>
        {
            ActivatePage();
            FocusInitial();
        };
        _root.ActualThemeChanged += (_, _) => ApplyTheme();
    }

    // Let the island finish dispatching input before entering a modal dialog, closing
    // the window or starting work that resumes through the WinForms message loop.
    private void Post(Action action)
    {
        if (_disposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (!_disposed && !_closeConfirmed) action();
        });
    }

    private void OnSetupKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot).Count != 0) return;
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (EditingRouterAddress) EndAddressEdit();
            else Post(Close);
        }
        else if (e.Key == VirtualKey.Enter && e.OriginalSource is X.TextBox or X.PasswordBox)
        {
            e.Handled = true;
            if (EditingRouterAddress) CommitAddressEdit();
            else if (ReferenceEquals(e.OriginalSource, _deviceNameTextBox) && CurrentDeviceStepState.CanRegister)
                Post(async () => await RegisterDeviceAsync());
            else if (_nextButton.IsEnabled) Post(Next);
        }
    }

    private void FocusInitial()
    {
        if (!_initialFocusSet && !_disposed && Visible && _root.IsLoaded)
        {
            _initialFocusSet = true;
            FocusNavigation();
        }
    }

    private void FocusNavigation()
    {
        if (_currentStep == FinishStep || (_moving && !_nextButton.IsEnabled))
        {
            // Keep focus off the other buttons until navigation is available again.
            _pages[_currentStep].Focus(FocusState.Programmatic);
            return;
        }
        var target = _nextButton.IsEnabled ? _nextButton : _backButton.IsEnabled ? _backButton : _cancelButton;
        target.Focus(FocusState.Programmatic);
    }

    private void ActivatePage()
    {
        SetWelcomeActive(_currentStep == WelcomeStep);
        SetRouterActive(_currentStep == RouterStep);
        SetReviewActive(_currentStep == FinishStep);
    }

    private void ArrangeSetup(double width, double height)
    {
        if (_disposed || width <= 0 || height <= 0) return;
        bool compact = width < 800;
        bool shortWindow = height < 600;
        Show(Find<X.StackPanel>("Rail"), !compact);
        Show(Find<X.StackPanel>("Brand"), height >= 410);
        var inset = shortWindow || width < 880 ? 16 : 32;
        var contentMargin = new Thickness(inset, shortWindow ? 16 : 24, inset, shortWindow ? 12 : 18);
        foreach (var page in _pages)
        {
            ((FrameworkElement)page.Content).Margin = contentMargin;
        }

        var footer = Find<X.Grid>("Footer");
        footer.MinHeight = shortWindow ? 52 : 64;
        footer.Padding = new Thickness(inset, 8, inset, 8);
        footer.ColumnSpacing = width < 590 ? 6 : 10;
        _backButton.MinWidth = _cancelButton.MinWidth = width < 590 ? 64 : 90;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _source = new DesktopWindowXamlSource();
        _source.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(Handle));
        _source.Content = _root;
        ResizeIsland();
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        if (_disposed || !IsHandleCreated) return;
        bool dark = _root.ActualTheme == ElementTheme.Dark;
        BackColor = SystemInformation.HighContrast ? SystemColors.Window :
            dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        TrayWindowFrame.SetDarkTitleBar(Handle, dark);
    }

    protected override void OnLoad(EventArgs e)
    {
        FitToWorkingArea();
        base.OnLoad(e);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FocusInitial();
        await EnsureNetworkLoadedAsync();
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
        var minimum = SizeFromClientSize(LogicalToDeviceUnits(new Size(500, 360)));
        var maximum = new Size(Math.Max(1, area.Width - margin * 2), Math.Max(1, area.Height - margin * 2));
        MinimumSize = new Size(Math.Min(minimum.Width, maximum.Width), Math.Min(minimum.Height, maximum.Height));
        var width = Math.Clamp(Width, MinimumSize.Width, maximum.Width);
        var height = Math.Clamp(Height, MinimumSize.Height, maximum.Height);
        if (width != Width || height != Height)
        {
            Bounds = new Rectangle(area.Left + (area.Width - width) / 2,
                area.Top + (area.Height - height) / 2, width, height);
        }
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
        StopTransition();
        _source?.Dispose();
        _source = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        DisposePages();
        base.OnFormClosed(e);
    }

    private void DisposePages()
    {
        if (_disposed) return;
        _disposed = true;
        _tokenUrlLookup.Cancel();
        CancelDeviceOperation();
        _lifetimeCts.Cancel();
        StopTransition();
        DisposeWelcomePage();
        DisposeRouterPage();
        DisposeReviewPage();
        _lifetimeCts.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposePages();
            _formIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
