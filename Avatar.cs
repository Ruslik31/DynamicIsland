using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

/// <summary>Картинки аватарок с CDN Discord: одна на адрес, грузятся сами и перерисовывают тех, кто их ждёт.</summary>
static class AvatarImages
{
    const string AllowedHost = "cdn.discordapp.com";
    const int DecodeWidth = 128;

    // UI thread only. A 128px square BGRA avatar uses about 64 KiB before WPF overhead.
    const int Capacity = 128;
    static readonly Dictionary<string, LinkedListNode<(string Url, BitmapImage Image)>> Cache = [];
    static readonly LinkedList<(string Url, BitmapImage Image)> Recent = new();

    public static ImageSource? Get(string? url, Avatar owner)
    {
        var target = new WeakReference<Avatar>(owner);
        return Get(url, image =>
        {
            if (target.TryGetTarget(out var avatar) && avatar.Source == url) avatar.Show(image);
        });
    }

    internal static BitmapSource? Get(string? url, Action<BitmapSource> ready)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps || uri.Host != AllowedHost) return null;

        if (Cache.TryGetValue(url, out var node))
        {
            Recent.Remove(node);
            Recent.AddFirst(node);
        }
        else
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = uri;
                bitmap.DecodePixelWidth = DecodeWidth;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                node = Recent.AddFirst((url, bitmap));
                Cache.Add(url, node);
                if (Cache.Count > Capacity)
                {
                    Cache.Remove(Recent.Last!.Value.Url);
                    Recent.RemoveLast();
                }
            }
            catch (Exception ex) { App.Log(ex); return null; }
        }

        var image = node.Value.Image;
        if (!image.IsDownloading) return image.PixelWidth > 0 ? image : null;
        image.DownloadCompleted += Completed;
        image.DownloadFailed += Failed;
        return null;

        void Detach()
        {
            image.DownloadCompleted -= Completed;
            image.DownloadFailed -= Failed;
        }

        void Completed(object? sender, EventArgs e)
        {
            Detach();
            if (image.PixelWidth > 0) ready(image);
        }

        void Failed(object? sender, ExceptionEventArgs e)
        {
            Detach();
            if (node.List is null) return;
            Recent.Remove(node);
            Cache.Remove(url);
        }
    }
}

public enum AvatarStatus
{
    None, Muted, Deafened, ServerMuted,
}

/// <summary>Круглая аватарка с кольцом, которое вспыхивает, пока человек говорит, и значком выключенного звука.</summary>
public sealed class Avatar : FrameworkElement
{
    // Размеры подобраны целыми пикселями: у крошечной аватарки любая дробная граница даёт мыло или лесенку
    const double RingRoom = 2, RingWidth = 2, DimmedOpacity = 0.45;
    const double BadgeShare = 0.46, BadgeOffset = 0.62, BadgeCut = 1, GlyphShare = 0.8, BadgeStroke = 3.2;
    static readonly Color Speak = Color.FromRgb(0x30, 0xD1, 0x58);
    static readonly Brush RingBrush = Frozen(new SolidColorBrush(Speak));
    static readonly Brush WarningBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)));
    static readonly Brush ServerMuteBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
    const double LiveWidthShare = 0.5, LiveHeightShare = 0.235, LiveInsetX = 0.03, LiveInsetY = 0.07, LiveCut = 0.9, LiveRadius = 2, LiveTextShare = 0.78;
    static readonly Typeface LetterFace = new("Segoe UI Semibold");
    static readonly Typeface LiveFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(string), typeof(Avatar), new FrameworkPropertyMetadata(null, (d, _) => ((Avatar)d).Load()));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(Avatar), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SpeakingProperty = DependencyProperty.Register(
        nameof(Speaking), typeof(bool), typeof(Avatar), new FrameworkPropertyMetadata(false, (d, _) => ((Avatar)d).Pulse()));

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(AvatarStatus), typeof(Avatar), new FrameworkPropertyMetadata(AvatarStatus.None, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AfkBadgeProperty = DependencyProperty.Register(
        nameof(AfkBadge), typeof(bool), typeof(Avatar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LiveProperty = DependencyProperty.Register(
        nameof(Live), typeof(bool), typeof(Avatar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DimmedProperty = DependencyProperty.Register(
        nameof(Dimmed), typeof(bool), typeof(Avatar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    readonly Spring _ring = new(0, 420, 16);
    readonly FrameLoop _loop;
    ImageBrush? _picture;

    public Avatar()
    {
        _loop = new FrameLoop(Advance);
        IsHitTestVisible = false;
        // Картинка 128 px уменьшается в пять раз: билинейный режим по умолчанию даёт рябь, Fant усредняет честно
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public string? Source
    {
        get => (string?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool Speaking
    {
        get => (bool)GetValue(SpeakingProperty);
        set => SetValue(SpeakingProperty, value);
    }

    /// <summary>Значок на нижнем правом краю, как в Discord: микрофон или наушники выключены.</summary>
    public bool AfkBadge
    {
        get => (bool)GetValue(AfkBadgeProperty);
        set => SetValue(AfkBadgeProperty, value);
    }

    public AvatarStatus Status
    {
        get => (AvatarStatus)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>Человек ведёт трансляцию: красная плашка LIVE в левом верхнем углу.</summary>
    public bool Live
    {
        get => (bool)GetValue(LiveProperty);
        set => SetValue(LiveProperty, value);
    }

    /// <summary>Приглушённая аватарка: человек отключил наушники (используется в списке раскрытого звонка).</summary>
    public bool Dimmed
    {
        get => (bool)GetValue(DimmedProperty);
        set => SetValue(DimmedProperty, value);
    }

    void Load()
    {
        Show(AvatarImages.Get(Source, this));
    }

    internal void Show(ImageSource? image)
    {
        // кисть на эллипсе сглаживает край круга, а вырез клипом оставлял бы лесенку
        _picture = image is null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        InvalidateVisual();
    }

    void Pulse()
    {
        if (!IsVisible)
        {
            _ring.Snap(Speaking ? 1 : 0);
            InvalidateVisual();
            return;
        }
        _ring.Target = Speaking ? 1 : 0;
        _loop.Start();
    }

    bool Advance(double dt)
    {
        bool moving = _ring.Advance(dt);
        InvalidateVisual();
        return moving;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;

        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        double radius = size / 2 - RingRoom;
        if (Dimmed) dc.PushOpacity(DimmedOpacity);

        if (_picture is { } picture)
        {
            dc.DrawEllipse(picture, null, centre, radius, radius);
        }
        else
        {
            dc.DrawEllipse(Frozen(new SolidColorBrush(ColorFor(Label))), null, centre, radius, radius);
            DrawLetter(dc, centre, radius);
        }
        if (Dimmed) dc.Pop();

        double ring = Math.Clamp(_ring.Value, 0, 1.25);
        if (ring > 0.02)
        {
            var pen = new Pen(RingBrush, RingWidth * ring);
            double reach = size / 2 - RingWidth * ring / 2;
            dc.DrawEllipse(null, pen, centre, reach, reach);
        }
        if (Status != AvatarStatus.None) DrawBadge(dc, centre, radius, size);
        if (Live) DrawLive(dc, centre, size);
        if (AfkBadge && Status != AvatarStatus.ServerMuted) DrawAfkBadge(dc, centre, size);
    }

    /// <summary>Красная плашка с белым LIVE; чёрная кайма вырезает её из аватарки, как и значок звука.</summary>
    void DrawLive(DrawingContext dc, Point centre, double size)
    {
        double width = size * LiveWidthShare, height = size * LiveHeightShare;
        var plate = new Rect(centre.X - size / 2 + size * LiveInsetX, centre.Y - size / 2 + size * LiveInsetY, width, height);
        dc.DrawRoundedRectangle(Brushes.Black, null, Rect.Inflate(plate, LiveCut, LiveCut), LiveRadius + LiveCut, LiveRadius + LiveCut);
        dc.DrawRoundedRectangle(WarningBrush, null, plate, LiveRadius, LiveRadius);

        var text = new FormattedText("LIVE", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LiveFace,
            height * LiveTextShare, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(plate.X + (plate.Width - text.Width) / 2, plate.Y + (plate.Height - text.Height) / 2));
    }

    /// <summary>Чёрный кружок с красным перечёркнутым значком: вырезает кромку аватарки, чтобы значок читался.</summary>
    void DrawBadge(DrawingContext dc, Point centre, double radius, double size)
    {
        double badge = Math.Round(size * BadgeShare / 2) * 2;
        double y = Status == AvatarStatus.ServerMuted ? -radius * BadgeOffset : radius * BadgeOffset;
        var middle = new Point(Math.Round(centre.X + radius * BadgeOffset), Math.Round(centre.Y + y));
        dc.DrawEllipse(Brushes.Black, null, middle, badge / 2 + BadgeCut, badge / 2 + BadgeCut);

        double glyph = Math.Round(badge * GlyphShare / 2) * 2;
        VoiceGlyph kind = Status switch
        {
            AvatarStatus.ServerMuted => VoiceGlyph.MicLocked,
            AvatarStatus.Deafened => VoiceGlyph.HeadsetOff,
            _ => VoiceGlyph.MicOff,
        };
        VoiceIcon.Draw(dc, kind, Status == AvatarStatus.ServerMuted ? ServerMuteBrush : WarningBrush, middle.X - glyph / 2, middle.Y - glyph / 2, glyph, BadgeStroke);
    }

    void DrawAfkBadge(DrawingContext dc, Point centre, double size)
    {
        double height = Math.Max(7, size * 0.26);
        var text = new FormattedText("AFK", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LetterFace,
            height * 0.79, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double width = text.Width + 4;
        var badge = new Rect(centre.X + size / 2 - width - 2, centre.Y - size / 2 + 2, width, height);
        dc.DrawRoundedRectangle(Brushes.Black, null, badge, 2.5, 2.5);
        dc.DrawText(text, new Point(badge.Left + 2, badge.Top + (height - text.Height) / 2));
    }

    void DrawLetter(DrawingContext dc, Point centre, double radius)
    {
        string text = Label.Length > 0 ? char.ToUpperInvariant(Label[0]).ToString() : "?";
        var letter = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LetterFace,
            radius * 1.05, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(letter, new Point(centre.X - letter.Width / 2, centre.Y - letter.Height / 2));
    }

    static Color ColorFor(string label)
    {
        int hash = 17;
        foreach (char c in label) hash = hash * 31 + c;
        double hue = Math.Abs(hash % 360);
        return FromHsv(hue, 0.5, 0.62);
    }

    static Color FromHsv(double hue, double saturation, double value)
    {
        double c = value * saturation, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = value - c;
        (double r, double g, double b) = (int)(hue / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
