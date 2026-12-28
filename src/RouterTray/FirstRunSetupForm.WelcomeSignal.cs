using System.Drawing.Drawing2D;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using X = Microsoft.UI.Xaml.Controls;
using Brush = System.Drawing.Brush;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    // The first sweep starts immediately. Repeats have a short quiet interval at the start.
    internal readonly record struct SignalPass(long Start, int Duration)
    {
        private long RepeatTime(long now) => (now - Start - Duration) % (2 * Duration);

        public float Progress(long now) => now < Start + Duration
            ? (now - Start) / (float)Duration
            : (RepeatTime(now) - Duration * .4f) / (Duration * 1.6f);

        public long Finish(long now)
        {
            if (now < Start + Duration)
            {
                return Start + Duration;
            }

            // Never start an extra pass for a response received during the quiet interval.
            var elapsed = RepeatTime(now);
            return elapsed < Duration * .4f ? now : now + 2 * Duration - elapsed;
        }
    }

    // Draw in the same 1000 x 119 coordinate space as the original diagram and its captions.
    private sealed class WelcomeSignal : IDisposable
    {
        private const int NetworkPass = 380;
        private const int RouterPass = 500;
        private const int BadgeDuration = 220;
        private readonly X.Image _image;
        private readonly XamlDrawingSurface _surface;
        private readonly bool _routerOnly;
        private XamlRoot? _root;
        private double _scale;
        private bool _active;
        private bool _rendering;
        private long? _confirmationAt;
        private bool _animateDetails;
        private WelcomePhase _phase;
        private WelcomeLink _link;
        private long _startedAt;
        private long _routerAt;
        private long _badgeAt;
        private long _retryAt;
        private bool Pending => _phase is WelcomePhase.Detecting or WelcomePhase.Searching;

        public bool ComputerRegistered { get; init; }

        public WelcomeSignal(X.Image image, bool routerOnly = false)
        {
            _image = image;
            _routerOnly = routerOnly;
            _surface = new XamlDrawingSurface(image, image.Width, image.Height, Draw);
            image.Loaded += OnLoaded;
            image.Unloaded += OnUnloaded;
            image.ActualThemeChanged += OnThemeChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _root = _image.XamlRoot;
            _scale = _root.RasterizationScale;
            _root.Changed += OnRootChanged;
            Refresh();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

        private void Detach()
        {
            Stop();
            if (_root is not null) _root.Changed -= OnRootChanged;
            _root = null;
        }

        private void OnThemeChanged(FrameworkElement sender, object args) => Refresh();

        private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
        {
            if (_scale == sender.RasterizationScale) return;
            _scale = sender.RasterizationScale;
            Refresh();
        }

        public void SetActive(bool active)
        {
            _active = active;
            Refresh();
        }

        public void SetStatus(WelcomePhase phase, WelcomeLink link)
        {
            if (phase == _phase && link == _link)
            {
                return;
            }

            // Let a fast response finish one pass. Labels, lookup and navigation never wait for it.
            var now = Environment.TickCount64;
            if (_phase == WelcomePhase.Missing && phase is WelcomePhase.Detecting or WelcomePhase.Searching)
            {
                _retryAt = now;
            }

            if (phase == WelcomePhase.Detecting)
            {
                Stop();
            }
            else if (phase == WelcomePhase.Searching)
            {
                _routerAt = _routerOnly || link == WelcomeLink.Ethernet
                    ? now : new SignalPass(_startedAt, NetworkPass).Finish(now);
            }
            else if (!_routerOnly && _rendering && Pending && phase is WelcomePhase.Found or WelcomePhase.Missing)
            {
                if (_phase == WelcomePhase.Detecting)
                {
                    _badgeAt = _routerAt = new SignalPass(_startedAt, NetworkPass).Finish(now);
                }
                else
                {
                    _badgeAt = new SignalPass(_routerAt, RouterPass).Finish(now);
                }
            }
            else
            {
                _badgeAt = now;
            }

            _phase = phase;
            _link = link;
            Refresh();
        }

        public void PlayConfirmation(int delay)
        {
            // A fast router response can arrive before the review page is loaded.
            _confirmationAt = Environment.TickCount64 + delay;
            Refresh();
        }

        private void Refresh()
        {
            if (!_active || !_image.IsLoaded)
            {
                Stop();
                return;
            }

            var now = Environment.TickCount64;
            _animateDetails = MotionEnabled;
            if (_confirmationAt is { } start)
            {
                _badgeAt = Math.Max(start, now);
                _confirmationAt = null;
            }
            if (_animateDetails && (Pending || now < _badgeAt + BadgeDuration) && !_rendering)
            {
                if (Pending) _startedAt = _routerAt = now;
                _rendering = true;
                CompositionTarget.Rendering += OnRendering;
            }
            else if (!_animateDetails)
            {
                Stop();
            }
            _surface.Refresh();
        }

        private void OnRendering(object? sender, object args)
        {
            if (!_rendering) return;
            if (!Pending && Environment.TickCount64 >= _badgeAt + BadgeDuration)
            {
                Stop();
            }
            _surface.Refresh();
        }

        private void Stop()
        {
            if (!_rendering) return;
            CompositionTarget.Rendering -= OnRendering;
            _rendering = false;
        }

        public void Dispose()
        {
            _active = false;
            Detach();
            _image.Loaded -= OnLoaded;
            _image.Unloaded -= OnUnloaded;
            _image.ActualThemeChanged -= OnThemeChanged;
            _surface.Dispose();
        }

        private void Draw(Graphics g, Size size)
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var contrast = SystemInformation.HighContrast;
            var colors = AboutDiagram.Palette.ForTheme(_image.ActualTheme == ElementTheme.Dark, contrast);
            var blue = colors.Blue;
            var muted = contrast ? SystemColors.GrayText : colors.Dark ? Color.FromArgb(108, 133, 155)
                : Color.FromArgb(178, 197, 214);
            using var surface = new SolidBrush(colors.Surface);
            var now = Environment.TickCount64;
            var moving = !ComputerRegistered && _rendering && (Pending || now < _badgeAt);
            var left = _phase == WelcomePhase.Detecting || now < _routerAt;
            var pulse = moving
                ? new SignalPass(left ? _startedAt : _routerAt, left ? NetworkPass : RouterPass).Progress(now)
                : -1f;
            using var pen = new Pen(blue, 4.8f)
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            };
            using var brush = new SolidBrush(blue);
            if (_routerOnly)
            {
                // Crop the same vector artwork to the router and its animated status badge.
                g.ScaleTransform(size.Width / 134f, size.Height / 100f);
                g.TranslateTransform(-776, -21);
                pen.Color = _phase is WelcomePhase.Detecting or WelcomePhase.Missing ? muted : blue;
                DrawRouter(g, pen, brush, surface, now, moving);
                return;
            }

            g.ScaleTransform(size.Width / 1000f, size.Height / 119f);
            DrawComputer(g, pen);
            if (_link == WelcomeLink.Ethernet)
            {
                DrawCable(g, pen, brush, surface, pulse);
            }
            else
            {
                var dots = colors.Sky;
                var inactive = contrast ? muted : colors.Dark ? Color.FromArgb(59, 84, 105) : Color.FromArgb(194, 224, 250);
                DrawDots(g, brush, 262, 440, left ? pulse : -1, _phase == WelcomePhase.Detecting ? inactive : dots, blue);
                DrawDots(g, brush, 544, 727, left ? -1 : pulse, _phase == WelcomePhase.Found ? dots : inactive, blue);
                DrawLink(g, pen, brush);
            }

            pen.Color = _phase is WelcomePhase.Detecting or WelcomePhase.Missing ? muted : blue;
            DrawRouter(g, pen, brush, surface, now, moving);
        }

        private static void DrawComputer(Graphics g, Pen pen)
        {
            g.DrawRoundedRectangle(pen, new Rectangle(126, 40, 79, 52), new Size(5, 5));
            g.DrawLines(pen, [new Point(126, 92), new(114, 104), new(116, 107), new(215, 107),
                new(217, 104), new(205, 92)]);
        }

        private void DrawLink(Graphics g, Pen pen, SolidBrush brush)
        {
            if (_link == WelcomeLink.Wifi)
            {
                brush.Color = pen.Color;
                Dot(g, brush, 492, 95, 3.3f);
                g.DrawBezier(pen, 483, 84, 488, 79, 496, 79, 501, 84);
                g.DrawBezier(pen, 475, 75, 484, 66, 500, 66, 509, 75);
                g.DrawBezier(pen, 466, 66, 480, 53, 504, 53, 518, 66);
            }
            else
            {
                g.DrawLines(pen, [new Point(469, 67), new(514, 67), new(504, 57)]);
                g.DrawLine(pen, 514, 67, 504, 77);
                g.DrawLines(pen, [new Point(515, 88), new(470, 88), new(480, 98)]);
                g.DrawLine(pen, 470, 88, 480, 78);
            }
        }

        private void DrawRouter(Graphics g, Pen pen, SolidBrush brush, SolidBrush surface, long now, bool moving)
        {
            g.DrawRoundedRectangle(pen, new Rectangle(782, 71, 106, 31), new Size(14, 14));
            g.DrawLine(pen, 806, 27, 806, 71);
            g.DrawLine(pen, 864, 27, 864, 71);
            g.DrawLine(pen, 797, 102, 797, 108);
            if (_phase is WelcomePhase.Detecting or WelcomePhase.Manual)
            {
                g.DrawLine(pen, 873, 102, 873, 108);
            }

            brush.Color = pen.Color;
            Dot(g, brush, 839, 86.5f, 3);
            Dot(g, brush, 854, 86.5f, 3);

            if ((Pending || moving) && _animateDetails && _retryAt > 0 && now - _retryAt < 140)
            {
                var remaining = 1 - (now - _retryAt) / 140f;
                DrawBadge(g, pen, brush, surface, 883, false, 1, remaining * remaining);
            }
            else if (_phase == WelcomePhase.Searching || (moving && !Pending && now >= _routerAt))
            {
                var t = _animateDetails ? Math.Max(0, now - _routerAt) / 190f : 0;
                g.TranslateTransform(881 + 6 * MathF.Sin(t), 92 + 3 * MathF.Sin(2 * t));
                Dot(g, surface, 0, 0, 18);
                pen.Width = 3.8f;
                g.DrawEllipse(pen, -13, -13, 26, 26);
                pen.Width = 6;
                g.DrawLine(pen, 10, 10, 21, 21);
            }
            else if (!Pending && !moving && _phase != WelcomePhase.Manual)
            {
                var progress = _rendering && _animateDetails
                    ? Math.Clamp((now - _badgeAt) / (float)BadgeDuration, 0, 1) : 1;
                if (ComputerRegistered && _phase == WelcomePhase.Found && progress > 0)
                {
                    // Leave the Ethernet plug visible next to the computer.
                    DrawBadge(g, pen, brush, surface, _link == WelcomeLink.Ethernet ? 197 : 211, true, progress);
                }
                DrawBadge(g, pen, brush, surface, 883, _phase == WelcomePhase.Found, ComputerRegistered ? 1 : progress);
            }
        }

        private static void Dot(Graphics g, Brush brush, float x, float y, float radius) =>
            g.FillEllipse(brush, x - radius, y - radius, radius * 2, radius * 2);

        private static void DrawDots(Graphics g, SolidBrush brush, float start, float end, float pulse,
            Color normal, Color signal)
        {
            for (var i = 0; i < 15; i++)
            {
                var x = start + (end - start) * i / 14;
                var strength = Math.Max(0, 1 - Math.Abs(i - pulse * 14) / 3.4f);
                brush.Color = normal;
                Dot(g, brush, x, 77.5f, 2.6f);
                if (strength > 0)
                {
                    brush.Color = Color.FromArgb((int)(255 * MathF.Sqrt(strength)), signal);
                    Dot(g, brush, x, 77.5f, 2.6f + 3.1f * strength);
                }
            }
        }

        // The cable and its moving highlight share a path, including the loop.
        private static readonly PointF[] Cable =
        [
            new(243, 98), new(335, 99), new(438, 117), new(499, 96),
            new(558, 75), new(547, 17), new(499, 17),
            new(451, 17), new(440, 75), new(499, 96),
            new(558, 117), new(669, 96), new(758, 96)
        ];

        private static void DrawCable(Graphics g, Pen pen, SolidBrush brush, SolidBrush surface, float pulse)
        {
            g.DrawRectangle(pen, 218, 92, 24, 12);
            g.DrawRectangle(pen, 758, 90, 24, 12);
            g.DrawLine(pen, 226, 92, 226, 104);
            g.DrawLine(pen, 234, 92, 234, 104);
            g.DrawLine(pen, 766, 90, 766, 102);
            g.DrawLine(pen, 774, 90, 774, 102);
            g.DrawBeziers(pen, Cable);
            using var gap = new Pen(surface, 11);
            g.DrawLine(gap, 485, 90, 513, 101);
            g.DrawLine(pen, 485, 90, 513, 101);
            if (pulse < 0)
            {
                return;
            }

            for (var i = 3; i > 0; i--)
            {
                var tail = pulse - i * .018f;
                if (tail >= 0)
                {
                    var point = CablePoint(tail);
                    brush.Color = Color.FromArgb(205 - i * 45, surface.Color);
                    Dot(g, brush, point.X, point.Y, 4 - .6f * i);
                }
            }

            var head = CablePoint(pulse);
            brush.Color = pen.Color;
            Dot(g, brush, head.X, head.Y, 7);
            Dot(g, surface, head.X, head.Y, 4);
        }

        private static PointF CablePoint(float pulse)
        {
            // Allocate twice as much travel time to each long run as to each half-loop.
            var u = pulse * 6;
            var (i, t) = u switch
            {
                < 2 => (0, u / 2),
                < 3 => (3, u - 2),
                < 4 => (6, u - 3),
                _ => (9, (u - 4) / 2)
            };
            var s = 1 - t;
            return new PointF(Cable[i].ToVector2() * (s * s * s) + Cable[i + 1].ToVector2() * (3 * s * s * t)
                + Cable[i + 2].ToVector2() * (3 * s * t * t) + Cable[i + 3].ToVector2() * (t * t * t));
        }

        private static void DrawBadge(Graphics g, Pen pen, SolidBrush brush, SolidBrush surface, int x, bool success, float progress,
            float visibility = 1)
        {
            var contrast = SystemInformation.HighContrast;
            brush.Color = contrast ? SystemColors.WindowText : success ? Color.FromArgb(16, 124, 16) : Color.FromArgb(225, 134, 0);
            pen.Color = contrast ? SystemColors.Window : Color.White;
            pen.Width = 4;
            var state = g.Save();
            g.TranslateTransform(x, 96);
            var scale = .68f + .32f * progress + .13f * MathF.Sin(MathF.PI * progress);
            g.ScaleTransform(scale * visibility, scale * visibility);
            Dot(g, surface, 0, 0, 21.5f);
            Dot(g, brush, 0, 0, 18);
            if (success)
            {
                var first = Math.Min(1, progress * 3);
                g.DrawLine(pen, -8, 0, -8 + 5.5f * first, 5.5f * first);
                if (progress > 1f / 3)
                {
                    var second = (progress * 3 - 1) / 2;
                    g.DrawLine(pen, -2.5f, 5.5f, -2.5f + 11.5f * second, 5.5f - 12 * second);
                }
            }
            else
            {
                g.DrawLine(pen, 0, -9, 0, 1);
                g.DrawLine(pen, 0, 8, 0, 8.1f);
            }

            g.Restore(state);
        }
    }
}
