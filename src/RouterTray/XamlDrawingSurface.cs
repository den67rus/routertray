using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

// Draw the same vector artwork at the island's current scale without allocating a bitmap per frame.
internal sealed class XamlDrawingSurface(X.Image image, double width, double height, Action<Graphics, Size> draw)
    : IDisposable
{
    private Bitmap? _surface;
    private WriteableBitmap? _bitmap;
    private byte[]? _pixels;
    private Stream? _output;

    public void Refresh()
    {
        if (image.XamlRoot is not { RasterizationScale: > 0 } root) return;
        var scale = root.RasterizationScale;
        int w = (int)Math.Round(width * scale);
        int h = (int)Math.Round(height * scale);
        if (_surface == null || _surface.Width != w || _surface.Height != h)
        {
            _surface?.Dispose();
            _output?.Dispose();
            _bitmap = new WriteableBitmap(w, h);
            _output = _bitmap.PixelBuffer.AsStream();
            _pixels = GC.AllocateUninitializedArray<byte>(w * h * 4, pinned: true);
            _surface = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb,
                Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, 0));
            image.Source = _bitmap;
        }

        using (var graphics = Graphics.FromImage(_surface))
        {
            draw(graphics, _surface.Size);
        }
        _output!.Position = 0;
        _output.Write(_pixels!);
        _bitmap!.Invalidate();
    }

    public void Dispose()
    {
        _output?.Dispose();
        _surface?.Dispose();
        image.Source = null;
        _output = null;
        _surface = null;
        _pixels = null;
        _bitmap = null;
    }
}
