using System.Drawing.Drawing2D;

namespace RouterTray;

internal static partial class AboutDiagram
{
    private const float PongFinish = 3.72f;
    private static readonly Color PongOrange = Color.FromArgb(255, 135, 23);

    // Serve, six paddle contacts, then the ball becomes the cup at centre court.
    private static readonly (float Time, float X, float Y, float Rail, float PaddleOffset)[] PongRally =
    [
        (.11f, 392, 100, 0, 0),
        (.66f, 330, 80, 112, 3),
        (1.32f, 454, 97, 70, -3),
        (1.92f, 330, 86, 112, 4),
        (2.47f, 454, 101, 70, -2),
        (2.98f, 330, 79, 112, 2),
        (3.44f, 454, 93, 70, -3),
        (PongFinish, 392, 91, 112, 0)
    ];

    private static void DrawPong(Graphics g, float t, Palette colors)
    {
        if (t <= 0 || t >= PongFinish + 1.47f)
        {
            return;
        }

        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var ball = PongPosition(t);
        DrawPongCourt(g, t, colors);
        DrawPongPaddle(g, t, false, colors.Blue);
        DrawPongPaddle(g, t, true, colors.Dark ? Color.FromArgb(74, 224, 202) : Color.FromArgb(0, 138, 150));
        DrawPongFace(g, t, ball, colors.Blue);
        DrawPongBall(g, t, ball);
        if (t > PongFinish)
        {
            DrawPongCup(g, t - PongFinish, colors);
        }
        g.Restore(state);
    }

    private static PointF PongPosition(float t)
    {
        // Reflect the destination across the rail to preserve speed and angle at each bounce.
        for (var i = 1; i < PongRally.Length; i++)
        {
            var end = PongRally[i];
            if (t > end.Time) continue;
            var start = PongRally[i - 1];
            var u = Clamp((t - start.Time) / (end.Time - start.Time));
            var y = Lerp(start.Y, 2 * end.Rail - end.Y, u);
            return new PointF(Lerp(start.X, end.X, u), y < 70 || y > 112 ? 2 * end.Rail - y : y);
        }
        return new PointF(392, 91);
    }

    private static float PongPulse(float t, float centre, float width)
    {
        var u = (t - centre) / width;
        return MathF.Exp(-u * u);
    }

    private static void DrawPongCourt(Graphics g, float t, Palette colors)
    {
        var opacity = Show(t, .025f, .33f, 3.70f, 4);
        if (opacity < .01f) return;

        var w = 76 * opacity;
        var h = 26 * Show(t, .01f, .215f, 3.70f, 4);
        var corner = Math.Min(6, Math.Min(w, h));
        using var background = new SolidBrush(Alpha(colors.Blue, opacity * (colors.Dark ? .10f : .045f)));
        g.FillRoundedRectangle(background, new RectangleF(392 - w, 91 - h, 2 * w, 2 * h), new SizeF(corner, corner));
        var rail = Alpha(colors.Sky, .73f * opacity);
        Line(g, rail, 393 - w, 91 - h, 391 + w, 91 - h, 1.4f);
        Line(g, rail, 393 - w, 91 + h, 391 + w, 91 + h, 1.4f);
        for (var i = -4; i <= 4; i++)
        {
            var y = 91 + i * 5.5f;
            var net = Alpha(colors.Sky, opacity * Step(h - Math.Abs(y - 91), 0, 4));
            Line(g, net, 392, y - 1.15f, 392, y + 1.15f, 1.65f);
        }
    }

    private static void DrawPongPaddle(Graphics g, float t, bool right, Color ink)
    {
        var opacity = Show(t, .14f, .40f, PongFinish, 4.03f);
        if (opacity < .01f) return;

        var sign = right ? -1 : 1;
        float y = 91, recoil = 0, impact = 0;
        for (var i = right ? 2 : 1; i < PongRally.Length - 1; i += 2)
        {
            var hit = PongRally[i];
            var age = t - hit.Time;
            y += (hit.Y + hit.PaddleOffset - 91) * Show(age, -.39f, -.048f, .08f, .50f);
            recoil += 2.7f * PongPulse(age, .065f, .051f) + 1.25f * PongPulse(age, -.14f, .067f);
            impact += PongPulse(age, 0, .048f);
            if (age is > 0 and < .54f)
            {
                DrawPongCaption(g, age, right, ink);
                var flash = Alpha(PongOrange, Show(age, 0, .025f, .075f, .22f));
                var r = 7 + 11 * Step(age, 0, .22f);
                for (var side = -1; side <= 1; side += 2)
                {
                    Line(g, flash, hit.X, hit.Y + side * r, hit.X, hit.Y + side * (r + 3), 1.65f);
                    Line(g, flash, hit.X + sign * r * .5f, hit.Y + side * r * .8f,
                        hit.X + sign * (r * .5f + 2), hit.Y + side * (r * .8f + 3), 1.65f);
                }
            }
        }

        var x = 392 - sign * (69.5f + recoil + 4 * (1 - opacity) - .55f * impact);
        var stretch = opacity * (1 - .15f * impact) + .095f * PongPulse(t, .39f, .069f);
        Line(g, Alpha(ink, opacity), x, y - 7.5f * stretch, x, y + 7.5f * stretch, 6 + 1.5f * impact);
        Line(g, Alpha(Color.White, .45f * opacity), x - .7f, y - 7.7f * stretch, x - .7f, y - 3.5f * stretch, 1.35f);
    }

    // Five-bit rows keep the arcade lettering independent of installed fonts and DPI.
    private static ReadOnlySpan<byte> PongGlyph(char letter) => letter switch
    {
        'P' => [30, 17, 17, 30, 16, 16, 16],
        'I' => [31, 4, 4, 4, 4, 4, 31],
        'O' => [14, 17, 17, 17, 17, 17, 14],
        'N' => [17, 25, 25, 21, 19, 19, 17],
        'G' => [14, 17, 16, 23, 17, 17, 14],
        _ => []
    };

    private static void DrawPongCaption(Graphics g, float age, bool right, Color ink)
    {
        var word = right ? "PONG" : "PING";
        var size = 1.65f * (.78f + .22f * Step(age, 0, .078f) + .085f * PongPulse(age, .086f, .043f));
        var x = (right ? 443 : 341) - 11.5f * size;
        var y = 58 - 3 * Step(age, 0, .11f) - 2 * Step(age, .22f, .54f) - 3.5f * size;
        using var pixels = new GraphicsPath(FillMode.Winding);
        foreach (var letter in word)
        {
            var row = 0;
            foreach (var bits in PongGlyph(letter))
            {
                for (var col = 0; col < 5; col++)
                {
                    if ((bits & (16 >> col)) != 0)
                        pixels.AddRectangle(new RectangleF(x + col * size, y + row * size, size, size));
                }
                row++;
            }
            x += size * 6;
        }
        using var fill = new SolidBrush(Alpha(ink, Show(age, 0, .055f, .30f, .54f)));
        g.FillPath(fill, pixels);
    }

    private static void DrawPongBall(Graphics g, float t, PointF ball)
    {
        var opacity = Show(t, .035f, .205f, PongFinish, PongFinish + .135f);
        if (opacity < .01f) return;
        for (var i = 13; i > 0; i--)
        {
            var tail = PongPosition(t - i * .0072f);
            Dot(g, Alpha(PongOrange, opacity * .34f * (1 - i / 14f)), tail.X, tail.Y, 3.58f * (1 - i / 17f));
        }

        var wall = Step(Math.Abs(ball.Y - 91), 17, 21);
        var paddle = Step(Math.Abs(ball.X - 392), 55, 62);
        var squash = .19f * (paddle - wall);
        var scale = Step(t, .035f, .205f) * (1 + .32f * Step(t, PongFinish, PongFinish + .135f));
        var state = g.Save();
        g.TranslateTransform(ball.X, ball.Y);
        g.ScaleTransform(scale * (1 - squash), scale * (1 + squash));
        Dot(g, Alpha(Color.FromArgb(216, 90, 0), opacity), 0, 0, 4.48f);
        Dot(g, Alpha(PongOrange, opacity), 0, -.25f, 3.86f);
        Dot(g, Alpha(Color.FromArgb(255, 241, 189), opacity), -1.15f, -1.65f, 1.17f);
        g.Restore(state);
    }

    private static void DrawPongFace(Graphics g, float t, PointF ball, Color ink)
    {
        var opacity = Show(t, .22f, .45f, 4.80f, 5.11f);
        if (opacity <= 0) return;
        var happy = Step(t, 3.75f, 3.96f);
        var dx = (ball.X - 392) / 39 * (1 - happy);
        var dy = (ball.Y - 91) / 14 * (1 - happy);
        using var smile = new Pen(Alpha(ink, opacity * happy), 2.05f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (var x = 278.5f; x < 300; x += 12)
        {
            Line(g, Alpha(ink, opacity * (1 - happy)), x + dx, 79.55f + dy, x + dx, 82.65f + dy, 3.1f);
            g.DrawBezier(smile, x - 2.4f, 81.2f, x - .8f, 77.7f, x + .8f, 77.7f, x + 2.4f, 81.2f);
        }
        smile.Width = 1.65f;
        g.DrawBezier(smile, 281.4f, 85.1f, 283.5f, 87.7f, 285.5f, 87.7f, 287.6f, 85.1f);
    }

    private static void DrawPongCup(Graphics g, float age, Palette colors)
    {
        var opacity = Show(age, .005f, .095f, 1.08f, 1.47f);
        if (opacity < .01f) return;
        var pop = Step(age, 0, .24f);
        var sink = Step(age, 1.08f, 1.47f);
        var size = (pop + .115f * PongPulse(age, .23f, .061f)) * (1 - .84f * sink);
        var bob = 1.35f * MathF.Sin((age - .25f) * 6) * pop * (1 - sink);
        var state = g.Save();
        g.TranslateTransform(392, 91 - 3 * pop + 12 * sink - bob);
        g.ScaleTransform(size, size);
        var edge = Alpha(Color.FromArgb(221, 119, 0), opacity);
        var shine = Alpha(Color.FromArgb(255, 224, 81), opacity);
        using var outline = new Pen(edge, 2.85f) { LineJoin = LineJoin.Round };
        for (var side = -1; side <= 1; side += 2)
        {
            g.DrawBezier(outline, 10 * side, -12, 20 * side, -15, 19 * side, -2, 8 * side, -1);
        }
        Line(g, edge, 0, 3, 0, 11, 5.4f);
        Line(g, Alpha(PongOrange, opacity), -6, 12, 6, 12, 4);
        Line(g, Alpha(colors.Blue, opacity), -8, 15.75f, 8, 15.75f, 5.5f);
        Line(g, shine, -3.7f, 15.75f, 3.7f, 15.75f, 2);

        using var bowl = new GraphicsPath();
        bowl.AddLine(-11.5f, -15, 11.5f, -15);
        bowl.AddBezier(10, -4, 8.6f, 8.6f, -8.6f, 8.6f, -10, -4);
        bowl.CloseFigure();
        using var gold = new LinearGradientBrush(new PointF(-12, 0), new PointF(12, 0), shine, Alpha(PongOrange, opacity));
        g.FillPath(gold, bowl);
        outline.Width = 1.45f;
        g.DrawPath(outline, bowl);
        Line(g, edge, -11, -15, 11, -15, 4.3f);
        Line(g, shine, -11, -15.8f, 11, -15.8f, 2.2f);
        Span<PointF> star = stackalloc PointF[10];
        for (var i = 0; i < star.Length; i++)
        {
            var angle = MathF.Tau * (i / 10f - .25f);
            var r = i % 2 == 0 ? 5.3f : 2.4f;
            star[i] = new PointF(r * MathF.Cos(angle), r * MathF.Sin(angle) - 5.4f);
        }
        using var white = new SolidBrush(Alpha(Color.FromArgb(255, 249, 217), opacity));
        g.FillPolygon(white, star);
        g.Restore(state);

        // Fixed launch offsets keep the confetti stable when frames are skipped.
        ReadOnlySpan<Color> inks = [colors.Blue, PongOrange, Color.FromArgb(25, 175, 158), colors.Sky, Color.Salmon];
        for (var i = 0; i < 24; i++)
        {
            var t = age - .025f - i * 7 % 13 * .012f;
            if (t is <= 0 or >= 1.12f) continue;
            var side = i % 2 == 0 ? -1 : 1;
            var x = 392 + side * (11 + (21 + i * 13 % 43) * (1 - MathF.Exp(-3.35f * t)));
            var y = 88 - (42 + i * 17 % 90) * t + 112 * t * t;
            var fade = Show(t, 0, .09f, .68f, 1.12f) * (1 - Step(y, 111, 128));
            var angle = i + t * side * (5 + i % 7);
            var dx = 1.65f * MathF.Sin(angle);
            var dy = 1.65f * MathF.Cos(angle);
            Line(g, Alpha(inks[i % inks.Length], fade), x - dx, y - dy, x + dx, y + dy, 2);
        }
    }
}
