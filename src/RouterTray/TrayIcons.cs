using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RouterTray;

internal sealed class TrayIcons : IDisposable
{
    private const float InactiveIconGrayscaleWeight = 0.55f;
    private const float InactiveIconBrightness = 1f - InactiveIconGrayscaleWeight;
    private Icon? _regular;
    private Icon? _inactive;
    private Icon? _newYear;
    private Icon? _inactiveNewYear;

    public Icon Get(DateTime localTime, bool active)
    {
        if (localTime is { Month: 12, Day: >= 20 } or { Month: 1, Day: <= 10 })
        {
            _newYear ??= LoadNewYearIcon();
            return active ? _newYear : _inactiveNewYear ??= CreateInactiveIcon(_newYear);
        }

        _regular ??= AppIconProvider.CreateIcon();
        return active ? _regular : _inactive ??= CreateInactiveIcon(_regular);
    }

    private static Icon LoadNewYearIcon()
    {
        using var stream = typeof(TrayIcons).Assembly.GetManifestResourceStream("RouterTray.NewYear.ico");
        return stream is null ? AppIconProvider.CreateIcon() : new Icon(stream, SystemInformation.SmallIconSize);
    }

    private static Icon CreateInactiveIcon(Icon source)
    {
        using var sourceBitmap = source.ToBitmap();
        using var grayscaleBitmap = new Bitmap(sourceBitmap.Width, sourceBitmap.Height);
        using var graphics = Graphics.FromImage(grayscaleBitmap);
        using var imageAttributes = new ImageAttributes();
        var grayscaleMatrix = new ColorMatrix(
            new[]
            {
                new[]
                {
                    0.299f * InactiveIconGrayscaleWeight,
                    0.299f * InactiveIconGrayscaleWeight,
                    0.299f * InactiveIconGrayscaleWeight,
                    0f,
                    0f
                },
                new[]
                {
                    0.587f * InactiveIconGrayscaleWeight,
                    0.587f * InactiveIconGrayscaleWeight,
                    0.587f * InactiveIconGrayscaleWeight,
                    0f,
                    0f
                },
                new[]
                {
                    0.114f * InactiveIconGrayscaleWeight,
                    0.114f * InactiveIconGrayscaleWeight,
                    0.114f * InactiveIconGrayscaleWeight,
                    0f,
                    0f
                },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[]
                {
                    InactiveIconBrightness,
                    InactiveIconBrightness,
                    InactiveIconBrightness,
                    0f,
                    1f
                }
            });

        imageAttributes.SetColorMatrix(grayscaleMatrix);
        graphics.DrawImage(
            sourceBitmap,
            new Rectangle(0, 0, grayscaleBitmap.Width, grayscaleBitmap.Height),
            0,
            0,
            sourceBitmap.Width,
            sourceBitmap.Height,
            GraphicsUnit.Pixel,
            imageAttributes);

        var iconHandle = grayscaleBitmap.GetHicon();
        try
        {
            using var temporaryIcon = Icon.FromHandle(iconHandle);
            return (Icon)temporaryIcon.Clone();
        }
        finally
        {
            _ = DestroyIcon(iconHandle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr iconHandle);

    public void Dispose()
    {
        _regular?.Dispose();
        _inactive?.Dispose();
        _newYear?.Dispose();
        _inactiveNewYear?.Dispose();
    }
}
