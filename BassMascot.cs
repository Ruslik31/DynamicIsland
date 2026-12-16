using System.Diagnostics;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static DynamicIsland.Shades;

namespace DynamicIsland;

// Draw only the features. The island keeps its own surface, glass, rim and hit area.
public sealed class BassMascot : FrameworkElement
{
    internal const double FaceInset = 36;
    internal const double RimHeadroom = 9;
    internal readonly record struct Pose(Rect Pill, double Gap, double Music, double Clock, double Gaze,
        double Sleep, double Blink, double Smile, PullLayout Pull = default, BassGesture.Frame Gesture = default, double FaceX = 0, bool EarsOnly = false, bool PocketEars = false, bool PausedMusic = false);

    internal readonly record struct PullLayout(double Stack, double Lift, double Zoom)
    {
        internal static PullLayout FromHeight(double height)
        {
            double extra = Math.Max(0, height - 34);
            // Separate the two rows vertically before bringing both to the center.
            double t = Math.Clamp((extra - 6) / 14, 0, 1);
            double stack = t * t * (3 - 2 * t);
            double lift = Math.Min(extra * .85, height * .19);
            return new(stack, lift, stack * Math.Min(extra / 66, 1));
        }
    }

    static readonly Brush Ice = Frozen(new LinearGradientBrush(Colors.White, Color.FromRgb(144, 212, 255), 90));
    static readonly Brush EarBlue = Frozen(new SolidColorBrush(Color.FromRgb(105, 166, 242)));
    static readonly Pen IdleEarEdge = Frozen(new Pen(new LinearGradientBrush(
        Color.FromRgb(211, 226, 249), Color.FromRgb(69, 84, 119), 90), .95) { LineJoin = PenLineJoin.Round });
    static readonly Pen EarEdge = Frozen(new Pen(new LinearGradientBrush(
        Color.FromRgb(211, 226, 249), Color.FromRgb(79, 98, 137), 90), 1.25) { LineJoin = PenLineJoin.Round });
    static readonly Pen Whisker = Stroke(White(.62), 1.25);
    static readonly Pen Lip = Stroke(Brushes.White, 1.65);
    static readonly Pen Lid = Stroke(Brushes.White, 2.15);
    static readonly Geometry Mouth = Frozen(Geometry.Parse("M-4.3 6 Q-2.15 9.2 0 6 Q2.15 9.2 4.3 6"));
    static readonly Geometry Closed = Frozen(Geometry.Parse("M-14 0 Q-10 4.5 -6 0 M6 0 Q10 4.5 14 0"));
    static readonly Geometry Happy = Frozen(Geometry.Parse("M-14 0 Q-10 -5 -6 0 M6 0 Q10 -5 14 0"));
    static readonly Geometry Heart = Frozen(Geometry.Parse("M0 3 C-8 -2 -3 -6 0 -3 C3 -6 8 -2 0 3"));
    static readonly Brush Pink = Frozen(new SolidColorBrush(Color.FromRgb(255, 119, 161)));
    static readonly Geometry Shell = Frozen(Geometry.Parse("M-14 .5 L-2 -7.25 Q.4 -8.45 1 -6.5 L3.5 .5"));
    static readonly Geometry Inner = Frozen(Geometry.Parse("M-8 .2 L-1.2 -4.5 L.5 .2 Z"));

    static Pen Stroke(Brush brush, double width) =>
        Frozen(new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    Pose _pose;
    BassRhythm.Frame _dance;
    readonly TranslateTransform _breath = new(), _origin = new(), _heart = new();
    readonly MatrixTransform _face = new(), _leftEar = new(), _rightEar = new();
    bool _activity, _playbackActive;
    internal bool CompactMusic { get; init; }
    internal bool PeeksAboveRim { get; init; }
    internal bool ControlledPose { get; init; }
    double _faceScale = 1;
    internal double FaceScale
    {
        get => _faceScale;
        set
        {
            if (_faceScale == value) return;
            _faceScale = value;
            InvalidateVisual();
        }
    }
    Brush? _tint;
    internal Brush? Tint
    {
        get => _tint;
        set
        {
            if (_tint == value) return;
            _tint = value;
            InvalidateVisual();
        }
    }
    internal bool AnimateExpressions { get; init; } = true;
    internal bool PlaybackActive
    {
        get => _playbackActive;
        set
        {
            if (_playbackActive == value) return;
            _playbackActive = value;
            if (ControlledPose) return;
            PaintExpression(0);
        }
    }

    internal Equalizer? Meter { get; set; }
    internal static Func<bool> AllowMotion { get; set; } = () => true;
    static bool AnimationsAllowed => SystemParameters.ClientAreaAnimation && AllowMotion();
    double Band(int band) => Meter?.Level(band) ?? 0;
    Brush Bars => Meter?.Fill ?? EarBlue;

    readonly DispatcherTimer _idleTick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Stopwatch _idleClock = new();
    readonly FrameLoop _expressions;
    BassGesture _idleGesture;
    double _idleNext = 4;
    bool _idleReady;

    public BassMascot()
    {
        _expressions = new FrameLoop(PaintExpression, 1d / 30);
        _idleTick.Tick += (_, _) =>
        {
            double now = _idleClock.Elapsed.TotalSeconds;
            if (!AnimationsAllowed)
            {
                _expressions.Stop();
                PaintExpression(0);
                return;
            }
            if (now < _idleNext) return;
            _idleGesture = new(now >= 25 ? BassGesture.Kind.Dream : BassGesture.Kind.Look, now,
                Random.Shared.Next(2) == 0 ? -1 : 1);
            _idleNext = now + Random.Shared.Next(5, 9);
            _expressions.Start();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!ControlledPose && AnimateExpressions && IsVisible && IsLoaded)
            {
                _idleClock.Restart();
                _idleNext = 4;
                _idleGesture = default;
                _idleReady = true;
                PaintExpression(0);
                _idleTick.Start();
            }
            else StopIdle();
            Breathe();
        };
        Loaded += (_, _) =>
        {
            if (ControlledPose || !AnimateExpressions || !IsVisible || _idleReady) return;
            _idleClock.Restart();
            _idleReady = true;
            PaintExpression(0);
            _idleTick.Start();
        };
        Unloaded += (_, _) => StopIdle();
        SizeChanged += (_, _) => { if (!ControlledPose) PaintExpression(0); };
    }

    void StopIdle()
    {
        _idleReady = false;
        _idleTick.Stop();
        _expressions.Stop();
        _idleClock.Stop();
    }

    bool PaintExpression(double dt)
    {
        double now = _idleClock.Elapsed.TotalSeconds;
        bool active = _idleReady && AnimationsAllowed;
        var gesture = active ? _idleGesture.At(now) : default;
        bool asleep = CompactMusic ? !PlaybackActive : active && now >= 25;
        double top = PeeksAboveRim ? RimHeadroom : 4;
        double bottom = PeeksAboveRim ? 34 + RimHeadroom : 34;
        Place(new(new Rect(0, top, ActualWidth, Math.Max(0, Math.Min(ActualHeight, bottom) - top)), PeeksAboveRim ? RimHeadroom : 5,
            CompactMusic ? 1 : 0, 0, 0, asleep ? 1 : 0, 0, 0, Gesture: gesture));
        return active && now < _idleGesture.Start + _idleGesture.Duration;
    }

    void Breathe()
    {
        bool sleeping = AnimateExpressions && IsVisible && !Activity && AnimationsAllowed && _pose.Sleep > .95;
        if (sleeping == _breath.HasAnimatedProperties) return;
        _breath.BeginAnimation(TranslateTransform.YProperty, sleeping ? new DoubleAnimation(0, -1.05, Motion.Ms(1850))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        } : null);
    }

    internal void Dance(BassRhythm.Frame frame)
    {
        if (_dance == frame) return;
        _dance = frame;
        InvalidateVisual();
    }

    internal bool Activity
    {
        get => _activity;
        set
        {
            if (_activity == value) return;
            _activity = value;
            Breathe();
            InvalidateVisual();
        }
    }

    internal void Place(Pose pose)
    {
        if (_pose == pose) return;
        _pose = pose;
        Breathe();
        InvalidateVisual();
    }

    bool _externalEars;
    internal bool ExternalEars
    {
        get => _externalEars;
        set
        {
            if (_externalEars == value) return;
            _externalEars = value;
            InvalidateVisual();
        }
    }

    internal const double MinimumPillWidth = 64;
    internal Pose CurrentPose => _pose;
    internal bool CanDrawEars => IsVisible && Opacity > .02 && _pose.Pill.Width >= MinimumPillWidth && EarRoom > 1;

    internal void DrawDetachedEars(DrawingContext dc)
    {
        if (!CanDrawEars) return;
        var pill = _pose.Pill;
        dc.PushTransform(new TranslateTransform(pill.Left + pill.Width / 2, pill.Top));
        DrawEars(dc, pill.Width / 2, _pose.Music * (1 - _pose.Sleep), snapshot: true);
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc) => DrawMascot(dc, !_externalEars);

    internal Rect DrawingBounds()
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) DrawMascot(context, true);
        return drawing.Bounds;
    }

    void DrawMascot(DrawingContext dc, bool drawEars)
    {
        Rect pill = _pose.Pill;
        if (pill.Width < MinimumPillWidth) return;
        double half = pill.Width / 2, mid = pill.Height / 2;
        double music = _pose.Music, clock = _pose.Clock * (1 - music);
        double playing = music * (1 - _pose.Sleep);
        BassGesture.Frame g = _pose.Gesture;
        _origin.X = pill.Left + half;
        _origin.Y = pill.Top;
        dc.PushTransform(_origin);
        if (drawEars) DrawEars(dc, half, playing);

        if (!Activity && !_pose.EarsOnly)
        {
            PullLayout pull = _pose.Pull;
            double x = _pose.FaceX + (23 * clock + 2.3 * _pose.Gaze) * (1 - pull.Stack);
            double look = g.Look * (1 - clock);
            double sway = playing * _dance.Sway;
            double nod = playing * _dance.Nod;
            double angle = 6 * look + 3.2 * sway + 8 * g.Shake;
            x += 3.4 * look + 1.8 * sway + 2.4 * g.Shake;
            double y = mid - 1.5 + _pose.Sleep - pull.Lift + 3.1 * nod - 1.2 * g.Yawn;
            double size = (ControlledPose ? 1 - .05 * music : PeeksAboveRim ? 1.12 : 1) - .19 * clock * (1 - pull.Stack) + .3 * pull.Zoom;
            dc.PushTransform(_breath);
            var face = Matrix.Identity;
            face.Scale(size * FaceScale, size * FaceScale * (1 - .12 * nod));
            if (angle != 0) face.Rotate(angle);
            face.Translate(x, y);
            _face.Matrix = face;
            dc.PushTransform(_face);
            DrawFace(dc, music);
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
    }

    double EarRoom => Math.Clamp(_pose.Gap - 1.4, 0, 19);

    Matrix EarMatrix(int side, double half, double room, double playing)
    {
        var g = _pose.Gesture;
        double flick = Math.Max(0, side * g.Ear);
        double band = Band(side < 0 ? 0 : 4);
        bool pocket = _pose.PocketEars || PeeksAboveRim && !ControlledPose;
        double fold = (pocket ? .12 : .42) * _pose.Sleep + .09 * _pose.Smile + .56 * g.Yawn +
            (pocket ? .12 : .32) * playing * (1 - band) + .38 * flick;
        if (side > 0) fold += .17 * _pose.Blink;
        fold = Math.Min(.86, fold);
        double h = room * (1 - fold);
        double tip = half * .58 + 4 * fold + 2 * flick + side * 2 * g.Shake;
        return new Matrix(side * (10 + .5 * h) / 14, 0, 0, h / 8, side * tip, 0);
    }

    internal void AppendEarRegions(Visual window, double dpi, List<Native.EarRegion> regions)
    {
        double room = EarRoom;
        if (!IsVisible || Opacity <= .02 || _pose.Pill.Width < MinimumPillWidth || room <= 1 ||
            VisualTreeHelper.GetParent(this) is not System.Windows.Controls.Canvas layer) return;
        var toWindow = layer.TransformToAncestor(window);
        double left = System.Windows.Controls.Canvas.GetLeft(this);
        double top = System.Windows.Controls.Canvas.GetTop(this);
        var pill = _pose.Pill;
        var origin = new Vector(pill.Left + pill.Width / 2 + (double.IsNaN(left) ? 0 : left),
            pill.Top + (double.IsNaN(top) ? 0 : top));
        double playing = _pose.Music * (1 - _pose.Sleep);
        for (int side = -1; side <= 1; side += 2)
        {
            var ear = EarMatrix(side, pill.Width / 2, room, playing);
            Point Pixel(double x, double y)
            {
                var point = toWindow.Transform(ear.Transform(new Point(x, y)) + origin);
                return new(point.X * dpi, point.Y * dpi);
            }
            // A tight hull around the stroked shell, with no slab between the two ears.
            var a = Pixel(-15.4, 1.2);
            var b = Pixel(-2.8, -8.35);
            var c = Pixel(1.7, -8.35);
            var d = Pixel(4.6, 1.2);
            double centerX = (a.X + b.X + c.X + d.X) / 4;
            double centerY = (a.Y + b.Y + c.Y + d.Y) / 4;
            int Out(double p, double center) => (int)(p < center ? Math.Floor(p) : Math.Ceiling(p));
            regions.Add(new(Out(a.X, centerX), Out(a.Y, centerY), Out(b.X, centerX), Out(b.Y, centerY),
                Out(c.X, centerX), Out(c.Y, centerY), Out(d.X, centerX), Out(d.Y, centerY)));
        }
    }

    void DrawEars(DrawingContext dc, double half, double playing, bool snapshot = false)
    {
        double room = EarRoom;
        if (room <= 1) return;
        for (int side = -1; side <= 1; side += 2)
        {
            BassGesture.Frame g = _pose.Gesture;
            MatrixTransform ear = snapshot ? new MatrixTransform() : side < 0 ? _leftEar : _rightEar;
            ear.Matrix = EarMatrix(side, half, room, playing);
            if (snapshot) ear.Freeze();
            dc.PushTransform(ear);
            dc.DrawGeometry(Brushes.Black, _pose.PocketEars || PeeksAboveRim && !ControlledPose ? EarEdge : IdleEarEdge, Shell);
            dc.PushOpacity(.78);
            dc.DrawGeometry(Tint ?? (_pose.Music > .5 ? Bars : EarBlue), null, Inner);
            if (g.Tint > 0)
            {
                dc.PushOpacity(g.Tint);
                dc.DrawGeometry((Meter?.Fill.Color is Color c && c.R > c.B) ? EarBlue : Pink, null, Inner);
                dc.Pop();
            }
            dc.Pop();
            dc.Pop();
        }
    }

    internal static double EyeBarHeight(double rest, double music, double level, double open) =>
        (rest + music * (3 + 11 * level - rest)) * open;

    void DrawFace(DrawingContext dc, double music)
    {
        BassGesture.Frame g = _pose.Gesture;
        double sleepy = Math.Max(_pose.Sleep, g.Squint);
        double happy = Math.Max(_pose.Smile, g.Enjoy);
        double shut = Math.Max(sleepy, happy);
        double open = Math.Max(0, 1 - 1.9 * shut) * (1 - .86 * _pose.Blink);
        if (shut > .3)
        {
            dc.PushOpacity(Math.Min(1, (shut - .3) * 3.2));
            dc.DrawGeometry(null, Lid, sleepy > happy ? Closed : Happy);
            dc.Pop();
        }
        if (g.Yawn > 0)
        {
            dc.PushOpacity(1 - g.Yawn);
            dc.DrawGeometry(null, Lip, Mouth);
            dc.Pop();
            dc.PushOpacity(g.Yawn);
            dc.DrawEllipse(null, Lip, new Point(0, 6), 3.2, 4.1 * g.Yawn);
            dc.Pop();
        }
        else dc.DrawGeometry(null, Lip, Mouth);
        for (int side = -1; side <= 1; side += 2)
        {
            double twitch = 2.1 * side * g.Whiskers;
            dc.DrawLine(Whisker, new(18 * side, 2), new(22 * side, 1 + twitch));
            dc.DrawLine(Whisker, new(18 * side, 5), new(21.5 * side, 6 + twitch));
            if (open < .08) continue;
            for (int n = -1; n <= 1; n++)
            {
                int band = n == 0 ? 0 : (side < 0 ? 2 : 3) + n;
                double rest = n == 0 ? 11 : 5.5;
                double level = _pose.PausedMusic ? 0 : Band(band);
                double h = EyeBarHeight(rest, music, level, open);
                double x = side * (10 + 3.8 * n);
                DrawBar(dc, x, h, music);
            }
        }
        if (_pose.Smile > .15)
        {
            dc.PushOpacity(_pose.Smile);
            _heart.X = 20;
            _heart.Y = -5 - 2 * _pose.Smile;
            dc.PushTransform(_heart);
            dc.DrawGeometry(Pink, null, Heart);
            dc.Pop();
            dc.Pop();
        }
    }

    void DrawBar(DrawingContext dc, double x, double height, double music)
    {
        var rect = new Rect(x - 1.35, -height / 2, 2.7, height);
        if (_pose.PausedMusic)
        {
            dc.DrawRoundedRectangle(Shades.White(.88), null, rect, 1.35, 1.35);
            return;
        }
        if (music > .5 && Meter?.Dots == true)
        {
            int dots = Math.Max(1, (int)Math.Round(height / 3.4));
            for (int i = 0; i < dots; i++)
                dc.DrawEllipse(Bars, null, new(x, (i - (dots - 1) / 2.0) * 3.4), 1.3, Math.Min(1.3, height / 2));
            return;
        }
        dc.DrawRoundedRectangle(Tint ?? (music > .5 ? Bars : Ice), null, rect, 1.35, 1.35);
    }
}
