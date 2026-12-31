using System.Globalization;
using System.Windows.Media;
using Microsoft.Win32;

namespace DynamicIsland;

[Flags]
enum Backdrop
{
    Glow = 0,
    Matrix = 1,
    Stars = 2,
    MatrixAndStars = Matrix | Stars,
    Cover = 4,
}

enum LyricChange
{
    Smooth,
    Wave,
    Drum,
}

[Flags]
enum LyricSource
{
    Lrclib = 1,
    Deezer = 2,
    NetEase = 4,
    QqMusic = 8,
    Kugou = 16,
    Paxsenix = 32,
    Usual = Lrclib | Deezer | NetEase | QqMusic | Kugou,
    All = Usual | Paxsenix,
}

enum PointerLyricShape
{
    Column,
    Line,
}

enum Hover
{
    Disc,
    Magnet,
    Flow,
}

enum SeekHover
{
    Magnifier,
    Lift,
    Wave,
}

enum DiscordMusicState
{
    Mini = 0,
    Compact = 1,
    Normal = 2,
}

enum BassEarMode
{
    Off, Small, Large
}

enum CompactProgress
{
    Off,
    Ring,
    Wash,
}

enum IslandMode { Normal, Game, Economy }

static class Settings
{
    const string Key = @"Software\DiscordIsland";
    const int MinScale = 85, MaxScale = 130, MaxGap = 24;
    const int DefaultScale = 100, DefaultGap = 8;
    const int MaxAvatarChoice = 3, MaxMessageSecondsChoice = 2, MaxCollapseDelayChoice = 3;
    static readonly int[] AvatarCounts = [3, 4, 5, 6];
    static readonly double[] MessageSeconds = [3.5, 6, 10];
    static readonly double[] CollapseDelays = [0.55, 1.5, 3.0, 5.0];

    const int MaxPosition = 4000;
    internal static readonly int[] UpdateIntervals = [30, 60, 120, 360, 1440, 0];
    static int _updateMinutes = ValidUpdateMinutes(Read(nameof(UpdateMinutes), 120));

    internal static int ValidUpdateMinutes(int value) => UpdateIntervals.Contains(value) ? value : 120;
    public static int UpdateMinutes
    {
        get => _updateMinutes;
        set => Write(nameof(UpdateMinutes), _updateMinutes = ValidUpdateMinutes(value));
    }

    static int _position = Math.Clamp(Read(nameof(Position), 0), -MaxPosition, MaxPosition);
    static bool _discordEnabled = ReadSwitch(nameof(DiscordEnabled), true);
    static bool _discordUsePlugin = ReadSwitch(nameof(DiscordUsePlugin), true);
    static bool _discordMusicBubble = ReadSwitch(nameof(DiscordMusicBubble)), _discordMusicMini = ReadSwitch(nameof(DiscordMusicMini), false);
    static int _discordMusicState = Math.Clamp(Read(nameof(DiscordMusicState), (int)DiscordMusicState.Normal), 0, 2);
    static bool _music = ReadSwitch(nameof(Music));
    static bool _trackSwipe = ReadSwitch(nameof(TrackSwipe), false);
    static bool _trackSwipeLeftNext = ReadSwitch(nameof(TrackSwipeLeftNext), false);

    public static bool TrackSwipeLeftNext
    {
        get => _trackSwipeLeftNext;
        set => Write(nameof(TrackSwipeLeftNext), _trackSwipeLeftNext = value);
    }

    public static bool TrackSwipe
    {
        get => _trackSwipe;
        set => Write(nameof(TrackSwipe), _trackSwipe = value);
    }
    static readonly HashSet<string> ManualAfkChannels = new(
        Read(nameof(ManualAfkChannels), Array.Empty<string>()), StringComparer.Ordinal);
    static bool _discordVoice = ReadSwitch(nameof(DiscordVoice)), _discordSpeaking = ReadSwitch(nameof(DiscordSpeaking));
    static bool _discordBassEarsOnly = ReadSwitch(nameof(DiscordBassEarsOnly), false);
    static bool _discordBass = ResolveBassCat(Read("DiscordBassCatEnabled", -1), ReadSwitch(nameof(DiscordBass), false), _discordBassEarsOnly);
    static bool _discordMoves = ReadSwitch(nameof(DiscordMoves), true), _discordInGames = ReadSwitch(nameof(DiscordInGames));
    static bool _discordDm = ReadSwitch(nameof(DiscordDm)), _discordMention = ReadSwitch(nameof(DiscordMention));
    static bool _discordEveryone = ReadSwitch(nameof(DiscordEveryone), false), _discordPreview = ReadSwitch(nameof(DiscordPreview));
    static bool _discordQuietFocused = ReadSwitch(nameof(DiscordQuietFocused)), _discordLink = ReadSwitch(nameof(DiscordLink));
    static int _discordAvatars = Math.Clamp(Read(nameof(DiscordAvatars), 3), 0, MaxAvatarChoice);
    static int _discordMessageTime = Math.Clamp(Read(nameof(DiscordMessageTime), 1), 0, MaxMessageSecondsChoice);

    // Older releases enabled searches implicitly. Keep an explicit source selection,
    // but send nothing until the user has seen the notice and opted in for that set.
    const string LyricsConsent = "LyricsConsent";
    static readonly LyricChoice InitialLyrics = ResolveLyrics(Read(nameof(LyricSources), 0),
        Read(LyricsConsent, -1), Read(nameof(Lyrics), -1));
    static bool _lyrics = InitialLyrics.Enabled, _lyricEffects = ReadSwitch(nameof(LyricEffects));
    internal static bool LyricsNeedReview { get; private set; } = InitialLyrics.NeedsReview;
    static bool _network = ReadSwitch(nameof(Network)), _hideFullscreen = ReadSwitch(nameof(HideFullscreen), false);
    static bool _rim = ReadSwitch(nameof(Rim)), _appVolume = ReadSwitch(nameof(AppVolume));
    static bool _autoHide = ReadSwitch(nameof(AutoHide), false);
    static IslandMode _mode = ResolveMode(Read(nameof(Mode), -1));
    static string _monitor = Read(nameof(Monitor), "");

    internal static IslandMode ResolveMode(int saved) =>
        Enum.IsDefined((IslandMode)saved) ? (IslandMode)saved : IslandMode.Normal;

    public static bool AutoHide
    {
        get => _autoHide;
        set => Write(nameof(AutoHide), _autoHide = value);
    }

    public static IslandMode Mode
    {
        get => _mode;
        set => Write(nameof(Mode), (int)(_mode = value));
    }

    public static bool GameMode => Mode == IslandMode.Game;
    public static bool Economy => Mode == IslandMode.Economy;

    public static string Monitor
    {
        get => _monitor;
        set => Write(nameof(Monitor), _monitor = value, RegistryValueKind.String);
    }
    static bool _weather = ReadSwitch(nameof(Weather));
    static bool _activities = ReadSwitch(nameof(Activities), false);
    static bool _pointerLyric = ReadSwitch(nameof(PointerLyric), false);
    static bool _lyricParting = ReadSwitch(nameof(LyricParting));
    static PointerLyricShape _pointerLyricShape = (PointerLyricShape)Math.Clamp(Read(nameof(PointerLyricShape), 0), 0, (int)PointerLyricShape.Line);
    static Place? _place = ReadPlace();
    static bool _dots = ReadSwitch(nameof(Dots), true);
    static bool _lineBar = ReadSwitch(nameof(LineBar));
    static bool _seekGlow = ReadSwitch(nameof(SeekGlow));
    static bool _glass = ReadSwitch(nameof(Glass), true);
    static bool _musicBassEarsOnly = ReadSwitch(nameof(MusicBassEarsOnly), false);
    static bool _bass = ResolveBassCat(Read("MusicBassCatEnabled", -1), ReadSwitch(nameof(Bass), false), _musicBassEarsOnly);

    internal static bool ResolveBassCat(int saved, bool legacyCat, bool legacyEars) =>
        saved < 0 ? legacyCat && !legacyEars : saved != 0;

    static bool _musicSmallEars = ReadSwitch(nameof(MusicSmallEars), false);
    static bool _discordSmallEars = ReadSwitch(nameof(DiscordSmallEars), false);
    internal static bool MusicSmallEars => MusicBassEarsOnly && _musicSmallEars;
    internal static bool DiscordSmallEars => DiscordBassEarsOnly && _discordSmallEars;

    internal static BassEarMode MusicEarMode
    {
        get => !MusicBassEarsOnly ? BassEarMode.Off : _musicSmallEars ? BassEarMode.Small : BassEarMode.Large;
        set
        {
            if (value != BassEarMode.Off) Write(nameof(MusicSmallEars), _musicSmallEars = value == BassEarMode.Small);
            MusicBassEarsOnly = value != BassEarMode.Off;
        }
    }

    internal static BassEarMode DiscordEarMode
    {
        get => !DiscordBassEarsOnly ? BassEarMode.Off : _discordSmallEars ? BassEarMode.Small : BassEarMode.Large;
        set
        {
            if (value != BassEarMode.Off) Write(nameof(DiscordSmallEars), _discordSmallEars = value == BassEarMode.Small);
            DiscordBassEarsOnly = value != BassEarMode.Off;
        }
    }

    public static bool MusicBassEarsOnly
    {
        get => _musicBassEarsOnly;
        private set => Write(nameof(MusicBassEarsOnly), _musicBassEarsOnly = value);
    }

    public static bool DiscordBassEarsOnly
    {
        get => _discordBassEarsOnly;
        private set => Write(nameof(DiscordBassEarsOnly), _discordBassEarsOnly = value);
    }

    public static bool Bass
    {
        get => _bass;
        set => Write("MusicBassCatEnabled", _bass = value);
    }

    static Backdrop _backdrop = (Backdrop)Math.Clamp(Read(nameof(Backdrop), 0), 0, (int)Backdrop.Cover);
    static LyricChange _lyricChange = (LyricChange)Math.Clamp(Read(nameof(LyricChange), (int)LyricChange.Wave), 0, (int)LyricChange.Drum);
    static LyricSource _lyricSources = InitialLyrics.Sources;
    static Hover _hover = (Hover)Math.Clamp(Read(nameof(Hover), (int)Hover.Magnet), 0, (int)Hover.Flow);
    static SeekHover _seekHover = (SeekHover)Math.Clamp(Read(nameof(SeekHover), (int)SeekHover.Wave), 0, (int)SeekHover.Wave);
    static CompactProgress _compactProgress = (CompactProgress)Math.Clamp(Read(nameof(CompactProgress), (int)CompactProgress.Ring), 0, (int)CompactProgress.Wash);
    static int _scale = Math.Clamp(Read(nameof(Scale), DefaultScale), MinScale, MaxScale);
    static int _gap = Math.Clamp(Read(nameof(Gap), DefaultGap), 0, MaxGap);
    static int _accent = Read(nameof(Accent), 0);
    static int _collapseDelayChoice = Math.Clamp(Read(nameof(CollapseDelayChoice), 1), 0, MaxCollapseDelayChoice);
    static bool _compactMusicAnimation = ReadSwitch(nameof(CompactMusicAnimation), true);

    /// <summary>Интеграция с Discord: по умолчанию включена.</summary>
    public static bool DiscordUsePlugin
    {
        get => _discordUsePlugin;
        set => Write(nameof(DiscordUsePlugin), _discordUsePlugin = value);
    }

    public static bool DiscordEnabled
    {
        get => _discordEnabled;
        set => Write(nameof(DiscordEnabled), _discordEnabled = value);
    }

    /// <summary>Музыкальный плеер острова: по умолчанию включён, его можно выключить в настройках.</summary>
    public static bool Music
    {
        get => _music;
        set => Write(nameof(Music), _music = value);
    }

    /// <summary>Сдвиг острова от центра экрана по горизонтали, в пикселях: остров можно потянуть вдоль верхнего края.</summary>
    public static int Position
    {
        get => _position;
        set => Write(nameof(Position), _position = Math.Clamp(value, -MaxPosition, MaxPosition));
    }

    /// <summary>Во время звонка музыка висит отдельным пузырём рядом с островом.</summary>
    public static bool DiscordMusicBubble
    {
        get => _discordMusicBubble;
        set => Write(nameof(DiscordMusicBubble), _discordMusicBubble = value);
    }

    public static DiscordMusicState DiscordMusicState
    {
        get => (DiscordMusicState)_discordMusicState;
        set
        {
            Write(nameof(DiscordMusicState), _discordMusicState = (int)value);
            _discordMusicMini = value == DiscordMusicState.Mini;
            Write(nameof(DiscordMusicMini), _discordMusicMini);
        }
    }

    /// <summary>Пузырь музыки сжат в маленький кружок с обложкой: его перетаскивают на остров, чтобы сжать или развернуть.</summary>
    public static bool DiscordMusicMini
    {
        get => _discordMusicState == (int)DiscordMusicState.Mini;
        set
        {
            _discordMusicMini = value;
            _discordMusicState = value ? (int)DiscordMusicState.Mini : (int)DiscordMusicState.Compact;
            Write(nameof(DiscordMusicMini), value);
            Write(nameof(DiscordMusicState), _discordMusicState);
        }
    }

    /// <summary>Остров показывает голосовой канал, пока вы в звонке.</summary>
    public static bool DiscordVoice
    {
        get => _discordVoice;
        set => Write(nameof(DiscordVoice), _discordVoice = value);
    }

    public static bool IsManuallyMarkedAfk(string channelId) => ManualAfkChannels.Contains(channelId);

    public static void SetManuallyMarkedAfk(string channelId, bool marked)
    {
        bool changed = marked ? ManualAfkChannels.Add(channelId) : ManualAfkChannels.Remove(channelId);
        if (changed) Write(nameof(ManualAfkChannels), ManualAfkChannels.ToArray(), RegistryValueKind.MultiString);
    }

    public static bool DiscordSpeaking
    {
        get => _discordSpeaking;
        set => Write(nameof(DiscordSpeaking), _discordSpeaking = value);
    }

    /// <summary>Короткое уведомление, когда кто-то заходит в канал или выходит из него.</summary>
    public static bool DiscordMoves
    {
        get => _discordMoves;
        set => Write(nameof(DiscordMoves), _discordMoves = value);
    }

    /// <summary>Не прятать остров, пока в звонке открыта игра на весь экран.</summary>
    public static bool DiscordInGames
    {
        get => _discordInGames;
        set => Write(nameof(DiscordInGames), _discordInGames = value);
    }

    public static bool DiscordDm
    {
        get => _discordDm;
        set => Write(nameof(DiscordDm), _discordDm = value);
    }

    public static bool DiscordMention
    {
        get => _discordMention;
        set => Write(nameof(DiscordMention), _discordMention = value);
    }

    public static bool DiscordEveryone
    {
        get => _discordEveryone;
        set => Write(nameof(DiscordEveryone), _discordEveryone = value);
    }

    public static bool DiscordPreview
    {
        get => _discordPreview;
        set => Write(nameof(DiscordPreview), _discordPreview = value);
    }

    /// <summary>Молчать о сообщениях, пока открыт тот самый чат в окне Discord.</summary>
    public static bool DiscordQuietFocused
    {
        get => _discordQuietFocused;
        set => Write(nameof(DiscordQuietFocused), _discordQuietFocused = value);
    }

    public static bool DiscordBass
    {
        get => _discordBass;
        set => Write("DiscordBassCatEnabled", _discordBass = value);
    }

    public static bool DiscordLink
    {
        get => _discordLink;
        set => Write(nameof(DiscordLink), _discordLink = value);
    }

    /// <summary>Номер варианта «сколько аватарок в свёрнутом острове».</summary>
    public static int DiscordAvatars
    {
        get => _discordAvatars;
        set => Write(nameof(DiscordAvatars), _discordAvatars = Math.Clamp(value, 0, MaxAvatarChoice));
    }

    public static int DiscordAvatarCount => AvatarCounts[_discordAvatars];

    /// <summary>Номер варианта «сколько секунд висит сообщение».</summary>
    public static int DiscordMessageTime
    {
        get => _discordMessageTime;
        set => Write(nameof(DiscordMessageTime), _discordMessageTime = Math.Clamp(value, 0, MaxMessageSecondsChoice));
    }

    public static double DiscordMessageSeconds => MessageSeconds[_discordMessageTime];

    /// <summary>Номер варианта «сколько секунд висит развёрнутый остров после ухода курсора».</summary>
    public static int CollapseDelayChoice
    {
        get => _collapseDelayChoice;
        set => Write(nameof(CollapseDelayChoice), _collapseDelayChoice = Math.Clamp(value, 0, MaxCollapseDelayChoice));
    }

    public static TimeSpan CollapseDelayTime => TimeSpan.FromSeconds(CollapseDelays[_collapseDelayChoice]);

    /// <summary>Анимация волны в компактном острове музыки при воспроизведении.</summary>
    public static bool CompactMusicAnimation
    {
        get => _compactMusicAnimation;
        set => Write(nameof(CompactMusicAnimation), _compactMusicAnimation = value);
    }

    public static bool Dots
    {
        get => _dots;
        set => Write(nameof(Dots), _dots = value);
    }

    public static bool LineBar
    {
        get => _lineBar;
        set => Write(nameof(LineBar), _lineBar = value);
    }

    public static bool SeekGlow
    {
        get => _seekGlow;
        set => Write(nameof(SeekGlow), _seekGlow = value);
    }

    public static bool Glass
    {
        get => _glass;
        set => Write(nameof(Glass), _glass = value);
    }

    public static Backdrop Backdrop
    {
        get => _backdrop;
        set => Write(nameof(Backdrop), (int)(_backdrop = value));
    }

    public static LyricChange LyricChange
    {
        get => _lyricChange;
        set => Write(nameof(LyricChange), (int)(_lyricChange = value));
    }

    public static LyricSource LyricSources
    {
        get => _lyricSources;
        set
        {
            Write(nameof(LyricSources), (int)(_lyricSources = Known(value)));
            if (_lyrics) Write(LyricsConsent, (int)_lyricSources);
        }
    }

    public static Hover Hover
    {
        get => _hover;
        set => Write(nameof(Hover), (int)(_hover = value));
    }

    public static SeekHover SeekHover
    {
        get => _seekHover;
        set => Write(nameof(SeekHover), (int)(_seekHover = value));
    }

    public static CompactProgress CompactProgress
    {
        get => _compactProgress;
        set => Write(nameof(CompactProgress), (int)(_compactProgress = value));
    }

    public static bool Lyrics
    {
        get => _lyrics;
        set
        {
            _lyrics = value;
            LyricsNeedReview = false;
            Write(LyricsConsent, value ? (int)_lyricSources : 0);
        }
    }

    public static bool LyricEffects
    {
        get => _lyricEffects;
        set => Write(nameof(LyricEffects), _lyricEffects = value);
    }

    public static bool PointerLyric
    {
        get => _pointerLyric;
        set => Write(nameof(PointerLyric), _pointerLyric = value);
    }

    public static PointerLyricShape PointerLyricShape
    {
        get => _pointerLyricShape;
        set => Write(nameof(PointerLyricShape), (int)(_pointerLyricShape = value));
    }

    public static bool LyricParting
    {
        get => _lyricParting;
        set => Write(nameof(LyricParting), _lyricParting = value);
    }

    public static bool Rim
    {
        get => _rim;
        set => Write(nameof(Rim), _rim = value);
    }

    public static bool AppVolume
    {
        get => _appVolume;
        set => Write(nameof(AppVolume), _appVolume = value);
    }

    public static bool Network
    {
        get => _network;
        set => Write(nameof(Network), _network = value);
    }

    public static bool Activities
    {
        get => _activities;
        set => Write(nameof(Activities), _activities = value);
    }

    public static bool Weather
    {
        get => _weather;
        set => Write(nameof(Weather), _weather = value);
    }

    public static Place? Place
    {
        get => _place;
        set
        {
            _place = value;
            string[] stored = value is { } place ? [place.Name, place.Region, Coordinate(place.Latitude), Coordinate(place.Longitude)] : [];
            Write(nameof(Place), stored, RegistryValueKind.MultiString);
        }
    }

    public static bool HideFullscreen
    {
        get => _hideFullscreen;
        set => Write(nameof(HideFullscreen), _hideFullscreen = value);
    }

    public static int Scale
    {
        get => _scale;
        set => Write(nameof(Scale), _scale = Math.Clamp(value, MinScale, MaxScale));
    }

    public static int Gap
    {
        get => _gap;
        set => Write(nameof(Gap), _gap = Math.Clamp(value, 0, MaxGap));
    }

    public static Color? Accent
    {
        get => _accent == 0 ? null : Color.FromRgb((byte)(_accent >> 16), (byte)(_accent >> 8), (byte)_accent);
        set => Write(nameof(Accent), _accent = value is { } c ? c.R << 16 | c.G << 8 | c.B : 0);
    }

    public static string[] Shelf
    {
        get => Read<string[]>(nameof(Shelf), []);
        set => Write(nameof(Shelf), value, RegistryValueKind.MultiString);
    }

    internal readonly record struct LyricChoice(LyricSource Sources, bool Enabled, bool NeedsReview);

    internal static LyricChoice ResolveLyrics(int savedSources, int consent, int legacyEnabled)
    {
        LyricSource sources = Known((LyricSource)Math.Max(0, savedSources));
        bool review = consent < 0 && (legacyEnabled == 1 || legacyEnabled != 0 && savedSources > 0);
        return new(sources, consent == (int)sources, review);
    }

    static LyricSource Known(LyricSource sources) => (sources & LyricSource.All) == 0 ? LyricSource.Lrclib : sources & LyricSource.All;

    static Place? ReadPlace() => ParsePlace(Read<string[]>(nameof(Place), []));

    internal static Place? ParsePlace(string[] fields) =>
        fields is [var name, var region, var latitude, var longitude]
        && double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
        && double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)
        && lat is >= -90 and <= 90 && lon is >= -180 and <= 180
            ? new Place(name, region, lat, lon) : null;

    static string Coordinate(double degrees) => degrees.ToString("R", CultureInfo.InvariantCulture);

    static bool ReadSwitch(string name, bool fallback = true) => Read(name, fallback ? 1 : 0) != 0;

    static T Read<T>(string name, T fallback)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(name) is T value ? value : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    static void Write(string name, bool value) => Write(name, value ? 1 : 0);

    static void Write(string name, int value) => Write(name, value, RegistryValueKind.DWord);

    static void Write(string name, object value, RegistryValueKind kind)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue(name, value, kind);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }
}
