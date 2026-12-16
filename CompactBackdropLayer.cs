using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DynamicIsland;

// The same effects as the player, with a shallower matrix/sky and a softer cover for the compact surfaces.
public sealed class CompactBackdropLayer : Grid
{
    Backdrop? _kind;
    Aura? _glow;
    DotMatrix? _matrix;
    StarField? _stars;
    CoverBackdrop? _cover;
    ImageSource? _art;
    IReadOnlyList<Color> _palette = CoverPalette.Plain;

    public double VirtualWidth { get; set; }
    public double VirtualOffset { get; set; }

    public CompactBackdropLayer()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    internal void Configure(Backdrop? kind)
    {
        if (_kind == kind) return;
        _kind = kind;
        Children.Clear();
        if (kind == Backdrop.Glow)
        {
            _glow ??= new Aura();
            _glow.Tint(_palette, new Duration(TimeSpan.Zero));
            Children.Add(_glow);
        }
        else if (kind == Backdrop.Cover)
        {
            _cover ??= new CoverBackdrop { Compact = true, Opacity = .8 };
            _cover.SetArt(_art, false);
            Children.Add(_cover);
        }
        else if (kind is { } visual)
        {
            if (visual.HasFlag(Backdrop.Stars))
            {
                _stars ??= new StarField { Compact = true, Opacity = .56 };
                _stars.AboveMatrix = visual.HasFlag(Backdrop.Matrix);
                Children.Add(_stars);
            }
            if (visual.HasFlag(Backdrop.Matrix))
            {
                _matrix ??= new DotMatrix { Compact = true, Rounding = 17, Opacity = .53 };
                _matrix.Tint(_palette, new Duration(TimeSpan.Zero));
                Children.Add(_matrix);
            }
        }
    }

    internal void Tint(IReadOnlyList<Color> palette, Duration duration)
    {
        _palette = palette;
        if (_kind == Backdrop.Glow) _glow?.Tint(palette, duration);
        if (_kind?.HasFlag(Backdrop.Matrix) == true) _matrix?.Tint(palette, duration);
    }

    internal void SetArt(ImageSource? art, bool animate)
    {
        _art = art;
        if (_kind == Backdrop.Cover) _cover?.SetArt(art, animate);
    }

    internal bool UsesSpectrum => IsVisible && _kind is Backdrop.Matrix or Backdrop.Stars or Backdrop.MatrixAndStars;

    internal bool Tick(Equalizer eq, SpectrumLevels levels, bool playing, double now, double dt)
    {
        if (_kind == Backdrop.Glow && _glow is { } glow)
        {
            glow.VirtualWidth = VirtualWidth;
            glow.VirtualOffset = VirtualOffset;
            return glow.Tick(eq, now, dt);
        }
        if (_kind == Backdrop.Cover && _cover is { } cover) return cover.Tick(eq, playing, now, dt);
        bool moving = false;
        if (_kind?.HasFlag(Backdrop.Stars) == true && _stars != null) moving |= _stars.Tick(levels, playing, now, dt);
        if (_kind?.HasFlag(Backdrop.Matrix) == true && _matrix != null) moving |= _matrix.Tick(levels);
        return moving;
    }
}
