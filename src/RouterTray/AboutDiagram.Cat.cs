using System.Drawing.Drawing2D;

namespace RouterTray;

internal static partial class AboutDiagram
{
    private static void DrawCat(Graphics g, float t, Palette colors)
    {
        // The router case stretches into the face. Its LEDs and antennas stay attached.
        float morph = Show(t, .145f, .66f, 5.04f, 5.64f);
        float stretch = CatPop(morph, .8f);
        float center = 503.5f - 1.7f * stretch;
        float toss = Arc(t, 1.42f, 1.82f);
        float bob = -3.4f * Arc(t, .34f, .81f) + 2.3f * Arc(t, 1.17f, 1.43f)
                    - 4.1f * toss - 1.5f * Arc(t, 3, 3.55f);
        float tilt = 5.4f * (Show(t, .73f, 1, 1.15f, 1.38f) - Show(t, 2.75f, 3, 4.62f, 5.08f)) - 7.2f * toss;

        var state = g.Save();
        g.TranslateTransform(center, 103 + bob);
        g.RotateTransform(tilt);
        g.TranslateTransform(0, -103);
        DrawCatTail(g, t, colors);
        DrawCatHead(g, t, colors, morph, stretch);
        DrawCatPaws(g, t, colors);
        g.Restore(state);
        DrawCatHearts(g, t, colors);
    }

    private static float CatPop(float progress, float overshoot = 1.65f)
    {
        float q = Clamp(progress) - 1;
        return 1 + q * q * ((overshoot + 1) * q + overshoot);
    }

    private static void DrawCatTail(Graphics g, float t, Palette colors)
    {
        float scale = Show(t, .47f, .9f, 4.81f, 5.22f);
        if (scale < .01f) return;
        var state = g.Save();
        g.TranslateTransform(18, 98);
        g.ScaleTransform(scale, scale);
        float sway = MathF.Sin((t - .5f) * MathF.Tau * .65f);
        using var tail = new GraphicsPath();
        tail.AddBezier(-2, 0, 11, 7, 19, -2, 17 + 3 * sway, -10);
        tail.AddBezier(17 + 3 * sway, -10, 15 + 6 * sway, -18, 13 + 4 * sway, -21, 19 + 2 * sway, -24);
        using var pen = new Pen(colors.Blue, 5.3f) { EndCap = LineCap.Round };
        g.DrawPath(pen, tail);
        pen.Color = colors.Surface;
        pen.Width = 1.25f;
        g.DrawPath(pen, tail);
        g.Restore(state);
    }

    private static void DrawCatHead(Graphics g, float t, Palette colors, float morph, float stretch)
    {
        float top = 88 - 12 * stretch;
        float half = 26 - 3.6f * stretch;
        float diameter = 11.6f + 9.2f * stretch;
        var face = new RectangleF(-half, top, 2 * half, 103 - top);
        var corner = new SizeF(diameter, diameter);
        using var surface = new SolidBrush(colors.Surface);
        using var pen = new Pen(colors.Blue, 2.4f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.FillRoundedRectangle(surface, face, corner);
        g.DrawRoundedRectangle(pen, face, corner);

        float twitch = Arc(t, 1.02f, 1.2f) + Arc(t, 3.57f, 3.72f) + Arc(t, 3.85f, 4.06f);
        float glance = Show(t, .81f, 1.2f, 3.01f, 3.21f);
        float blink = Arc(t, .62f, .82f) + Arc(t, 1.36f, 1.6f) + Arc(t, 4.8f, 4.99f);
        float smile = Show(t, 2.98f, 3.23f, 4.19f, 4.45f);
        float blush = .22f + .67f * Show(t, 1.18f, 1.52f, 4.84f, 5.15f);
        using var pink = new SolidBrush(Alpha(Color.FromArgb(255, 153, 167), morph * blush));
        Color detail = Alpha(colors.Blue, morph);
        for (int side = -1; side <= 1; side += 2)
        {
            float ear = side * (15.35f - 2.1f * stretch);
            float tip = ear + side * (4.3f * stretch + (side == 1 ? twitch * 3.25f : 0));
            float y = 66.8f - 3.25f * morph + (side == 1 ? twitch * 3.35f : 0);
            ReadOnlySpan<PointF> outline = [
                new(ear - side * 9.7f * stretch, top), new(tip, y),
                new(ear + side * 7.55f * stretch, top + 5.1f * morph)
            ];
            g.FillPolygon(surface, outline);
            g.DrawLines(pen, outline);
            ReadOnlySpan<PointF> inner = [
                new(ear - side * 2 * morph, top), new(tip - side * morph, y + 5),
                new(ear + side * 4 * morph, top + 2.8f * morph)
            ];
            g.FillPolygon(pink, inner);
            float x = side * (half - 2);
            Line(g, detail, x, 91, x + side * 7 * morph, 89, 1.42f);
            Line(g, detail, x, 94, x + side * 7.35f * morph, 95.25f, 1.42f);
            g.FillEllipse(pink, side * 13 - 3, 91.6f, 6, 2.8f);

            float wink = side == 1 ? Show(t, 4.23f, 4.34f, 4.63f, 4.74f) : 0;
            float close = MathF.Max(smile, blink + wink);
            float eyeX = side * (4.75f + 4.07f * stretch) - 1.1f * glance;
            float eyeY = Lerp(95.65f, 88.05f, stretch);
            Dot(g, colors.Blue, eyeX, eyeY, (1.65f + .45f * stretch) * (1 - close));
            Dot(g, Alpha(colors.Surface, morph * (1 - close)), eyeX - .48f, eyeY - .76f, .59f);
            using var lid = new Pen(Alpha(colors.Blue, close), 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawBezier(lid, eyeX - 2.5f, eyeY + .44f, eyeX - 1, eyeY - 2, eyeX + 1, eyeY - 2, eyeX + 2.5f, eyeY + .44f);
        }
        for (int i = -1; i <= 1; i++)
            Line(g, Alpha(colors.Sky, morph), 4 * i, top + 1.3f, 4 * i, top + (i == 0 ? 4.15f : 3.08f), 1.8f);
        pen.Width = 1.43f;
        pen.Color = detail;
        g.DrawBezier(pen, -3.83f, 92.4f, -3.32f, 95, -.74f, 95.34f, 0, 92.48f);
        g.DrawBezier(pen, 0, 92.48f, .74f, 95.34f, 3.32f, 95, 3.83f, 92.4f);
        Line(g, detail, -.9f, 91.6f, .9f, 91.6f, 1.5f);
    }

    private static void DrawCatPaws(Graphics g, float t, Palette colors)
    {
        float size = Show(t, .46f, .82f, 4.95f, 5.34f);
        if (size < .01f) return;
        using var fill = new SolidBrush(colors.Surface);
        using var outline = new Pen(colors.Blue, 1.78f);
        var paw = new RectangleF(-4.42f, -3.46f, 8.84f, 7.25f);
        var corner = new SizeF(6.8f, 6.8f);
        for (int side = -1; side <= 1; side += 2)
        {
            float lift = side < 0 ? Show(t, 4.03f, 4.28f, 4.82f, 5.03f) : 0;
            float wave = MathF.Sin((t - 4.03f) * MathF.Tau * 2.18f) * lift;
            var state = g.Save();
            g.TranslateTransform(side * 11 - 8.8f * lift + 2.7f * wave, 103 - 7 * lift);
            g.RotateTransform(-38 * lift + 27 * wave);
            g.ScaleTransform(size, size);
            g.FillRoundedRectangle(fill, paw, corner);
            g.DrawRoundedRectangle(outline, paw, corner);
            if (lift > .5f)
            {
                var pink = Color.FromArgb(255, 158, 173);
                Dot(g, pink, 0, .82f, 1.34f);
                for (int i = -1; i <= 1; i++) Dot(g, pink, 1.9f * i, -1.1f, .63f);
            }
            else
            {
                Line(g, colors.Blue, -1.14f, 1.94f, -1.14f, 3.18f, .85f);
                Line(g, colors.Blue, 1.14f, 1.94f, 1.14f, 3.18f, .85f);
            }
            g.Restore(state);
        }
    }

    private static void DrawCatHearts(Graphics g, float t, Palette colors)
    {
        if (t is < 1.45f or > 5.09f) return;
        var pink = colors.Dark ? Color.FromArgb(255, 124, 152) : Color.FromArgb(237, 71, 116);
        float progress = Clamp((t - 1.45f) / 1.55f);
        var location = Flight(progress);
        if (t < 3)
        {
            foreach (float x in LinkDots)
            {
                float pulse = Clamp(1 - MathF.Abs(x - location.X + 10) / 32);
                if (pulse > 0) Dot(g, Alpha(pink, pulse), x, 90.6f, 1.12f + 1.16f * pulse);
            }
            DrawWifi(g, Alpha(pink, Show(t, 2.04f, 2.21f, 2.36f, 2.6f)));
            float trail = Show(t, 1.62f, 1.92f, 2.61f, 2.93f);
            for (int i = 1; i <= 5 && trail > 0; i++)
            {
                var point = Flight(progress - i * .023f);
                Dot(g, Alpha(pink, trail * (.93f - i * .13f)), point.X, point.Y, 1.89f - .23f * i);
            }
        }

        // One heart flies to the screen, beats three times, then shrinks back into it.
        float beat = .17f * Arc(t, 3.07f, 3.31f) + .14f * Arc(t, 3.43f, 3.67f) + .115f * Arc(t, 4.05f, 4.28f);
        float size = CatPop((t - 1.45f) / .31f) * (.71f + .22f * Step(t, 2.63f, 2.99f) + beat);
        using var heart = new GraphicsPath();
        heart.AddBezier(0, 8, -18, -3, -6, -13, 0, -6);
        heart.AddBezier(0, -6, 6, -13, 18, -3, 0, 8);
        using var fill = new SolidBrush(pink);
        Stamp(location.X, location.Y, size * (1 - Step(t, 4.72f, 5.09f)), -11 * MathF.Sin(MathF.Tau * Smooth(progress)));
        FloatUp(2.98f, 470, 77, -8, .48f);
        FloatUp(3.16f, 529, 66, 5, .56f);
        FloatUp(3.45f, 458, 86, -6, .4f);
        FloatUp(3.87f, 526, 70, 8, .42f);

        static PointF Flight(float phase)
        {
            float s = Smooth(Clamp(phase));
            return new PointF(Lerp(478, 284.5f, s), Lerp(87, 82, s) - 114 * s * (1 - s) - 3.15f * MathF.Sin(2 * MathF.Tau * s));
        }

        void FloatUp(float start, float x, float y, float drift, float scale)
        {
            float p = (t - start) / .93f;
            if (p is <= 0 or >= 1) return;
            fill.Color = Alpha(pink, 1 - Step(p, .54f, 1));
            Stamp(x + drift * (p + .1f * MathF.Sin(MathF.Tau * p)), y - 20 * p,
                scale * CatPop(p * 3), 12 * MathF.Sin(MathF.PI * p) * Math.Sign(drift));
        }

        void Stamp(float x, float y, float scale, float angle)
        {
            if (scale < .01f) return;
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(angle);
            g.ScaleTransform(scale, scale);
            g.FillPath(fill, heart);
            g.Restore(state);
        }
    }
}
