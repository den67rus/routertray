using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed class TrayFlyout(TrayXamlRuntime runtime)
    : TrayPopupHost<X.FlyoutPresenter>(runtime, MouseButtons.Right)
{
    private TrayMenuView? _menu;
    private TrayMenuState _state = null!;
    private TrayCommand _section;
    private TrayItem? _page;
    private TrayItem? _returnPage;
    private int _height;
    private int? _navigationHeight;
    private bool _profilePickerOpen;
    private bool _pinHintDismissed;
    private Size _available;

    public bool BrowsingDevices => _page != null;
    public event Action<TrayItem>? Invoked;
    public event Action<TrayCommand>? Expanded;

    internal TrayMenuView MenuView => _menu ?? throw new InvalidOperationException("The XAML island is not open.");

    protected override FlyoutBase CreateFlyout()
    {
        _menu = new TrayMenuView();
        _menu.Invoked += OnInvoked;
        _menu.Dismiss += Dismiss;
        _menu.Root.Loaded += OnContentLoaded;
        return new X.Flyout
        {
            Content = _menu.Root,
            FlyoutPresenterStyle = (Style)_menu.Root.Resources["TrayPresenter"]
        };
    }

    protected override void ReleaseFlyout()
    {
        MenuView.Root.Loaded -= OnContentLoaded;
        MenuView.Invoked -= OnInvoked;
        MenuView.Dismiss -= Dismiss;
        _menu = null;
    }

    protected override void OnPresented()
    {
        if (MenuView.Root.IsLoaded) MenuView.FocusHeader();
    }

    private void OnContentLoaded(object sender, RoutedEventArgs args)
    {
        if (Visible) MenuView.FocusHeader();
    }

    public void Open(Point anchor, TrayMenuState state, ElementTheme theme = ElementTheme.Default,
        bool profilePickerOpen = false)
    {
        _state = state;
        _page = _returnPage = null;
        _navigationHeight = null;
        _profilePickerOpen = profilePickerOpen;
        _pinHintDismissed = false;
        var area = PrepareAnchor(anchor, theme);
        double scale = DeviceDpi / 96d;
        _available = TrayMenuLayout.AvailableSize(anchor, area, scale);
        MenuView.Root.RequestedTheme = theme;
        MenuView.SetAcrylic(Settings.AdvancedEffectsEnabled && !SystemInformation.HighContrast);
        MenuView.MeasureMenu(_available.Width);
        var layout = Rebuild(TrayCommand.Profiles, opening: true);
        var bounds = layout.Position(anchor, area, scale);
        bool above = anchor.Y >= area.Top + area.Height / 2;
        // WinUI adds four logical pixels between the anchor and the presenter.
        int offset = LogicalToDeviceUnits(4);
        Present(bounds.Left + bounds.Width / 2 - 1, above ? bounds.Bottom + offset : bounds.Top - offset - 2,
            above ? FlyoutPlacementMode.Top : FlyoutPlacementMode.Bottom);
    }

    public void RefreshState(TrayMenuState state, DeviceTarget? applied = null)
    {
        if (Visible)
        {
            // Closing the hint only applies to this visit to an empty profile.
            if (_state.ProfileId != state.ProfileId || state.ActiveProfile?.PinnedDevices.Count > 0)
                _pinHintDismissed = false;
            if (_state.ProfileId != state.ProfileId || !state.CanBrowse)
            {
                _page = _returnPage = null;
                _navigationHeight = null;
            }
            _state = state;
            if (applied != null && _page?.Target == applied) GoBack();
            else Rebuild(_section);
        }
    }

    private TrayMenuLayout Rebuild(TrayCommand section, bool opening = false)
    {
        var layout = new TrayMenuLayout(_state, section, _available, MenuView.PreferredWidth, _page,
            _navigationHeight, _profilePickerOpen, _pinHintDismissed, MenuView.HintHeight);
        if (!opening && _height != layout.Height) FinishEntrance();
        _height = layout.Height;
        _section = layout.Expanded;
        MenuView.Update(_state, layout, opening);
        MenuView.Root.Width = layout.Width;
        MenuView.Root.Height = layout.Height;
        if (!opening && MenuView.Root.IsLoaded) MenuView.Root.UpdateLayout();
        return layout;
    }

    private void GoBack()
    {
        _page = _returnPage;
        _returnPage = null;
        Rebuild(_section);
    }

    private void OnInvoked(TrayItem item)
    {
        if (!Visible || !item.Enabled)
        {
            return;
        }

        if (item.IsSection)
        {
            _profilePickerOpen = false;
            _navigationHeight = null;
            Rebuild(_section == item.Command ? TrayCommand.None : item.Command);
            if (_section != TrayCommand.None)
            {
                Expanded?.Invoke(_section);
            }
            return;
        }
        switch (item.Command)
        {
            case TrayCommand.Back:
                GoBack();
                return;
            case TrayCommand.ProfilePicker:
                _profilePickerOpen = !_profilePickerOpen;
                _navigationHeight = null;
                Rebuild(TrayCommand.Profiles);
                return;
            case TrayCommand.DismissPinHint:
                _pinHintDismissed = true;
                _navigationHeight = null;
                Rebuild(_section);
                return;
            case TrayCommand.AllDevices:
            case TrayCommand.Device:
                if (!_state.CanBrowse || item.Target != null && item.Target.ProfileId != _state.ProfileId) return;
                // Keep the same viewport through Back, even if pins have changed. Refit
                // the home menu on the next tray opening or explicit section expansion.
                _navigationHeight ??= _height;
                _returnPage = _page;
                _page = item;
                Rebuild(_section);
                break;
            case TrayCommand.Pin or TrayCommand.Unpin or TrayCommand.DevicePolicy or
                TrayCommand.RefreshDevices or TrayCommand.AutomaticProfile:
                break;
            default:
                Dismiss();
                break;
        }
        Invoked?.Invoke(item);
    }
}
