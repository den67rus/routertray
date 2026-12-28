namespace RouterTray;

internal enum AboutMotion { Idle, Opening, Hover, Laptop, Router, Pong, Cat }

// One clock for the whole drawing. A slow frame may skip a pose, never delay a click.
internal sealed class AboutAnimation
{
    private const int ClickGap = 650;
    private AboutMotion _motion;
    private long _started;
    private AboutMotion _device;
    private long _lastClick;
    private int _clicks;

    public void Start(long now)
    {
        _clicks = 0;
        Play(AboutMotion.Opening, now);
    }

    public void Hover(long now)
    {
        if (At(now).Motion is AboutMotion.Idle or AboutMotion.Opening)
        {
            Play(AboutMotion.Hover, now);
        }
    }

    public void Click(AboutMotion device, long now)
    {
        if (At(now).Motion is AboutMotion.Pong or AboutMotion.Cat) return;

        if (device != _device || now - _lastClick > ClickGap) _clicks = 0;
        _lastClick = now;
        _device = device;
        if (++_clicks == 3)
        {
            _clicks = 0;
            Play(device == AboutMotion.Laptop ? AboutMotion.Pong : AboutMotion.Cat, now);
        }
        else
        {
            Play(device, now);
        }
    }

    private void Play(AboutMotion motion, long now)
    {
        _started = now;
        _motion = motion;
    }

    public (AboutMotion Motion, float Time) At(long now)
    {
        long ms = now - _started;
        int duration = _motion switch
        {
            AboutMotion.Opening => 1720,
            AboutMotion.Hover => 1130,
            AboutMotion.Laptop or AboutMotion.Router => 220,
            AboutMotion.Pong => 5500,
            AboutMotion.Cat => 5640,
            _ => 0
        };
        return ms >= duration ? (AboutMotion.Idle, 0) : (_motion, ms / 1000f);
    }
}
