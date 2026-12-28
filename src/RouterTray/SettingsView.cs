using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using X = Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace RouterTray;

internal sealed partial class SettingsView : IDisposable
{
    private readonly SettingsForm _owner;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher;
    private readonly SettingsSession _session;
    private readonly FileLogger _logger;
    private readonly Func<ApplicationUpdateChannel, CancellationToken, Task<ApplicationUpdateCheckResult>> _checkForUpdates;
    private readonly bool _updatesManagedByPackage;
    private readonly CancellationTokenSource _updateCheckCancellation = new();
    private readonly TokenUrlLookup _lookup = new();
    private readonly X.ListView _profiles;
    private readonly X.ListView _bottom;
    private readonly X.SplitView _layout;
    private readonly X.Button _save;
    private readonly X.InfoBar _notice;
    private readonly X.Flyout _create = new();
    private readonly X.MenuFlyoutItem _remove = new() { Text = UiText.SettingsProfileRemove };
    private bool _disposed;
    private bool _navigating;
    private bool _compact;
    private int _page = -1;

    public X.Grid Root { get; }
    public AppSettings ResultSettings => _session.Settings.Clone();

    public SettingsView(SettingsForm owner, AppSettings settings, RouterNetworkBinding? currentNetwork,
        Func<ApplicationUpdateChannel, CancellationToken, Task<ApplicationUpdateCheckResult>> checkForUpdates,
        FileLogger logger, bool updatesManagedByPackage)
    {
        _owner = owner;
        _session = new SettingsSession(settings, currentNetwork);
        _logger = logger;
        _checkForUpdates = checkForUpdates;
        _updatesManagedByPackage = updatesManagedByPackage;

        using var stream = typeof(SettingsView).Assembly.GetManifestResourceStream("RouterTray.Settings.xaml")!;
        using var reader = new StreamReader(stream);
        Root = (X.Grid)XamlReader.Load(reader.ReadToEnd());
        _dispatcher = Root.DispatcherQueue;
        _layout = Find<X.SplitView>("Layout");
        _profiles = Find<X.ListView>("Profiles");
        _bottom = Find<X.ListView>("Bottom");
        _save = Find<X.Button>("Save");
        _notice = Find<X.InfoBar>("Notice");
        InitializeNavigation();
        InitializeApplication();
        InitializeEditor();
        var cancel = Find<X.Button>("Cancel");
        cancel.Content = UiText.SettingsCancel;
        cancel.Click += (_, _) => Cancel();
        _save.Click += (_, _) => Save();
        Root.SizeChanged += (_, e) => Resize(e.NewSize.Width, e.NewSize.Height);
        Root.PreviewKeyDown += KeyDown;
        ReloadProfiles();
    }

    private T Find<T>(string name) where T : FrameworkElement => (T)Root.FindName(name);
    private T Template<T>(string name) where T : FrameworkElement =>
        (T)((DataTemplate)Root.Resources[name]).LoadContent();
    private void Label(string name, string text) => Find<X.TextBlock>(name).Text = text;
    private void Show(string name, bool visible) =>
        Find<FrameworkElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private static void Describe(FrameworkElement element, string description)
    {
        AutomationProperties.SetName(element, description);
        X.ToolTipService.SetToolTip(element, description);
    }

    private void Notice(string message, X.InfoBarSeverity severity = X.InfoBarSeverity.Error)
    {
        _notice.Severity = severity;
        _notice.Message = message;
        _notice.IsOpen = true;
    }

    private bool Confirm(string message) => MessageBox.Show(_owner, message, UiText.SettingsTitle,
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void Post(Action action)
    {
        if (!_disposed && _owner.IsHandleCreated)
        {
            _owner.BeginInvoke(() =>
            {
                if (!_disposed) action();
            });
        }
    }

    // An island callback can run without a managed SynchronizationContext.
    private void OnUiThread(Action action) => _dispatcher.TryEnqueue(() =>
    {
        if (!_disposed) action();
    });

    private void InitializeNavigation()
    {
        Label("ProfilesTitle", UiText.SettingsProfiles);
        Label("ApplicationLabel", UiText.SettingsApplicationTab);
        Label("UpdatesLabel", UiText.SettingsUpdatesTab);
        Label("PaneTitle", UiText.SettingsProfiles);
        Label("CreateLabel", UiText.SettingsProfileAdd);
        AutomationProperties.SetName(_profiles, UiText.SettingsProfiles);
        AutomationProperties.SetName(_bottom, UiText.SettingsTitle);
        if (_updatesManagedByPackage)
        {
            _bottom.Items.RemoveAt(1);
        }

        Find<X.Button>("ShowPane").Click += (_, _) => _layout.IsPaneOpen = true;
        Find<X.Button>("HidePane").Click += (_, _) => _layout.IsPaneOpen = false;
        Describe(Find<X.Button>("HidePane"), UiText.SettingsCancel);
        var commands = new X.StackPanel { Spacing = 3 };
        commands.Children.Add(AddOption("\uE721", UiText.SettingsWizard, UiText.SettingsWizardHint, OpenWizard));
        commands.Children.Add(AddOption("\uE945", UiText.SettingsQuickAdd, UiText.SettingsQuickAddHint, QuickAdd));
        _create.FlyoutPresenterStyle = (Style)Root.Resources["AddPresenter"];
        _create.Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft;
        _create.Content = commands;
        Find<X.DropDownButton>("Create").Flyout = _create;

        _profiles.SelectionChanged += (_, _) =>
        {
            if (!_navigating && _profiles.SelectedItem is X.Grid { Tag: RouterProfile profile })
            {
                Navigate(-1, profile);
            }
        };
        _bottom.SelectionChanged += (_, _) =>
        {
            if (!_navigating && _bottom.SelectedIndex >= 0)
            {
                Navigate(_bottom.SelectedIndex);
            }
        };
    }

    private X.Button AddOption(string glyph, string title, string hint, Action execute)
    {
        var item = Template<X.Button>("AddOption");
        ((X.FontIcon)item.FindName("Icon")).Glyph = glyph;
        ((X.TextBlock)item.FindName("Label")).Text = title;
        ((X.TextBlock)item.FindName("Hint")).Text = hint;
        AutomationProperties.SetName(item, title);
        AutomationProperties.SetHelpText(item, hint);
        item.Click += (_, _) =>
        {
            _create.Hide();
            // Return to the WinForms message loop before entering a modal wizard.
            Post(execute);
        };
        return item;
    }

    public void FocusInitial()
    {
        if (_compact) Find<X.Button>("ShowPane").Focus(FocusState.Programmatic);
        else _profiles.Focus(FocusState.Programmatic);
    }

    public void ShowApplicationPage() => Navigate(0);

    private void Navigate(int page, RouterProfile? profile = null)
    {
        CommitEditor();
        if (_session.IsDraft && profile != _session.Editing)
        {
            if (!Confirm(UiText.SettingsDiscardDraft))
            {
                SyncNavigation();
                return;
            }
            _session.CancelDraft();
            ReloadProfiles();
        }

        _notice.IsOpen = false;
        _page = page;
        if (profile != null && _session.Editing != profile)
        {
            _session.Select(profile);
            LoadEditor();
        }
        SyncNavigation();
        if (page == 0) RefreshApplication();
        if (_compact) _layout.IsPaneOpen = false;
        Find<X.ScrollViewer>("Scroll").ChangeView(null, 0, null, true);
    }

    private void SyncNavigation()
    {
        _navigating = true;
        try
        {
            _profiles.SelectedIndex = _page >= 0 ? -1 : _session.IsDraft
                ? _session.Settings.Profiles.Count : _session.Settings.Profiles.IndexOf(_session.Editing);
            _bottom.SelectedIndex = _page;
            Show("Editor", _page == -1);
            Show("General", _page == 0);
            Show("Updates", _page == 1);
        }
        finally
        {
            _navigating = false;
        }
    }

    private void ReloadProfiles()
    {
        _page = -1;
        _navigating = true;
        _profiles.Items.Clear();
        foreach (var profile in _session.Settings.Profiles) AddRow(profile);
        if (_session.IsDraft) AddRow(_session.Editing);
        SyncNavigation();
        _profiles.ScrollIntoView(_profiles.SelectedItem);
        if (_compact) _layout.IsPaneOpen = false;
        Find<X.ScrollViewer>("Scroll").ChangeView(null, 0, null, true);
        LoadEditor();
    }

    private void AddRow(RouterProfile profile)
    {
        var row = Template<X.Grid>("ProfileItem");
        row.Tag = profile;
        _profiles.Items.Add(row);
        RefreshRow(row);
    }

    private static string DisplayName(RouterProfile profile) =>
        string.IsNullOrWhiteSpace(profile.Name) ? UiText.SettingsUnnamedProfile : profile.Name.Trim();

    private void RefreshRow(X.Grid row)
    {
        var profile = (RouterProfile)row.Tag;
        var name = DisplayName(profile);
        var draft = _session.IsDraft && profile == _session.Editing;
        var network = profile.Networks.FirstOrDefault(IsCurrent) ?? profile.Networks.FirstOrDefault();
        var summary = draft ? UiText.SettingsDraft : network == null ? UiText.SettingsNoBinding : NetworkName(network);
        ((X.FontIcon)row.FindName("Icon")).Glyph = draft ? "\uE707" :
            profile.IsBoundTo(_session.CurrentNetwork?.NetworkId) ? "\uE80F" :
            network != null ? "\uE839" : "\uE774";
        ((X.TextBlock)row.FindName("Name")).Text = name;
        ((X.TextBlock)row.FindName("Description")).Text = summary;
        Describe(row, $"{name} · {summary}");
    }

    private void Resize(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        var compact = width < 730;
        if (_compact != compact)
        {
            _compact = compact;
            _layout.DisplayMode = compact ? X.SplitViewDisplayMode.Overlay : X.SplitViewDisplayMode.Inline;
            _layout.IsPaneOpen = !compact;
            Show("ShowPane", compact);
            Show("HidePane", compact);
        }

        var narrow = (compact ? width : width - _layout.OpenPaneLength) < 570;
        Find<X.Grid>("Body").Margin = narrow || height < 480 ? new Thickness(16) : new Thickness(32, 24, 32, 24);
        var footer = Find<X.Grid>("Footer");
        footer.MinHeight = height < 480 ? 52 : 70;
        footer.Padding = new Thickness(narrow ? 16 : 32, 8, narrow ? 16 : 32, 8);
        Show("RouterIcon", !narrow);
        Show("WizardLabel", !narrow);
        Find<X.TextBlock>("Heading").FontSize = narrow ? 22 : 28;
        var name = Find<X.TextBox>("ProfileName");
        name.Width = narrow ? double.NaN : 204;
        name.Margin = narrow ? new Thickness(0,0,0,12) : new Thickness(0,0,16,0);
        X.Grid.SetColumnSpan(name, narrow ? 2 : 1);
        StackIfNarrow(Find<X.TextBox>("Endpoint"), narrow, 1);
        var login = Find<X.TextBox>("Login");
        X.Grid.SetColumnSpan(login, narrow ? 2 : 1);
        login.Margin = narrow ? new Thickness(0,0,0,12) : new Thickness(0,0,8,0);
        var pass = Find<X.PasswordBox>("Password");
        StackIfNarrow(pass, narrow, 1);
        pass.Margin = narrow ? new Thickness(0) : new Thickness(8,0,0,0);
        var channel = Find<X.ComboBox>("Channel");
        StackIfNarrow(channel, narrow, 2);
        channel.Width = narrow ? double.NaN : 200;
        channel.Margin = narrow ? new Thickness(0,10,0,0) : new Thickness(0);
        X.Grid.SetColumnSpan(Find<X.StackPanel>("ChannelText"), narrow ? 2 : 1);
        StackIfNarrow(Find<X.Button>("CheckUpdates"), narrow, 1);
        X.Grid.SetColumnSpan(Find<X.Grid>("StatusRow"), narrow ? 2 : 1);
    }

    private static void StackIfNarrow(FrameworkElement element, bool narrow, int column)
    {
        X.Grid.SetRow(element, narrow ? 1 : 0);
        X.Grid.SetColumn(element, narrow ? 0 : column);
        X.Grid.SetColumnSpan(element, narrow ? column + 1 : 1);
    }

    private void KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Count != 0) return;
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (_compact && _layout.IsPaneOpen) _layout.IsPaneOpen = false;
            else Cancel();
        }
        else if (e.Key == VirtualKey.Enter && e.OriginalSource is X.TextBox or X.PasswordBox)
        {
            e.Handled = true;
            Save();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lookup.Cancel();
        _updateCheckCancellation.Cancel();
        _updateCheckCancellation.Dispose();
        _create.Hide();
    }
}
