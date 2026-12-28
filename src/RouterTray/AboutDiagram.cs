using System.Drawing.Drawing2D;

namespace RouterTray;

internal static partial class AboutDiagram
{
    // Coordinates in the 560 × 350 design, cropped to the header illustration.
    internal const int Width = 312, Height = 106;
    internal readonly record struct Palette(Color Blue, Color Sky, Color Surface, bool Dark)
    {
        public static Palette ForTheme(bool dark, bool highContrast) => highContrast
            ? new(SystemColors.WindowText, SystemColors.WindowText, SystemColors.Window, dark)
            : dark
                ? new(Color.FromArgb(137, 226, 255), Color.FromArgb(76, 166, 226), Color.FromArgb(38, 38, 38), true)
                : new(Color.FromArgb(0, 107, 198), Color.FromArgb(104, 184, 252), Color.FromArgb(249, 249, 249), false);
    }

    private static readonly float[] LinkDots = [.. Enumerable.Range(0, 18)
        .Select(i => i < 9 ? Lerp(316.7f, 366.8f, i / 8f) : Lerp(417, 466.6f, (i - 9) / 8f))];

    public static void Draw(Graphics g, Size size, Palette colors, AboutMotion motion, float t)
    {
        var state = g.Save();
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(size.Width / (float)Width, size.Height / (float)Height);
        g.TranslateTransform(-236, -38);
        float press = Arc(t, 0, .145f);
        bool laptop = motion is AboutMotion.Laptop or AboutMotion.Pong;
        bool router = motion is AboutMotion.Router or AboutMotion.Cat;
        DrawLaptop(g, colors, laptop ? press : 0, motion == AboutMotion.Hover ? Arc(t, .57f, 1.13f) : 0);
        DrawConnection(g, colors, motion, t);
        if (motion == AboutMotion.Cat && t >= .145f)
        {
            DrawCat(g, t, colors);
        }
        else
        {
            DrawRouter(g, colors, router ? press : 0, motion, t);
        }
        if (motion == AboutMotion.Pong) DrawPong(g, t, colors);
        g.Restore(state);
    }

    private static void DrawLaptop(Graphics g, Palette colors, float press, float shine)
    {
        var state = g.Save();
        g.TranslateTransform(284.5f, 104.4f);
        g.ScaleTransform(1 + .038f * press, 1 - .11f * press);
        g.TranslateTransform(-284.5f, -104.4f);
        using var pen = new Pen(colors.Blue, 2.4f) { LineJoin = LineJoin.Round };
        var screen = new RectangleF(265.2f, 67.7f, 38.7f, 29);
        using var light = new SolidBrush(Alpha(colors.Sky, .23f * shine));
        g.FillRectangle(light, screen);
        g.DrawRoundedRectangle(pen, screen, new SizeF(5.2f, 5.2f));
        g.DrawLines(pen, [new PointF(265.2f, 96.7f), new(259.5f, 102.5f), new(260.5f, 104.4f),
            new(308.6f, 104.4f), new(309.6f, 102.5f), new(303.9f, 96.7f)]);
        g.Restore(state);
    }

    private static void DrawConnection(Graphics g, Palette colors, AboutMotion motion, float t)
    {
        float opacity = motion == AboutMotion.Pong ? 1 - Show(t, 0, .32f, 5.1f, 5.5f) : 1;
        if (opacity <= 0) return;
        for (int i = 0; i < LinkDots.Length; i++)
        {
            float u = i % 9 / 8f;
            float peak = motion switch
            {
                AboutMotion.Opening => i < 9 ? .24f + .38f * u : .77f + .5f * u,
                AboutMotion.Hover => .28f + .36f * (i < 9 ? 1 - u : u),
                _ => -1
            };
            float p = Smooth(1 - Math.Abs(t - peak) / .16f);
            Dot(g, Alpha(colors.Sky, opacity), LinkDots[i], 90.6f, 1.06f);
            if (p > 0) Dot(g, Alpha(colors.Blue, MathF.Sqrt(p)), LinkDots[i], 90.6f, 1.06f + 1.6f * p);
        }
        float wave = motion switch
        {
            AboutMotion.Opening => t - .49f,
            AboutMotion.Hover => t - .04f,
            _ => -1
        };
        DrawWifi(g, Alpha(colors.Blue, opacity), wave);
    }

    private static void DrawWifi(Graphics g, Color color, float wave = -1)
    {
        using var pen = new Pen(color) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 3; i++)
        {
            float pulse = Arc(wave - .072f * i, 0, .38f);
            float r = 7.9f + 5.45f * i + .9f * pulse;
            pen.Width = 2.5f + .85f * pulse;
            g.DrawArc(pen, 392 - r, 98.6f - r, 2 * r, 2 * r, 221, 98);
        }
        Dot(g, color, 392, 98.3f, 1.9f + .6f * Arc(wave, -.072f, .31f));
    }

    private static void DrawRouter(Graphics g, Palette colors, float press, AboutMotion motion, float t)
    {
        float arrival = motion switch
        {
            AboutMotion.Opening => t - 1.25f,
            AboutMotion.Hover => t - .62f,
            _ => -1
        };
        var state = g.Save();
        g.TranslateTransform(503.5f, 103);
        g.ScaleTransform(1 + .038f * press, 1 - .114f * press);
        g.TranslateTransform(-503.5f, -103);
        using var pen = new Pen(colors.Blue, 2.45f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawRoundedRectangle(pen, new RectangleF(477.5f, 88, 52, 15), new SizeF(11.6f, 11.6f));
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? 488.3f : 519;
            Line(g, colors.Blue, x, 88, x + (i == 0 ? -3.2f : 3.2f) * press, 66.8f);
            float pulse = Math.Max(press, Arc(arrival - i * .08f, 0, .31f));
            Dot(g, colors.Blue, 499 + 9.5f * i, 95.65f, 1.65f + pulse);
            if (arrival is >= 0 and < .46f)
            {
                float p = arrival / .46f, r = 4 + 11 * p;
                using var wave = new Pen(Alpha(colors.Sky, (1 - p) * (1 - p)), 1.65f);
                g.DrawArc(wave, x - r, 67 - r, r * 2, r * 2, 222, 96);
            }
        }
        g.Restore(state);
    }

    private static void Dot(Graphics g, Color color, float x, float y, float radius)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x - radius, y - radius, 2 * radius, 2 * radius);
    }

    private static void Line(Graphics g, Color color, float x, float y, float x2, float y2, float width = 2.4f)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, x, y, x2, y2);
    }

    private static Color Alpha(Color color, float amount) => Color.FromArgb((int)(color.A * Clamp(amount)), color);
    private static float Clamp(float x) => Math.Clamp(x, 0, 1);
    private static float Lerp(float a, float b, float u) => a + (b - a) * u;
    private static float Smooth(float x)
    {
        x = Clamp(x);
        return x * x * (3 - 2 * x);
    }
    private static float Step(float t, float a, float b) => Smooth((t - a) / (b - a));
    private static float Arc(float t, float a, float b) => t <= a || t >= b ? 0 : MathF.Sin(MathF.PI * (t - a) / (b - a));
    private static float Show(float t, float a, float b, float d, float e) => Step(t, a, b) * (1 - Step(t, d, e));
}
