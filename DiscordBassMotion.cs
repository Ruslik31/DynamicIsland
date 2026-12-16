using static DynamicIsland.BassGesture.Kind;

namespace DynamicIsland;

// An independent copy of the idle/alert timing of the upstream mascot.
// Calls use Discord speaking state merely to wake the mascot, not a second audio capture.
internal sealed class DiscordBassMotion
{
    internal readonly Spring Sleep = new(0, 150, 24), Gaze = new(0, 250, 28);
    BassGesture _gesture;
    double _nap, _ear, _look, _dream, _blink, _blinkAt = -1, _greetAt = -1;
    bool _visible, _alert;

    internal void Aim(double now, bool visible, bool alert, bool hover)
    {
        if (!hover) Gaze.Target = 0;
        if (_visible == visible && _alert == alert) return;
        bool oldAlert = _alert;
        _visible = visible;
        _alert = alert;
        _gesture = default;
        Sleep.Target = 0;
        _nap = alert ? double.PositiveInfinity : now + 25;
        _ear = now + 3 + Random.Shared.NextDouble() * 4;
        _look = now + 7 + Random.Shared.NextDouble() * 5;
        _dream = _nap + 6 + Random.Shared.NextDouble() * 8;
        _blink = now + 3;
        _blinkAt = -1;
        if (!visible) _greetAt = -1;
        else if (hover && !oldAlert) Greet(now);
    }

    internal void Greet(double now)
    {
        _greetAt = now;
        _blink = now + 4;
    }

    internal bool Tick(double now, bool animate)
    {
        if (!_visible) return false;
        bool asleep = now >= _nap, changed = asleep != (Sleep.Target == 1);
        Sleep.Target = asleep ? 1 : 0;
        if (!animate || now < _gesture.Start + _gesture.Duration) return changed;
        static int Side() => Random.Shared.Next(2) == 0 ? -1 : 1;
        if (!asleep && now >= _nap - 1.35) _gesture = new(Yawn, now);
        else if (asleep && now >= _dream)
        {
            _gesture = new(Dream, now, Side());
            _dream = now + 12 + Random.Shared.NextDouble() * 16;
        }
        else if (!_alert && now < _nap - 4 && now >= _look)
        {
            _gesture = new(Look, now, Side());
            _look = now + 10 + Random.Shared.NextDouble() * 6;
        }
        else if (!_alert && now < _nap - 2 && now >= _ear)
        {
            _gesture = new(Twitch, now, Side());
            _ear = now + 5 + Random.Shared.NextDouble() * 5;
        }
        else if (!asleep && now >= _blink)
        {
            _blinkAt = now;
            _blink = now + 4 + 2 * Random.Shared.NextDouble();
        }
        else return changed;
        return true;
    }

    internal bool Animating(double now) => _visible &&
        (now < _gesture.Start + _gesture.Duration || now < _greetAt + .65 || now < _blinkAt + .19);
    internal BassGesture.Frame Gesture(double now) => _gesture.At(now);
    internal double Blink(double now) => Pulse(now - _blinkAt, .19);
    internal double Smile(double now) => Pulse(now - _greetAt, .65);
    static double Pulse(double seconds, double duration) =>
        seconds <= 0 || seconds >= duration ? 0 : Math.Sin(Math.PI * seconds / duration);
}