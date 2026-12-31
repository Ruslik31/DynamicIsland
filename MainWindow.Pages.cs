using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    static T PageElement<T>(Grid page, string name) where T : class =>
        page.FindName(name) as T ?? throw new InvalidOperationException($"Missing {typeof(T).Name} {name} on {page.Name}.");

    FrameworkElement EnsureView(View key)
    {
        if (_views.TryGetValue(key, out var existing)) return existing;

        var template = (DataTemplate)Host.Resources["Lazy" + key];
        var page = (FrameworkElement)template.LoadContent();
        PrepareView(page);
        _views.Add(key, page);
        Host.Children.Add(page);

        switch (key)
        {
            case View.Menu:
                MenuTimer.Foreground = _timerTint;
                MenuTimer.Text = _countdown.IsActive ? TimerText.Text : "";
                MenuRecord.Foreground = _recordTint;
                MenuRecord.Text = _obs.Recording ? RecordText.Text : "";
                MenuRecordIcon.Fill = _obs.Recording ? _recordTint : _dim;
                MenuShelf.Foreground = _shelfTint;
                MenuShelf.Text = _shelf.Items.Count > 0 ? _shelf.Items.Count.ToString() : "";
                SyncMenuWeather();
                SyncMenuDiscord();
                SyncMenuGestures(false);
                break;
            case View.TimerSet:
                SyncTimerPresets();
                break;
            case View.RecordSet:
                SyncRecordSetPage();
                break;
            case View.Karaoke:
                var karaoke = (KaraokeView)page;
                karaoke.Back += () => ShowPanel(Panel.Player);
                karaoke.Seek += at =>
                {
                    if (_media.Seekable && _media.Duration > TimeSpan.Zero)
                        _media.Seek(Math.Clamp(at / _media.Duration, 0, 1));
                };
                break;
            case View.Mixer:
                MixerPage.Back += () => ShowPanel(Panel.Menu);
                break;
            case View.Modes:
                ModesPage.Back += () => ShowPanel(Panel.Settings);
                ModesPage.Changed += ModesChanged;
                break;
            case View.Settings:
                SyncSettingsSwitches(false);
                SyncUpdateBadge(CurrentUpdateSnapshot());
                RefreshActivityCount();
                break;
            case View.Look:
                RefreshLookPage();
                TintLookPreviews(Settings.Accent is { } own ? CoverPalette.Around(own) : _media.Palette);
                break;
            case View.Lyrics:
                SyncLyricsSwitches(false);
                break;
            case View.Activities:
                var activities = (ActivitiesView)page;
                activities.Back += () => ShowPanel(Panel.Settings);
                activities.Changed += SyncActivityReader;
                activities.Refresh(_activityRows);
                break;
            case View.Shelf:
                RefreshShelfTiles();
                break;
            case View.Weather:
                PrepareWeatherHours();
                SyncWeather();
                break;
            case View.Update:
                var snapshot = CurrentUpdateSnapshot();
                SyncUpdatePage(snapshot);
                if (snapshot.Loading) SyncUpdatePageProgress();
                break;
        }
        return page;
    }

    Grid MenuView => (Grid)_views[View.Menu];
    TextBlock MenuDiscord => PageElement<TextBlock>(MenuView, nameof(MenuDiscord));
    Digits MenuTimer => PageElement<Digits>(MenuView, nameof(MenuTimer));
    Icon MenuRecordIcon => PageElement<Icon>(MenuView, nameof(MenuRecordIcon));
    Digits MenuRecord => PageElement<Digits>(MenuView, nameof(MenuRecord));
    Digits MenuShelf => PageElement<Digits>(MenuView, nameof(MenuShelf));
    Icon MenuWeatherIcon => PageElement<Icon>(MenuView, nameof(MenuWeatherIcon));
    Digits MenuWeather => PageElement<Digits>(MenuView, nameof(MenuWeather));
    internal Toggle MenuTrackSwipeSwitch => PageElement<Toggle>(MenuView, nameof(MenuTrackSwipeSwitch));
    internal Segments MenuSwipeLeftSegments => PageElement<Segments>(MenuView, nameof(MenuSwipeLeftSegments));

    Grid TimerSetView => (Grid)_views[View.TimerSet];
    internal Button LessButton => PageElement<Button>(TimerSetView, nameof(LessButton));
    internal Digits SetupText => PageElement<Digits>(TimerSetView, nameof(SetupText));
    TranslateTransform SetupMove => PageElement<TranslateTransform>(TimerSetView, nameof(SetupMove));
    internal Button MoreButton => PageElement<Button>(TimerSetView, nameof(MoreButton));
    internal UniformGrid TimerPresets => PageElement<UniformGrid>(TimerSetView, nameof(TimerPresets));

    Grid RecordSetView => (Grid)_views[View.RecordSet];
    StackPanel RecordSetWords => PageElement<StackPanel>(RecordSetView, nameof(RecordSetWords));
    TextBlock RecordSetCaption => PageElement<TextBlock>(RecordSetView, nameof(RecordSetCaption));
    TextBlock RecordSetTitle => PageElement<TextBlock>(RecordSetView, nameof(RecordSetTitle));
    Button RecordStart => PageElement<Button>(RecordSetView, nameof(RecordStart));

    Grid PlaceView => (Grid)_views[View.Place];
    StackPanel PlaceBody => PageElement<StackPanel>(PlaceView, nameof(PlaceBody));
    Icon PlaceAutoCheck => PageElement<Icon>(PlaceView, nameof(PlaceAutoCheck));
    TextBlock PlaceHint => PageElement<TextBlock>(PlaceView, nameof(PlaceHint));
    TextBox PlaceQuery => PageElement<TextBox>(PlaceView, nameof(PlaceQuery));
    RowList PlaceResults => PageElement<RowList>(PlaceView, nameof(PlaceResults));
    TextBlock PlaceStatus => PageElement<TextBlock>(PlaceView, nameof(PlaceStatus));

    ActivitiesView ActivitiesPage => (ActivitiesView)_views[View.Activities];
    TextBlock ActivityCount => PageElement<TextBlock>(SettingsView, nameof(ActivityCount));

    Grid SettingsView => (Grid)_views[View.Settings];
    Toggle MusicSwitch => PageElement<Toggle>(SettingsView, nameof(MusicSwitch));
    TextBlock LyricsState => PageElement<TextBlock>(SettingsView, nameof(LyricsState));
    Toggle RimSwitch => PageElement<Toggle>(SettingsView, nameof(RimSwitch));
    Toggle AppVolumeSwitch => PageElement<Toggle>(SettingsView, nameof(AppVolumeSwitch));
    Toggle NetworkSwitch => PageElement<Toggle>(SettingsView, nameof(NetworkSwitch));
    Toggle WeatherSwitch => PageElement<Toggle>(SettingsView, nameof(WeatherSwitch));
    Toggle FullscreenSwitch => PageElement<Toggle>(SettingsView, nameof(FullscreenSwitch));
    Toggle AutostartSwitch => PageElement<Toggle>(SettingsView, nameof(AutostartSwitch));
    TextBlock UpdateText => PageElement<TextBlock>(SettingsView, nameof(UpdateText));

    Grid LyricsPage => (Grid)_views[View.Lyrics];
    Toggle LyricsSwitch => PageElement<Toggle>(LyricsPage, nameof(LyricsSwitch));
    Toggle LyricEffectsSwitch => PageElement<Toggle>(LyricsPage, nameof(LyricEffectsSwitch));
    Toggle LyricPartingSwitch => PageElement<Toggle>(LyricsPage, nameof(LyricPartingSwitch));
    Segments PointerLyricSegments => PageElement<Segments>(LyricsPage, nameof(PointerLyricSegments));
    UniformGrid SourceChips => PageElement<UniformGrid>(LyricsPage, nameof(SourceChips));

    Grid UpdatePage => (Grid)_views[View.Update];
    Segments UpdateFrequency => PageElement<Segments>(UpdatePage, nameof(UpdateFrequency));
    StackPanel UpdateBody => PageElement<StackPanel>(UpdatePage, nameof(UpdateBody));
    TextBlock UpdateVersion => PageElement<TextBlock>(UpdatePage, nameof(UpdateVersion));
    TextBlock UpdateFrom => PageElement<TextBlock>(UpdatePage, nameof(UpdateFrom));
    StackPanel UpdateNotes => PageElement<StackPanel>(UpdatePage, nameof(UpdateNotes));
    Border UpdateNotesBox => PageElement<Border>(UpdatePage, nameof(UpdateNotesBox));
    GradientStop UpdateNotesEdgeTop => PageElement<GradientStop>(UpdatePage, nameof(UpdateNotesEdgeTop));
    GradientStop UpdateNotesEdgeBottom => PageElement<GradientStop>(UpdatePage, nameof(UpdateNotesEdgeBottom));
    TextBlock UpdateNotesText => PageElement<TextBlock>(UpdatePage, nameof(UpdateNotesText));
    TranslateTransform UpdateNotesMove => PageElement<TranslateTransform>(UpdatePage, nameof(UpdateNotesMove));
    Button UpdateButton => PageElement<Button>(UpdatePage, nameof(UpdateButton));
    Grid UpdateLoad => PageElement<Grid>(UpdatePage, nameof(UpdateLoad));
    Ring UpdateRing => PageElement<Ring>(UpdatePage, nameof(UpdateRing));
    TextBlock UpdateBytes => PageElement<TextBlock>(UpdatePage, nameof(UpdateBytes));

    Grid LookView => (Grid)_views[View.Look];
    GradientStop LookEdgeTop => PageElement<GradientStop>(LookView, nameof(LookEdgeTop));
    GradientStop LookEdgeBottom => PageElement<GradientStop>(LookView, nameof(LookEdgeBottom));
    RowList LookRows => PageElement<RowList>(LookView, nameof(LookRows));
    TranslateTransform LookMove => PageElement<TranslateTransform>(LookView, nameof(LookMove));
    Button SizeRow => PageElement<Button>(LookView, nameof(SizeRow));
    Scrubber SizeSlider => PageElement<Scrubber>(LookView, nameof(SizeSlider));
    Digits SizeText => PageElement<Digits>(LookView, nameof(SizeText));
    Button GapRow => PageElement<Button>(LookView, nameof(GapRow));
    Scrubber GapSlider => PageElement<Scrubber>(LookView, nameof(GapSlider));
    Digits GapText => PageElement<Digits>(LookView, nameof(GapText));
    Toggle CompactMusicAnimationSwitch => PageElement<Toggle>(LookView, nameof(CompactMusicAnimationSwitch));
    Segments CollapseDelaySegments => PageElement<Segments>(LookView, nameof(CollapseDelaySegments));
    Toggle GlassSwitch => PageElement<Toggle>(LookView, nameof(GlassSwitch));
    Segments DotsSegments => PageElement<Segments>(LookView, nameof(DotsSegments));
    Segments SeekStyleSegments => PageElement<Segments>(LookView, nameof(SeekStyleSegments));
    Segments SeekHoverSegments => PageElement<Segments>(LookView, nameof(SeekHoverSegments));
    Toggle SeekGlowSwitch => PageElement<Toggle>(LookView, nameof(SeekGlowSwitch));
    Segments CompactProgressSegments => PageElement<Segments>(LookView, nameof(CompactProgressSegments));
    TextBlock BackdropText => PageElement<TextBlock>(LookView, nameof(BackdropText));
    Icon BackdropChevron => PageElement<Icon>(LookView, nameof(BackdropChevron));
    Border BackdropTiles => PageElement<Border>(LookView, nameof(BackdropTiles));
    UniformGrid BackdropStrip => PageElement<UniformGrid>(LookView, nameof(BackdropStrip));
    TextBlock LyricChangeText => PageElement<TextBlock>(LookView, nameof(LyricChangeText));
    Icon LyricChangeChevron => PageElement<Icon>(LookView, nameof(LyricChangeChevron));
    Border LyricChangeTiles => PageElement<Border>(LookView, nameof(LyricChangeTiles));
    UniformGrid LyricChangeStrip => PageElement<UniformGrid>(LookView, nameof(LyricChangeStrip));
    TextBlock HoverText => PageElement<TextBlock>(LookView, nameof(HoverText));
    Icon HoverChevron => PageElement<Icon>(LookView, nameof(HoverChevron));
    Border HoverTiles => PageElement<Border>(LookView, nameof(HoverTiles));
    UniformGrid HoverStrip => PageElement<UniformGrid>(LookView, nameof(HoverStrip));
    TextBlock AccentText => PageElement<TextBlock>(LookView, nameof(AccentText));
    UniformGrid AccentStrip => PageElement<UniformGrid>(LookView, nameof(AccentStrip));


    Grid ShelfView => (Grid)_views[View.Shelf];
    Button ShelfClear => PageElement<Button>(ShelfView, nameof(ShelfClear));
    System.Windows.Shapes.Rectangle ShelfZone => PageElement<System.Windows.Shapes.Rectangle>(ShelfView, nameof(ShelfZone));
    Button ShelfHint => PageElement<Button>(ShelfView, nameof(ShelfHint));
    TextBlock ShelfHintText => PageElement<TextBlock>(ShelfView, nameof(ShelfHintText));
    TextBlock ShelfHintMore => PageElement<TextBlock>(ShelfView, nameof(ShelfHintMore));
    Border ShelfStrip => PageElement<Border>(ShelfView, nameof(ShelfStrip));
    GradientStop ShelfEdgeLeft => PageElement<GradientStop>(ShelfView, nameof(ShelfEdgeLeft));
    GradientStop ShelfEdgeRight => PageElement<GradientStop>(ShelfView, nameof(ShelfEdgeRight));
    StackPanel ShelfTiles => PageElement<StackPanel>(ShelfView, nameof(ShelfTiles));
    TranslateTransform ShelfMove => PageElement<TranslateTransform>(ShelfView, nameof(ShelfMove));

    Grid WeatherView => (Grid)_views[View.Weather];
    StackPanel WeatherBody => PageElement<StackPanel>(WeatherView, nameof(WeatherBody));
    Grid WeatherNow => PageElement<Grid>(WeatherView, nameof(WeatherNow));
    Icon WeatherIcon => PageElement<Icon>(WeatherView, nameof(WeatherIcon));
    Digits WeatherDegrees => PageElement<Digits>(WeatherView, nameof(WeatherDegrees));
    TextBlock WeatherSky => PageElement<TextBlock>(WeatherView, nameof(WeatherSky));
    TextBlock WeatherFeels => PageElement<TextBlock>(WeatherView, nameof(WeatherFeels));
    TextBlock WeatherWind => PageElement<TextBlock>(WeatherView, nameof(WeatherWind));
    UniformGrid WeatherHours => PageElement<UniformGrid>(WeatherView, nameof(WeatherHours));

    StackPanel WeatherNote => PageElement<StackPanel>(WeatherView, nameof(WeatherNote));
    TextBlock WeatherNoteTitle => PageElement<TextBlock>(WeatherView, nameof(WeatherNoteTitle));
    TextBlock WeatherNoteText => PageElement<TextBlock>(WeatherView, nameof(WeatherNoteText));
    Button WeatherAction => PageElement<Button>(WeatherView, nameof(WeatherAction));
    TextBlock PlaceText => PageElement<TextBlock>(WeatherView, nameof(PlaceText));

}
