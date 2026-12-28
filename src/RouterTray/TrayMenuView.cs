using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Windows.System;
using Xaml = Microsoft.UI.Xaml.Controls;
using Button = Microsoft.UI.Xaml.Controls.Button;
using TextBlock = Microsoft.UI.Xaml.Controls.TextBlock;
using Grid = Microsoft.UI.Xaml.Controls.Grid;

namespace RouterTray;

internal sealed partial class TrayMenuView
{
    private readonly Xaml.ToggleSwitch _automatic;
    private readonly Xaml.ListView _list;
    private readonly DataTemplate _choiceTemplate;
    private TrayMenuLayout? _layout;
    private bool _updating;

    public Grid Root { get; }
    public int PreferredWidth { get; private set; }
    public int HintHeight { get; private set; }
    public event Action<TrayItem>? Invoked;
    public event Action? Dismiss;

    public TrayMenuView()
    {
        using var stream = typeof(TrayMenuView).Assembly.GetManifestResourceStream("RouterTray.TrayMenu.xaml")!;
        using var reader = new StreamReader(stream);
        Root = (Grid)XamlReader.Load(reader.ReadToEnd());
        _choiceTemplate = (DataTemplate)Root.Resources["Choice"];
        _list = Find<Xaml.ListView>("Choices");
        _automatic = Find<Xaml.ToggleSwitch>("Automatic");
        _automatic.Toggled += (_, _) => ToggleAutomatic();
        Find<TextBlock>("AutomaticLabel").Tapped += (_, _) =>
        {
            if (_automatic.IsEnabled)
            {
                _automatic.IsOn = !_automatic.IsOn;
            }
        };
        _list.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is Grid { Tag: TrayItem { Enabled: true } item })
            {
                Invoked?.Invoke(item);
            }
        };
        Root.PreviewKeyDown += OnPreviewKeyDown;
        InitializeDevices();
        foreach (var command in new[] { TrayCommand.Profiles, TrayCommand.Interfaces, TrayCommand.Policies })
        {
            var header = Find<Button>(command.ToString());
            header.Click += (_, _) => Invoked?.Invoke((TrayItem)header.Tag);
        }
        foreach (var item in TrayMenuLayout.Footer)
        {
            var button = Find<Button>(item.Command.ToString());
            AutomationProperties.SetName(button, item.Text);
            Find<TextBlock>(item.Command + "Label").Text = item.Text;
            button.Click += (_, _) => Invoked?.Invoke(item);
        }
    }

    public void MeasureMenu(int availableWidth)
    {
        // Divide the space left after translation equally between the three touch targets.
        var buttons = TrayMenuLayout.Footer.Select(item => Find<Button>(item.Command.ToString())).ToArray();
        double contentWidth = 2; // Two separators.
        foreach (var button in buttons)
        {
            button.Padding = new Thickness(0);
            button.Measure(new Windows.Foundation.Size(double.PositiveInfinity, 40));
            contentWidth += button.DesiredSize.Width;
        }
        PreferredWidth = Math.Max(360, (int)Math.Ceiling(contentWidth + 72));
        double inset = Math.Max(0, (Math.Min(PreferredWidth, availableWidth) - contentWidth - 10) / 6);
        foreach (var button in buttons)
        {
            button.Padding = new Thickness(inset, 0, inset, 0);
        }

        // Measure translated text at the actual flyout width, including its margins.
        SetHintLayout(compact: false);
        var hint = Find<Grid>("PinHint");
        var visibility = hint.Visibility;
        hint.Visibility = Visibility.Visible;
        hint.Measure(new Windows.Foundation.Size(Math.Min(PreferredWidth, availableWidth), double.PositiveInfinity));
        HintHeight = (int)Math.Ceiling(hint.DesiredSize.Height);
        hint.Visibility = visibility;
    }

    private T Find<T>(string name) where T : FrameworkElement => (T)Root.FindName(name);

    // The tray opens on a pointer click. WinUI shows the focus visual when the user presses Tab or an arrow.
    public void FocusHeader() => Find<Button>("Profiles").Focus(FocusState.Pointer);

    private void ToggleAutomatic()
    {
        if (!_updating && _layout?.Automatic is { Enabled: true } item && item.Selected != _automatic.IsOn)
        {
            Invoked?.Invoke(item);
        }
    }

    public void Update(TrayMenuState state, TrayMenuLayout layout, bool opening)
    {
        bool reset = opening || _layout?.Expanded != layout.Expanded;
        bool changed = reset || _layout!.ListHeight != layout.ListHeight || !_layout.Choices.SequenceEqual(layout.Choices);
        var previousLayout = _layout;
        _layout = layout;
        UpdateDevices(state, layout, previousLayout, opening);
        UpdateHeader(state.Header(TrayCommand.Profiles), "Profile");
        var adapter = state.Header(TrayCommand.Interfaces);
        UpdateHeader(adapter, "Interface");
        Find<Xaml.FontIcon>("Adapter").Glyph = adapter.Glyph == TrayGlyph.Wired ? "\uE839" : "\uE701";
        UpdateHeader(state.Header(TrayCommand.Policies), "Policy");

        var picker = Find<Button>("ProfilePicker");
        picker.Visibility = VisibleIf(layout.ProfileSummary != null);
        if (layout.ProfileSummary is { } summary)
        {
            if (!summary.Equals(picker.Tag))
            {
                Wire(picker, summary);
                Find<TextBlock>("ProfileName").Text = summary.Text;
                Find<TextBlock>("ProfileMode").Text = summary.Value;
            }
            Find<Xaml.FontIcon>("PickerArrow").Glyph = layout.ShowProfileChoices ? "\uE70E" : "\uE70D";
        }
        bool profiles = layout.ShowProfileChoices;
        Find<Grid>("AutomaticRow").Visibility = VisibleIf(profiles);
        Find<TextBlock>("AutomaticLabel").Text = layout.Automatic.Text;
        AutomationProperties.SetName(_automatic, layout.Automatic.Text);
        _automatic.IsEnabled = layout.Automatic.Enabled;
        _updating = true;
        try
        {
            _automatic.IsOn = layout.Automatic.Selected;
        }
        finally
        {
            _updating = false;
        }

        if (!changed)
        {
            return;
        }
        int listRow = layout.Expanded switch
        {
            TrayCommand.Interfaces => 5,
            TrayCommand.Policies => 7,
            _ => 2
        };
        Grid.SetRow(_list, listRow);
        _list.TabIndex = profiles ? 3 : listRow;
        _list.Margin = profiles ? new Thickness(10, 5, 10, 1) : new Thickness(10, 4, 10, 8);
        _list.Visibility = layout.ListHeight == 0 ? Visibility.Collapsed : Visibility.Visible;
        _list.Height = layout.ListHeight;
        var focused = !reset && Root.IsLoaded && FocusManager.GetFocusedElement(Root.XamlRoot) is Xaml.ListViewItem row
            ? row.Tag as TrayItem : null;
        Xaml.ListViewItem? restoreFocus = null;
        _list.Items.Clear();
        foreach (var choice in layout.Choices)
        {
            var content = (Grid)_choiceTemplate.LoadContent();
            content.Tag = choice;
            var text = (TextBlock)content.FindName("Label");
            text.Text = choice.Text;
            ((Xaml.FontIcon)content.FindName("Check")).Visibility =
                choice.Selected ? Visibility.Visible : Visibility.Collapsed;
            var container = new Xaml.ListViewItem
            {
                Content = content, Tag = choice, IsEnabled = choice.Enabled,
                MinHeight = 0, Height = TrayMenuLayout.RowHeight, Padding = new Thickness(16, 0, 10, 0),
                HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch
            };
            Xaml.ToolTipService.SetToolTip(container, choice.Text);
            AutomationProperties.SetName(container, choice.Text);
            _list.Items.Add(container);
            if (choice.Enabled && choice.Command == focused?.Command && choice.Id == focused.Id)
            {
                restoreFocus = container;
            }
            if (choice.Selected)
            {
                _list.SelectedItem = container;
            }
        }
        if (restoreFocus != null)
        {
            _list.ScrollIntoView(restoreFocus);
            _list.UpdateLayout();
            restoreFocus.Focus(FocusState.Keyboard);
        }
        else if (_list.SelectedItem != null)
        {
            _list.ScrollIntoView(_list.SelectedItem);
        }
    }

    private void UpdateHeader(TrayItem item, string prefix)
    {
        var header = Find<Button>(item.Command.ToString());
        header.Tag = item;
        header.IsEnabled = item.Enabled;
        AutomationProperties.SetName(header, item.Caption);
        Find<TextBlock>(prefix + "Title").Text = item.Text;
        if (item.Value != null)
        {
            Find<TextBlock>(prefix + "Value").Text = item.Value;
            Xaml.ToolTipService.SetToolTip(header, item.Caption);
        }
        bool open = _layout!.Expanded == item.Command;
        Find<Xaml.FontIcon>(prefix + "Arrow").Glyph = open ? "\uE70E" : "\uE76C";
    }

    public void SetAcrylic(bool enabled) => Find<Xaml.Border>("Surface").Opacity = enabled ? 0.86 : 1;

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_layout?.Page != null && (e.Key == VirtualKey.Escape ||
            e.Key == VirtualKey.Left && FocusManager.GetFocusedElement(Root.XamlRoot) is Button))
        {
            e.Handled = true;
            Invoked?.Invoke(new TrayItem(TrayCommand.Back, UiText.TrayBack));
            return;
        }
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Dismiss?.Invoke();
            return;
        }

        var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
        if (e.Key == VirtualKey.Enter && focused is Xaml.ToggleSwitch && _automatic.IsEnabled)
        {
            e.Handled = true;
            _automatic.IsOn = !_automatic.IsOn;
        }
        else if (_layout is { ProfileSummary: { } picker, Page: null } &&
                 (focused is Button { Tag: TrayItem { Command: TrayCommand.ProfilePicker } } ||
                  focused is Xaml.ListViewItem or Xaml.ToggleSwitch) &&
                 (e.Key == VirtualKey.Left && _layout.ShowProfileChoices ||
                  e.Key == VirtualKey.Right && !_layout.ShowProfileChoices))
        {
            e.Handled = true;
            Find<Button>("ProfilePicker").Focus(FocusState.Keyboard);
            Invoked?.Invoke(picker);
        }
        else if (focused is Button { Tag: TrayItem { IsSection: true } header } && e.Key == VirtualKey.Right &&
            header.Command != _layout?.Expanded)
        {
            e.Handled = true;
            Invoked?.Invoke(header);
        }
        else if (e.Key == VirtualKey.Left && _layout is { Page: null, Expanded: not TrayCommand.None } layout &&
                 (focused is Xaml.ListViewItem || focused is Xaml.ToggleSwitch ||
                  focused is Button { Tag: TrayItem item } && item.Command == layout.Expanded))
        {
            var button = Find<Button>(layout.Expanded.ToString());
            e.Handled = true;
            button.Focus(FocusState.Keyboard);
            Invoked?.Invoke((TrayItem)button.Tag);
        }
        else if (e.Key is VirtualKey.Down or VirtualKey.Up ||
                 e.Key is VirtualKey.Right or VirtualKey.Left && focused is Button)
        {
            bool next = e.Key is VirtualKey.Down or VirtualKey.Right;
            if (focused is Xaml.ListViewItem row)
            {
                // Let ListView handle arrows within the list, then leave it at either end.
                int index = _list.Items.IndexOf(row);
                if (_layout!.Choices.Where((_, i) => next ? i > index : i < index).Any(c => c.Enabled))
                {
                    return;
                }
            }
            var direction = next ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous;
            e.Handled = FocusManager.TryMoveFocus(direction, new FindNextElementOptions { SearchRoot = Root });
        }
    }
}
