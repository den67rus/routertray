using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

// Reuse one small backing surface. Nothing subscribes to the compositor while the header is idle.
internal sealed class AboutIllustration : IDisposable
{
    private readonly X.Image _image;
    private readonly AboutAnimation _animation = new();
    private readonly XamlDrawingSurface _surface;
    private bool _rendering;
    private bool _disposed;

    public AboutIllustration(X.Image image, X.Button laptop, X.Border wifi, X.Button router)
    {
        _image = image;
        _surface = new XamlDrawingSurface(image, AboutDiagram.Width, AboutDiagram.Height, Draw);
        AutomationProperties.SetName(laptop, UiText.SetupDeviceTitle);
        AutomationProperties.SetName(router, UiText.SetupStepRouter);
        laptop.Click += (_, _) => Activate(AboutMotion.Laptop);
        router.Click += (_, _) => Activate(AboutMotion.Router);
        wifi.PointerEntered += (_, _) => Activate(AboutMotion.Hover);
    }

    public void Start() => Activate(AboutMotion.Opening);

    private void Activate(AboutMotion motion)
    {
        if (_disposed || !_image.IsLoaded) return;
        long now = Environment.TickCount64;
        switch (motion)
        {
            case AboutMotion.Opening: _animation.Start(now); break;
            case AboutMotion.Hover: _animation.Hover(now); break;
            default: _animation.Click(motion, now); break;
        }
        Refresh();
    }

    public void Refresh()
    {
        if (_disposed || !_image.IsLoaded)
        {
            Stop();
            return;
        }
        _surface.Refresh();
    }

    private void Draw(Graphics graphics, Size size)
    {
        var colors = AboutDiagram.Palette.ForTheme(_image.ActualTheme == ElementTheme.Dark, SystemInformation.HighContrast);
        var (motion, time) = _animation.At(Environment.TickCount64);
        AboutDiagram.Draw(graphics, size, colors, motion, time);

        if (motion == AboutMotion.Idle)
        {
            Stop();
        }
        else if (!_rendering)
        {
            CompositionTarget.Rendering += OnRendering;
            _rendering = true;
        }
    }

    private void OnRendering(object? sender, object args) => Refresh();

    public void Stop()
    {
        if (!_rendering) return;
        CompositionTarget.Rendering -= OnRendering;
        _rendering = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _surface.Dispose();
    }
}
