using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static DynamicIsland.Motion;

namespace DynamicIsland;

public partial class MainWindow
{
    const double UpdatePagePadding = 14, UpdateNotesWheelStep = 54;
    const int MegabyteShift = 20;
    const double LookHeight = 430, LookTilesHeight = 72, LookWheelStep = 80;
    const double LookEdgeZone = 70, LookEdgeScale = 0.8;
    const int LargestScale = 130, ScaleStep = 5;
    const int LargestGap = 24, GapStep = 2;

    const int PointerLyricOff = 0, FirstPointerLyricShape = 1;

    Border? _openLookTiles;
    readonly Spring _lookScroll = new(0, 260, 30);
    readonly Spring _updateNotesScroll = new(0, 260, 30);

    void SettingsRow_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Settings);

    void UpdateRow_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Update);

    void UpdateBack_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Settings);

    void LookRow_Click(object sender, RoutedEventArgs e)
    {
        _lookScroll.Snap(0);
        ShowPanel(Panel.Look);
    }

    void SettingsBack_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Menu);

    void Exit_Click(object sender, RoutedEventArgs e) => Exit();

    void UpdateFrequency_Click(object sender, RoutedEventArgs e)
    {
        int index = UpdateFrequency.PickUnderPointer();
        int next = Settings.UpdateIntervals[index];
        if (next == Settings.UpdateMinutes) return;
        bool starting = Settings.UpdateMinutes == 0 || _updateCheckTimer.Interval == TimeSpan.FromSeconds(5);
        Settings.UpdateMinutes = next;
        UpdateFrequency.Set(index, true);
        if (!App.Preview) ScheduleUpdateChecks(starting);
    }

    void Autostart_Click(object sender, RoutedEventArgs e)
    {
        try { Autostart.Set(!Autostart.Enabled); }
        catch (Exception ex) { App.Log(ex); }
        UpdateSwitches(true);
    }

    void Lyrics_Click(object sender, RoutedEventArgs e)
    {
        Settings.Lyrics = !Settings.Lyrics;
        UpdateSwitches(true);
        TrackLyrics();
    }

    void LyricsRow_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Lyrics);

    void LyricsBack_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Settings);

    void Source_Click(object sender, RoutedEventArgs e)
    {
        var picked = (LyricSource)(1 << SourceChips.Children.IndexOf((UIElement)sender));
        LyricSource left = Settings.LyricSources ^ picked;
        if (left != 0)
        {
            Settings.LyricSources = left;
            TrackLyrics();
        }
        UpdateSwitches(true);
    }

    void LyricEffects_Click(object sender, RoutedEventArgs e)
    {
        Settings.LyricEffects = !Settings.LyricEffects;
        UpdateSwitches(true);
        RebuildPlayerLyrics();
    }

    void LyricParting_Click(object sender, RoutedEventArgs e)
    {
        Settings.LyricParting = !Settings.LyricParting;
        UpdateSwitches(true);
        StirLyrics();
    }

    void Rim_Click(object sender, RoutedEventArgs e)
    {
        Settings.Rim = !Settings.Rim;
        UpdateSwitches(true);
        SyncRim();
    }

    void AppVolume_Click(object sender, RoutedEventArgs e)
    {
        Settings.AppVolume = !Settings.AppVolume;
        UpdateSwitches(true);
    }

    void Network_Click(object sender, RoutedEventArgs e)
    {
        Settings.Network = !Settings.Network;
        UpdateSwitches(true);
    }

    void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        Settings.HideFullscreen = !Settings.HideFullscreen;
        UpdateSwitches(true);
        CheckFullscreen();
    }

    void MenuTrackSwipe_Click(object sender, RoutedEventArgs e)
    {
        Settings.TrackSwipe = !Settings.TrackSwipe;
        MenuTrackSwipeSwitch.Set(Settings.TrackSwipe, animate: true);
    }

    void MenuSwipeLeft_Click(object sender, RoutedEventArgs e)
    {
        Settings.TrackSwipeLeftNext = MenuSwipeLeftSegments.PickUnderPointer() == 1;
        MenuSwipeLeftSegments.Set(Settings.TrackSwipeLeftNext ? 1 : 0, animate: true);
    }

    void SyncMenuGestures(bool animate)
    {
        MenuTrackSwipeSwitch.Set(Settings.TrackSwipe, animate);
        MenuSwipeLeftSegments.Set(Settings.TrackSwipeLeftNext ? 1 : 0, animate);
    }

    void UpdateSwitches(bool animate)
    {
        if (_views.ContainsKey(View.Menu)) SyncMenuGestures(animate);
        if (_views.ContainsKey(View.Settings)) SyncSettingsSwitches(animate);
        if (_views.ContainsKey(View.Lyrics)) SyncLyricsSwitches(animate);
        if (_views.ContainsKey(View.Look))
        {
            CompactMusicAnimationSwitch.Set(Settings.CompactMusicAnimation, animate);
            CollapseDelaySegments.Set(Settings.CollapseDelayChoice, animate);
        }
        SyncDiscordSwitches(animate);
    }

    void SyncSettingsSwitches(bool animate)
    {
        LyricsState.Text = Settings.Lyrics ? "Вкл" : Settings.LyricsNeedReview ? "Подтвердить" : "Выкл";
        RimSwitch.Set(Settings.Rim, animate);
        AppVolumeSwitch.Set(Settings.AppVolume, animate);
        MusicSwitch.Set(Settings.Music, animate);
        NetworkSwitch.Set(Settings.Network, animate);
        WeatherSwitch.Set(Settings.Weather, animate);
        FullscreenSwitch.Set(Settings.HideFullscreen, animate);
        AutostartSwitch.Set(Autostart.Enabled, animate);
    }

    void SyncLyricsSwitches(bool animate)
    {
        LyricsSwitch.Set(Settings.Lyrics, animate);
        LyricEffectsSwitch.Set(Settings.LyricEffects, animate);
        PointerLyricSegments.Set(Settings.PointerLyric ? FirstPointerLyricShape + (int)Settings.PointerLyricShape : PointerLyricOff, animate);
        LyricPartingSwitch.Set(Settings.LyricParting, animate);
        for (int i = 0; i < SourceChips.Children.Count; i++)
            ((ToggleButton)SourceChips.Children[i]).IsChecked = Settings.LyricSources.HasFlag((LyricSource)(1 << i));
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_updater.RequiresManualDownload)
            OpenLink(new Uri("https://github.com/Ruslik31/DynamicIsland/releases/latest"));
        else if (_updater.State != Updater.Stage.Available) await _updater.CheckAsync();
        else if (await _updater.PrepareInstallAsync()) FinishUpdate();
    }

    readonly record struct UpdateSnapshot(Updater.Stage Stage, bool Loading, bool Found, Version Version);

    UpdateSnapshot CurrentUpdateSnapshot()
    {
        Updater.Stage stage = _updater.State;
        bool loading = _updater.IsUpdating, found = loading || stage == Updater.Stage.Available;
        return new(stage, loading, found, found ? _updater.LatestVersion ?? Updater.CurrentVersion : Updater.CurrentVersion);
    }

    void RefreshUpdatePage()
    {
        var snapshot = CurrentUpdateSnapshot();
        if (_views.ContainsKey(View.Settings)) SyncUpdateBadge(snapshot);
        if (_views.ContainsKey(View.Update))
        {
            SyncUpdatePage(snapshot);
            if (snapshot.Loading) SyncUpdatePageProgress();
        }
        if (snapshot.Loading) SyncLoadingProgress();
        UpdateView();
    }

    void SyncUpdateBadge(UpdateSnapshot snapshot)
    {
        UpdateText.Foreground = snapshot.Found ? _orange : _dim;
        UpdateText.Text = snapshot.Loading ? _updater.Percent + "%" : "v" + snapshot.Version;
    }

    void SyncUpdatePage(UpdateSnapshot snapshot)
    {
        var (stage, loading, found, version) = snapshot;
        UpdateFrequency.Set(Array.IndexOf(Settings.UpdateIntervals, Settings.UpdateMinutes), false);
        UpdateVersion.Text = version.ToString();
        UpdateFrom.Text = stage switch
        {
            Updater.Stage.Checking => "проверяю…",
            Updater.Stage.Installing => "устанавливаю и перезапускаю…",
            Updater.Stage.Latest => "последняя версия",
            Updater.Stage.Failed => "не получилось",
            _ => found ? "вместо " + Updater.CurrentVersion : "",
        };
        UpdateNotes.SetVisible(found && _updater.Notes.Length > 0);
        string notes = string.Join('\n', _updater.Notes.Select(note => "·  " + note));
        if (UpdateNotesText.Text != notes) _updateNotesScroll.Snap(0);
        UpdateNotesText.Text = notes;

        UpdateButton.SetVisible(!loading);
        UpdateLoad.SetVisible(loading);
        UpdateButton.Content = stage switch
        {
            Updater.Stage.Available when _updater.RequiresManualDownload => "Скачать вручную на GitHub",
            Updater.Stage.Available => "Обновить и перезапустить",
            Updater.Stage.Checking => "Проверяю…",
            Updater.Stage.Idle => "Проверить сейчас",
            Updater.Stage.Failed => "Попробовать ещё раз",
            _ => "Проверить ещё раз",
        };
        if (found) UpdateButton.Background = _orange;
        else UpdateButton.ClearValue(BackgroundProperty);
        UpdateButton.Foreground = found ? Brushes.Black : Brushes.White;

        FitUpdatePage();
    }

    void SyncUpdatePageProgress()
    {
        bool installing = _updater.State == Updater.Stage.Installing;
        UpdateBytes.Text = installing ? "Устанавливаю обновление…" : $"{_updater.DownloadedBytes >> MegabyteShift} из {_updater.TotalBytes >> MegabyteShift} МБ";
        UpdateRing.BeginAnimation(Ring.ProgressProperty, new DoubleAnimation(_updater.Percent / 100.0, Ms(200)));
    }

    void SyncLoadingProgress()
    {
        LoadingText.Text = _updater.State == Updater.Stage.Installing ? "Установка…" : _updater.Percent + "%";
        LoadingRing.BeginAnimation(Ring.ProgressProperty, new DoubleAnimation(_updater.Percent / 100.0, Ms(200)));
    }

    void FitUpdatePage()
    {
        double available = _display is { } display ? display.Bounds.Height / display.Scale : SystemParameters.PrimaryScreenHeight;
        UpdateNotesBox.MaxHeight = Math.Clamp((available - Settings.Gap) * 100 / Settings.Scale - 242, 40, 216);
        UpdateBody.Measure(new Size(UpdatePage.Width, double.PositiveInfinity));
        double height = Math.Ceiling(UpdateBody.DesiredSize.Height) + UpdatePagePadding;
        if (height == UpdatePage.Height) return;

        UpdatePage.Height = height;
        if (_view == View.Update) UpdateTargets();
    }

    double UpdateNotesOverflow => Math.Max(UpdateNotesText.ActualHeight - UpdateNotesBox.ActualHeight, 0);

    void ScrollUpdateNotes(int notches)
    {
        _updateNotesScroll.Target = Math.Clamp(_updateNotesScroll.Target + notches * UpdateNotesWheelStep, 0, UpdateNotesOverflow);
        StartShapeLoop();
    }

    void ApplyUpdateNotesScroll()
    {
        if (!_views.TryGetValue(View.Update, out var page) || !page.IsVisible) return;
        double scrolled = Math.Min(_updateNotesScroll.Value, UpdateNotesOverflow);
        UpdateNotesMove.Y = -scrolled;
        UpdateNotesEdgeTop.Color = EdgeFade(scrolled);
        UpdateNotesEdgeBottom.Color = EdgeFade(UpdateNotesOverflow - scrolled);
    }

    void SizeSlider_Changed(object? sender, EventArgs e) => SetScale((int)SizeSlider.Value);

    void GapSlider_Changed(object? sender, EventArgs e) => SetGap((int)GapSlider.Value);

    void SetScale(int percent)
    {
        int was = Settings.Scale;
        Settings.Scale = percent;
        if (Settings.Scale != was) ApplyLook();
    }

    void SetGap(int px)
    {
        int was = Settings.Gap;
        Settings.Gap = px;
        if (Settings.Gap != was) ApplyLook();
    }

    void Dots_Click(object sender, RoutedEventArgs e)
    {
        Eq.Dots = BubbleEq.Dots = NormalEq.Dots = Settings.Dots = DotsSegments.PickUnderPointer() == 1;
        RefreshLookPage();
    }

    void CompactMusicAnimation_Click(object sender, RoutedEventArgs e)
    {
        Settings.CompactMusicAnimation = !Settings.CompactMusicAnimation;
        UpdateSwitches(true);
        SyncCompactAnimation();
        SyncEq();
    }

    void CollapseDelay_Click(object sender, RoutedEventArgs e)
    {
        Settings.CollapseDelayChoice = CollapseDelaySegments.PickUnderPointer();
        UpdateSwitches(true);
    }

    void Glass_Click(object sender, RoutedEventArgs e)
    {
        Settings.Glass = !Settings.Glass;
        RefreshLookPage();
        SyncGlass(true);
    }

    void SeekStyle_Click(object sender, RoutedEventArgs e)
    {
        Settings.LineBar = SeekStyleSegments.PickUnderPointer() == 1;
        RefreshLookPage();
        SyncSeekStyle(true);
    }

    void SeekHover_Click(object sender, RoutedEventArgs e)
    {
        Settings.SeekHover = (SeekHover)SeekHoverSegments.PickUnderPointer();
        RefreshLookPage();
    }

    void SeekGlow_Click(object sender, RoutedEventArgs e)
    {
        SeekPlain.Glow = SeekLines.Glow = Settings.SeekGlow = !Settings.SeekGlow;
        RefreshLookPage();
    }

    void CompactProgress_Click(object sender, RoutedEventArgs e)
    {
        Settings.CompactProgress = (CompactProgress)CompactProgressSegments.PickUnderPointer();
        RefreshLookPage();
        UpdateMiniProgress();
    }

    void BackdropRow_Click(object sender, RoutedEventArgs e) => ToggleLookTiles(BackdropTiles);

    void LyricChangeRow_Click(object sender, RoutedEventArgs e) => ToggleLookTiles(LyricChangeTiles);

    void HoverRow_Click(object sender, RoutedEventArgs e) => ToggleLookTiles(HoverTiles);

    void BackdropTile_Click(object sender, RoutedEventArgs e)
    {
        Settings.Backdrop = (Backdrop)BackdropStrip.Children.IndexOf((UIElement)sender);
        RefreshLookPage();
        SyncBackdrop();
    }

    void LyricChangeTile_Click(object sender, RoutedEventArgs e)
    {
        Settings.LyricChange = (LyricChange)LyricChangeStrip.Children.IndexOf((UIElement)sender);
        RefreshLookPage();
    }

    void HoverTile_Click(object sender, RoutedEventArgs e)
    {
        Settings.Hover = (Hover)HoverStrip.Children.IndexOf((UIElement)sender);
        RefreshLookPage();
    }

    void ToggleLookTiles(Border tiles)
    {
        _openLookTiles = tiles == _openLookTiles ? null : tiles;
        SlideLookTiles(BackdropTiles, BackdropChevron);
        SlideLookTiles(LyricChangeTiles, LyricChangeChevron);
        SlideLookTiles(HoverTiles, HoverChevron);
    }

    void SlideLookTiles(Border tiles, Icon chevron)
    {
        bool open = tiles == _openLookTiles;
        if (!open && tiles.Visibility != Visibility.Visible) return;

        tiles.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new DoubleAnimation(open ? LookTilesHeight : 0, Ms(open ? 320 : 240)) { EasingFunction = ease };
        slide.Completed += (_, _) =>
        {
            if (tiles != _openLookTiles) tiles.Visibility = Visibility.Collapsed;
        };
        tiles.BeginAnimation(HeightProperty, slide);
        tiles.Child.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 1 : 0, Ms(open ? 260 : 160)));
        chevron.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 90 : 0, Ms(240)) { EasingFunction = ease });
    }

    double LookOverflow => Math.Max(LookRows.ActualHeight + LookRows.Margin.Top + LookRows.Margin.Bottom - LookView.Height, 0);

    void LookRows_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double reveal = _openLookTiles == null ? 0
            : _openLookTiles.TranslatePoint(new Point(0, _openLookTiles.ActualHeight), LookRows).Y + LookRows.Margin.Top + LookRows.Margin.Bottom - LookView.Height;
        _lookScroll.Target = Math.Clamp(Math.Max(_lookScroll.Target, reveal), 0, LookOverflow);
        StartShapeLoop();
    }

    void ScrollLook(int notches)
    {
        _lookScroll.Target = Math.Clamp(_lookScroll.Target + notches * LookWheelStep, 0, LookOverflow);
        StartShapeLoop();
    }

    void ShrinkLookEdges(double scrolled)
    {
        double top = Math.Clamp(scrolled / LookEdgeZone, 0, 1), bottom = Math.Clamp((LookOverflow - scrolled) / LookEdgeZone, 0, 1);
        foreach (FrameworkElement row in LookRows.Children)
        {
            double middle = VisualTreeHelper.GetOffset(row).Y + LookRows.Margin.Top + row.ActualHeight / 2 - scrolled;
            double fromTop = Math.Clamp(middle / LookEdgeZone, 0, 1), fromBottom = Math.Clamp((LookView.Height - middle) / LookEdgeZone, 0, 1);
            double shrink = Math.Max(top * Smooth(1 - fromTop), bottom * Smooth(1 - fromBottom));

            if (row.RenderTransform is not ScaleTransform size)
            {
                row.RenderTransform = size = new ScaleTransform();
                row.RenderTransformOrigin = new Point(0.5, 0.5);
            }
            size.ScaleX = size.ScaleY = 1 - (1 - LookEdgeScale) * shrink;
        }
    }

    static double Smooth(double t) => t * t * (3 - 2 * t);

    void ApplyLookScroll()
    {
        if (!_views.TryGetValue(View.Look, out var page) || !page.IsVisible) return;
        double scrolled = _lookScroll.Value;
        LookEdgeTop.Color = EdgeFade(scrolled);
        LookEdgeBottom.Color = EdgeFade(LookOverflow - scrolled);
        if (LookView.IsVisible) ShrinkLookEdges(scrolled);
        if (LookMove.Y == -scrolled) return;

        LookMove.Y = -scrolled;
        if (_view == View.Look) LookRows.FollowPointer();
    }

    void Accent_Click(object sender, RoutedEventArgs e)
    {
        Settings.Accent = ((RadioButton)sender).Background is SolidColorBrush picked ? picked.Color : null;
        RefreshLookPage();
        SyncAccent();
        SyncRim();
    }

    void RefreshLookPage()
    {
        if (!_views.ContainsKey(View.Look)) return;
        SizeText.Text = Settings.Scale + "%";
        GapText.Text = Settings.Gap + " px";
        SizeSlider.Set(Settings.Scale, LookView.IsVisible);
        GapSlider.Set(Settings.Gap, LookView.IsVisible);
        DotsSegments.Set(Settings.Dots ? 1 : 0, LookView.IsVisible);
        SeekStyleSegments.Set(Settings.LineBar ? 1 : 0, LookView.IsVisible);
        SeekHoverSegments.Set((int)Settings.SeekHover, LookView.IsVisible);
        SeekGlowSwitch.Set(Settings.SeekGlow, LookView.IsVisible);
        CompactProgressSegments.Set((int)Settings.CompactProgress, LookView.IsVisible);
        GlassSwitch.Set(Settings.Glass, LookView.IsVisible);
        PageElement<Toggle>(LookView, "MusicBassToggle").Set(Settings.Bass, LookView.IsVisible);
        PageElement<Segments>(LookView, "MusicEarSegments").Set((int)Settings.MusicEarMode, LookView.IsVisible);
        SyncBassPreview();
        CompactMusicAnimationSwitch.Set(Settings.CompactMusicAnimation, LookView.IsVisible);
        CollapseDelaySegments.Set(Settings.CollapseDelayChoice, LookView.IsVisible);
        ((RadioButton)BackdropStrip.Children[(int)Settings.Backdrop]).IsChecked = true;
        ((RadioButton)LyricChangeStrip.Children[(int)Settings.LyricChange]).IsChecked = true;
        ((RadioButton)HoverStrip.Children[(int)Settings.Hover]).IsChecked = true;
        BackdropText.Text = Settings.Backdrop switch
        {
            Backdrop.Matrix => "Матрица",
            Backdrop.Stars => "Звёзды",
            Backdrop.MatrixAndStars => "Матрица и звёзды",
            Backdrop.Cover => "Обложка",
            _ => "Свечение",
        };
        LyricChangeText.Text = Settings.LyricChange switch
        {
            LyricChange.Wave => "Волна по буквам",
            LyricChange.Drum => "Барабан по словам",
            _ => "Плавно",
        };
        HoverText.Text = Settings.Hover switch
        {
            Hover.Magnet => "Магнит",
            Hover.Flow => "Перетекание",
            _ => "Диск",
        };
        foreach (RadioButton dot in AccentStrip.Children)
        {
            Color? color = dot.Background is SolidColorBrush own ? own.Color : null;
            if (color != Settings.Accent) continue;
            dot.IsChecked = true;
            AccentText.Text = (string)dot.Tag;
        }
    }

    void ApplyLook()
    {
        RefreshLookPage();
        _userScale.Target = Settings.Scale / 100.0;
        _topGap.Target = Settings.Gap;
        UpdateTargets();
    }
}
