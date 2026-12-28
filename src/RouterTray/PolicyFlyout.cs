using Microsoft.UI.Xaml.Controls.Primitives;
using Ui = Microsoft.UI.Xaml;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed class PolicyFlyout(TrayXamlRuntime runtime)
    : TrayPopupHost<X.MenuFlyoutPresenter>(runtime, MouseButtons.Left)
{
    private X.MenuFlyout _menu = null!;
    private X.ControlTemplate _itemTemplate = null!;
    private PolicyMenuSnapshot? _snapshot;
    private double _availableHeight;
    public event Action<TrayItem>? Invoked;

    protected override FlyoutBase CreateFlyout()
    {
        using var stream = typeof(PolicyFlyout).Assembly.GetManifestResourceStream("RouterTray.PolicyMenuItem.xaml")!;
        using var reader = new StreamReader(stream);
        _itemTemplate = (X.ControlTemplate)Ui.Markup.XamlReader.Load(reader.ReadToEnd());
        return _menu = new X.MenuFlyout();
    }

    protected override void ReleaseFlyout() => ClearItems();

    public void RefreshState(TrayMenuState state)
    {
        if (state.ActiveProfile == null || state.ApplyingProfile)
        {
            Dismiss();
            return;
        }

        // Build from the same localized choices as the PC section of the right-click menu.
        // Preserve the controls (and keyboard focus) for check-only updates.
        if (_snapshot?.ContentEquals(state.Policies) == true) return;
        _ = Handle;
        bool rebuild = _snapshot?.HasSameStructure(state.Policies) != true;
        if (rebuild)
        {
            // WinUI will reposition a resized presenter. Release our old offset first.
            if (_menu.IsOpen) FinishEntrance();
            ClearItems();
        }
        int index = 0;
        foreach (var item in state.Choices(TrayCommand.Policies))
        {
            if (rebuild)
            {
                X.MenuFlyoutItem entry = item.Enabled
                    ? new X.ToggleMenuFlyoutItem()
                    : new X.MenuFlyoutItem { IsEnabled = false };
                entry.Text = item.Text;
                entry.FontSize = 12;
                entry.Template = _itemTemplate;
                if (item.Enabled) entry.Click += OnChoice;
                _menu.Items.Add(entry);
            }
            if (_menu.Items[index++] is X.ToggleMenuFlyoutItem row)
            {
                row.Tag = item;
                row.IsChecked = item.Selected;
            }
        }
        _snapshot = state.Policies;
        if (rebuild && _menu.IsOpen) FocusSelection();
    }

    private void ClearItems()
    {
        foreach (var row in _menu.Items.OfType<X.ToggleMenuFlyoutItem>())
        {
            row.Click -= OnChoice;
            row.Loaded -= FocusWhenLoaded;
        }
        _menu.Items.Clear();
        _snapshot = null;
    }

    private void OnChoice(object sender, Ui.RoutedEventArgs args)
    {
        if (sender is not X.ToggleMenuFlyoutItem { Tag: TrayItem item } row || !Visible) return;
        // A click toggles the control before the request succeeds. Only the cache
        // may change the check mark, including when the menu is reopened mid-request.
        row.IsChecked = item.Selected;
        Dismiss();
        Invoked?.Invoke(item);
    }

    public void Open(Point anchor, TrayMenuState state, Ui.ElementTheme theme = Ui.ElementTheme.Default)
    {
        if (state.ActiveProfile == null || state.ApplyingProfile) return;
        RefreshState(state);
        var area = PrepareAnchor(anchor, theme);
        int gap = LogicalToDeviceUnits(8);
        int x = Math.Clamp(anchor.X - 1, area.Left + gap, area.Right - gap - 2);
        int y = Math.Clamp(anchor.Y, area.Top + gap, area.Bottom - gap - 2);
        bool above = y >= area.Top + area.Height / 2;
        // Leave room for the popup gap at the anchor and a margin on the far edge.
        _availableHeight = (Math.Max(y - area.Top, area.Bottom - y) - gap * 2) * 96d / DeviceDpi;
        int clearance = (int)Math.Ceiling(LogicalToDeviceUnits(90) * Settings.TextScaleFactor);
        var placement = x > area.Right - clearance
            ? above ? FlyoutPlacementMode.TopEdgeAlignedRight : FlyoutPlacementMode.BottomEdgeAlignedRight
            : x < area.Left + clearance
            ? above ? FlyoutPlacementMode.TopEdgeAlignedLeft : FlyoutPlacementMode.BottomEdgeAlignedLeft
            : above ? FlyoutPlacementMode.Top : FlyoutPlacementMode.Bottom;
        Present(x, y, placement);
    }

    private void FocusSelection()
    {
        var selected = _menu.Items.OfType<X.ToggleMenuFlyoutItem>().FirstOrDefault(row => row.IsChecked);
        var row = selected ?? _menu.Items[0];
        if (row.IsLoaded) row.Focus(Ui.FocusState.Pointer);
        else row.Loaded += FocusWhenLoaded;
    }

    private void FocusWhenLoaded(object sender, Ui.RoutedEventArgs args)
    {
        var row = (X.MenuFlyoutItemBase)sender;
        row.Loaded -= FocusWhenLoaded;
        if (_menu.IsOpen) row.Focus(Ui.FocusState.Pointer);
    }

    protected override void OnPresented()
    {
        FocusSelection();
        if (Presenter is { } presenter) presenter.MaxHeight = _availableHeight;
    }
}
