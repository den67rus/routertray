using System.Drawing.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    // All parts of the demonstration share one timeline, even after a delayed frame.
    internal readonly record struct TrayPreviewFrame(long Elapsed)
    {
        public const int Duration = 3600;
        private const int Cycle = Duration + 5000;
        private const int FadeOut = 180;
        private const int OpenMenu = 960;
        private const int SelectPolicy = 2570;

        private long Milliseconds => Elapsed % Cycle;
        private bool ClosingMenu => Elapsed >= Cycle && Milliseconds < FadeOut;

        // Sleep until the next demonstration while the selected policy stays visible.
        public int NextTickDelay => Milliseconds >= Duration ? Cycle - (int)Milliseconds : 16;
        public float MenuOpacity => ClosingMenu ? 1 - Ease(0, FadeOut) : Ease(OpenMenu, OpenMenu + 180);
        public float IconHover => Ease(510, 720) * (1 - Ease(1340, 1610));
        public float IconPress => Ease(840, 905) * (1 - Ease(OpenMenu, OpenMenu + 80));
        public float RowPress => Ease(2450, 2520) * (1 - Ease(SelectPolicy, SelectPolicy + 100));
        public bool WorkSelected => ClosingMenu || Milliseconds >= SelectPolicy;
        public float RowHighlight => ClosingMenu ? 0 : 1 - Ease(SelectPolicy + 280, SelectPolicy + 550);
        public float CursorOpacity => ClosingMenu ? Ease(0, FadeOut) : 1 - Ease(3150, Duration);

        public PointF CursorPosition(PointF icon, PointF policy, float scale)
        {
            var approach = 1 - Ease(0, 760);
            var move = Ease(1340, 2130);
            var leave = Ease(3000, Duration);
            // Slightly curved strokes with a short pause over each target before pressing.
            return new PointF(
                float.Lerp(icon.X, policy.X, move) + scale * (103 * approach + 11 * MathF.Sin(move * MathF.PI) + 29 * leave),
                float.Lerp(icon.Y, policy.Y, move) + scale * (-58 * approach + 10 * MathF.Sin(approach * MathF.PI) + 16 * leave));
        }

        private float Ease(int start, int end)
        {
            var t = Math.Clamp((Milliseconds - start) / (float)(end - start), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }

    // A non-interactive example, independent of the user's router and active policy.
    private sealed class TrayMenuPreview : IDisposable
    {
        private const int HintDelay = 950;
        private const int DefaultRow = 1;
        private const int WorkRow = 3;
        private readonly X.Grid _menu;
        private readonly X.TextBlock _work;
        private readonly X.FontIcon _check;
        private readonly X.Border _hover;
        private readonly X.Border _iconHover;
        private readonly X.Border _iconPress;
        private readonly Microsoft.UI.Xaml.Shapes.Path _pointer;
        private readonly DispatcherTimer _timer = new();
        private bool _searching = true;
        private bool _active;
        private long _hintStart;

        public TrayMenuPreview(FirstRunSetupForm wizard)
        {
            var preview = wizard.Find<X.Viewbox>("TrayPreview");
            AutomationProperties.SetName(preview, UiText.SetupWelcomePreview);
            AutomationProperties.SetHelpText(preview, UiText.SetupWelcomePreviewDescription);
            wizard.Find<X.TextBlock>("PreviewPolicies").Text = UiText.MenuPolicies;
            wizard.Find<X.TextBlock>("PreviewDefault").Text = UiText.PolicyDefaultDisplay;
            wizard.Find<X.TextBlock>("PreviewDirect").Text = UiText.SetupWelcomeDirect;
            wizard.Find<X.TextBlock>("PreviewFamily").Text = UiText.SetupWelcomeFamily;
            _work = wizard.Find<X.TextBlock>("PreviewWork");
            _work.Text = UiText.SetupWelcomeWork;
            _menu = wizard.Find<X.Grid>("PreviewMenu");
            _check = wizard.Find<X.FontIcon>("PreviewCheck");
            _hover = wizard.Find<X.Border>("PreviewHover");
            _iconHover = wizard.Find<X.Border>("PreviewIconHover");
            _iconPress = wizard.Find<X.Border>("PreviewIconPress");
            _pointer = wizard.Find<Microsoft.UI.Xaml.Shapes.Path>("PreviewPointer");

            using var bitmap = wizard._formIcon.ToBitmap();
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            using var input = stream.AsRandomAccessStream();
            var icon = new BitmapImage();
            icon.SetSource(input);
            wizard.Find<X.Image>("PreviewIcon").Source = icon;

            _timer.Tick += OnTick;
            _menu.Loaded += OnLoaded;
            _menu.Unloaded += OnUnloaded;
            _menu.ActualThemeChanged += OnThemeChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs args) => ScheduleHint();
        private void OnUnloaded(object sender, RoutedEventArgs args) => _timer.Stop();
        private void OnThemeChanged(FrameworkElement sender, object args) => ScheduleHint();

        public void SetActive(bool active)
        {
            if (_active == active) return;
            _active = active;
            ScheduleHint();
        }

        public void SetSearching(bool searching)
        {
            if (_searching == searching) return;
            _searching = searching;
            ScheduleHint();
        }

        private void ScheduleHint()
        {
            _timer.Stop();
            if (!_active || !_menu.IsLoaded) return;
            if (!MotionEnabled)
            {
                Draw(new TrayPreviewFrame(TrayPreviewFrame.Duration));
                return;
            }

            Draw(new TrayPreviewFrame(0));
            if (_searching) return;

            // Give the connection diagram time to settle before drawing attention to the tray.
            _hintStart = Environment.TickCount64 + HintDelay;
            _timer.Interval = TimeSpan.FromMilliseconds(HintDelay);
            _timer.Start();
        }

        private void OnTick(object? sender, object args)
        {
            var frame = new TrayPreviewFrame(Environment.TickCount64 - _hintStart);
            Draw(frame);
            var delay = TimeSpan.FromMilliseconds(frame.NextTickDelay);
            if (_timer.Interval != delay) _timer.Interval = delay;
        }

        private void Draw(TrayPreviewFrame frame)
        {
            // The preview's Viewbox scales the entire 330 × 244 scene, including the pointer.
            const float rowHeight = 31, firstRow = 22;
            var target = new PointF(Math.Min(246, 90 + (float)_work.ActualWidth), firstRow + (WorkRow + .5f) * rowHeight);
            var cursor = frame.CursorPosition(new PointF(142, 215), target, 1);
            var pointer = (TranslateTransform)_pointer.RenderTransform;
            pointer.X = cursor.X;
            pointer.Y = cursor.Y;
            _pointer.Opacity = frame.CursorOpacity;

            _iconHover.Opacity = .18 * frame.IconHover;
            _iconPress.Opacity = .17 * frame.IconPress;
            _menu.Opacity = frame.MenuOpacity;
            var rise = 6 * (1 - frame.MenuOpacity);
            ((TranslateTransform)_menu.RenderTransform).Y = rise;
            var row = (int)Math.Floor((cursor.Y - firstRow - rise) / rowHeight);
            if (row is >= 1 and <= 4 && cursor.X is >= 35 and <= 265)
            {
                X.Grid.SetRow(_hover, row);
                _hover.Opacity = (.12 + .1 * frame.RowPress) * frame.RowHighlight;
            }
            else
            {
                _hover.Opacity = 0;
            }
            X.Grid.SetRow(_check, frame.WorkSelected ? WorkRow : DefaultRow);
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _menu.Loaded -= OnLoaded;
            _menu.Unloaded -= OnUnloaded;
            _menu.ActualThemeChanged -= OnThemeChanged;
        }
    }
}
