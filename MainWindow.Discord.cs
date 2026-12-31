using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DynamicIsland.Discord;
using static DynamicIsland.Motion;

namespace DynamicIsland;

public partial class MainWindow
{
    // Аватарка почти во всю высоту пилюли (34); по 6 с краёв оставляют место значку на правом нижнем краю последней
    const double VoiceAvatarSize = 32, VoiceOverflowWidth = 26;
    const double VoiceWidthPadding = 12;
    const double VoiceRowHeight = 38, VoiceRowAvatar = 32, VoiceMoreHeight = 24;
    const double VoiceBigChrome = 132;
    const int VoiceBigRows = 6, VolumeStepPercent = 5;
    const double MutedDiscAlpha = 0.25, PlainDiscAlpha = 0.18;
    static readonly Regex ChatLink = new(@"^discord://-/channels/(\d+|@me)/\d+$", RegexOptions.Compiled);

    readonly SolidColorBrush _muteDisc = new(Colors.White.WithAlpha(PlainDiscAlpha));
    readonly SolidColorBrush _deafenDisc = new(Colors.White.WithAlpha(PlainDiscAlpha));
    readonly Dictionary<string, Avatar> _compactAvatars = [];
    readonly Dictionary<string, Avatar> _bigAvatars = [];
    readonly Dictionary<string, TextBlock> _rowVolumes = [];
    double _voiceWidth = 64;
    string _compactKey = "";
    int _shownVoiceSeconds = -1;
    Action? _messageOpen;
    VoiceTarget? _pressedCall;
    readonly System.Windows.Threading.DispatcherTimer _voiceErrorTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    bool ShowsVoice => Settings.DiscordEnabled && Settings.DiscordVoice && _discord.InCall;

    void PrepareDiscord()
    {
        VoiceMuteDisc.Fill = _muteDisc;
        VoiceDeafenDisc.Fill = _deafenDisc;
        _discord.LinkChanged += OnDiscordLink;
        _discord.StatusChanged += SyncDiscordTexts;
        _discord.ControlFailed += error =>
        {
            if (_view != View.VoiceBig)
            {
                Notify(Glyph.Cross, _red, "Discord", error);
                return;
            }
            VoiceGuildName.Text = error;
            _voiceErrorTimer.Stop();
            _voiceErrorTimer.Start();
        };
        _voiceErrorTimer.Tick += (_, _) =>
        {
            _voiceErrorTimer.Stop();
            VoiceGuildName.Text = _discord.Voice.Channel?.GuildName ?? "Личный звонок";
        };
        _discord.ProfileChanged += SyncDiscordBassAvatar;
        _discord.VoiceChanged += OnDiscordVoice;
        _discord.SpeakingChanged += OnDiscordSpeaking;
        _discord.MemberMoved += OnDiscordMember;
        _discord.MessageReceived += OnDiscordMessage;
        Application.Current.Exit += (_, _) => _discord.Dispose();
    }

    void StartDiscord()
    {
        if (!Settings.DiscordEnabled)
        {
            SyncVoice();
            SyncDiscordTexts();
            SyncDiscordSwitches(false);
            return;
        }
        string[] args = Environment.GetCommandLineArgs();
        if (args.Contains("--demo")) _discord.StartDemo(args.Contains("--demo-message"));
        else _discord.Start(Settings.DiscordUsePlugin);
        SyncVoice();
        SyncDiscordTexts();
        SyncDiscordSwitches(false);
    }

    // ---------- связь с Discord (RPC / плагин) ----------

    void OnDiscordLink()
    {
        SyncDiscordTexts();
        if (!Settings.DiscordLink) return;
        bool linked = _discord.Linked;
        // Без Discord канал дёргается при каждой попытке переподключения:
        // уведомляем только когда состояние действительно поменялось.
        if (linked == _linkNotified) return;
        if (_linkNotified == null && !linked) { _linkNotified = false; return; }
        _linkNotified = linked;
        if (linked)
        {
            string mode = _discord.IsRpcConnected && _discord.IsBridgeConnected
                ? "Нативно + плагин"
                : _discord.IsRpcConnected
                    ? "Нативно (RPC)"
                    : "Плагин подключён";
            Notify(Glyph.Check, _green, "Discord", mode);
        }
        else Notify(Glyph.Cross, _dim, "Discord", "Discord отключился");
    }

    bool? _linkNotified;

    bool CanRetryAuthorization => _discord.Authorization is RpcAuthorization.Denied or RpcAuthorization.Failed or RpcAuthorization.Reset;

    void DiscordAuthorization_Click(object sender, RoutedEventArgs e)
    {
        if (CanRetryAuthorization) _discord.RetryAuthorization();
        else if (!_discord.ResetAuthorization()) DiscordStatus.Text = "Не удалось удалить токен RPC";
    }

    void SyncMenuDiscord() =>
        MenuDiscord.Text = !Settings.DiscordEnabled ? "выкл" :
            _discord.InCall ? "в звонке" : _discord.Linked ? "подключён" : "ждёт Discord";

    void SyncDiscordTexts()
    {
        if (_views.ContainsKey(View.Menu)) SyncMenuDiscord();
        DiscordAuthorizationLabel.Text = CanRetryAuthorization ? "Повторить подключение RPC" : "Сбросить авторизацию RPC";
        DiscordAuthorizationButton.IsEnabled = !CanRetryAuthorization || _discord.Started;
        DiscordFiltersStatus.SetVisible(!_discord.FiltersAvailable);
        DiscordFiltersStatus.Text = "Уведомления скрыты. Фильтры Discord недоступны.";
        if (!Settings.DiscordEnabled)
        {
            DiscordDot.Fill = (Brush)FindResource("Faint");
            SyncPluginRow();
            DiscordStatus.Text = "Отключено в настройках";
            return;
        }
        bool linked = _discord.Linked;
        DiscordDot.Fill = linked ? _green : (Brush)FindResource("Faint");
        SyncPluginRow();
        string? auth = _discord.Authorization switch
        {
            RpcAuthorization.Authorizing => "Подтвердите доступ в Discord",
            RpcAuthorization.Retrying => "Повторяю авторизацию RPC",
            RpcAuthorization.Denied => "Доступ RPC не разрешён",
            RpcAuthorization.Failed => "Ошибка авторизации RPC",
            RpcAuthorization.Reset => "Авторизация RPC сброшена",
            _ => null
        };
        if (auth != null)
        {
            DiscordStatus.Text = auth;
            return;
        }
        if (!Settings.DiscordUsePlugin)
        {
            DiscordStatus.Text = _discord.IsRpcConnected ? "Только RPC · плагин выключен" : "Только RPC · жду Discord";
            return;
        }
        if (!linked)
        {
            DiscordStatus.Text = !_discord.Started
                ? "Не удалось запустить подключение"
                : "Жду Discord: запустите приложение";
            return;
        }

        if (_discord.IsRpcConnected && _discord.IsBridgeConnected)
        {
            DiscordStatus.Text = $"Подключён нативно + плагин v{_discord.PluginVersion}";
        }
        else if (_discord.IsRpcConnected)
        {
            DiscordStatus.Text = "Подключён нативно через RPC (без BetterDiscord)";
        }
        else
        {
            string update = _discord.PluginVersion != PluginInstaller.BundledVersion ? " · устарел" : "";
            DiscordStatus.Text = "Подключён · плагин v" + _discord.PluginVersion + update;
        }
    }

    void SyncPluginRow()
    {
        var stage = PluginInstaller.Check();
        if (_discord.IsRpcConnected && stage == PluginInstaller.Stage.NoBetterDiscord)
        {
            DiscordPluginLabel.Text = "Плагин (BetterDiscord / Vesktop)";
            DiscordPluginState.Text = "не требуется";
            return;
        }

        (DiscordPluginLabel.Text, DiscordPluginState.Text) = stage switch
        {
            PluginInstaller.Stage.NoBetterDiscord => ("Плагин (BetterDiscord / Vesktop)", "нет BetterDiscord"),
            PluginInstaller.Stage.Missing => ("Установить плагин", "(опционально)"),
            PluginInstaller.Stage.Outdated => ("Обновить плагин", "v" + PluginInstaller.BundledVersion),
            _ => ("Плагин установлен", "v" + PluginInstaller.BundledVersion),
        };
    }

    void DiscordPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (PluginInstaller.Check() == PluginInstaller.Stage.NoBetterDiscord)
        {
            DiscordStatus.Text = _discord.IsRpcConnected
                ? "Голос работает нативно. Плагин нужен только для BetterDiscord/Vesktop"
                : "BetterDiscord не найден. Запустите официальный Discord для работы через RPC";
            return;
        }
        bool done = PluginInstaller.Install();
        SyncPluginRow();
        DiscordStatus.Text = done ? "Плагин на месте. Включите его: Настройки BetterDiscord → Плагины" : "Не удалось записать плагин";
    }

    // ---------- звонок ----------

    void OnDiscordVoice()
    {
        if (!_discord.InCall && _panel == Panel.Voice) _panel = Panel.None;
        SyncVoice();
        SyncDiscordTexts();
        UpdateView();
        UpdateTargets();
    }

    void SyncVoice()
    {
        SyncVoiceCompact();
        SyncVoiceBig();
        _shownVoiceSeconds = -1;
        UpdateVoiceTime();
    }

    void OnDiscordSpeaking(string userId, bool on)
    {
        bool lit = on && Settings.DiscordSpeaking;
        if (_compactAvatars.TryGetValue(userId, out Avatar? small)) small.Speaking = lit;
        if (_bigAvatars.TryGetValue(userId, out Avatar? big)) big.Speaking = lit;
        if (on && !_compactAvatars.ContainsKey(userId)) SyncVoiceCompact();
    }

    void OnDiscordMember(VoiceMember member, bool joined)
    {
        if (!Settings.DiscordMoves) return;
        if (joined) Notify(Glyph.Plus, _green, member.Name, "Зашёл в канал");
        else Notify(Glyph.Minus, _dim, member.Name, "Вышел из канала");
    }

    void SyncVoiceCompact()
    {
        VoiceMember[] members = [.. _discord.Voice.Members];
        VoiceMember? me = members.FirstOrDefault(member => member.Self);
        VoiceMember[] others = [.. members.Where(member => !member.Self)];
        // «Аватарок в острове» считает и мою: остальные места занимают другие участники, моя всегда крайняя справа
        VoiceMember[] shown = ChooseShown(others, Math.Max(Settings.DiscordAvatarCount - (me is null ? 0 : 1), 0));
        int extra = others.Length - shown.Length;
        VoiceMember[] strip = me is null ? shown : [.. shown, me];

        bool isAfk = IsAfkChannel(_discord.Voice.Channel);
        string key = string.Join(',', strip.Select(member => member.Id + "|" + member.Avatar)) + "+" + extra;
        if (key != _compactKey)
        {
            _compactKey = key;
            VoiceAvatars.Children.Clear();
            _compactAvatars.Clear();
            foreach (VoiceMember member in shown) AddCompactAvatar(member);
            if (extra > 0)
            {
                VoiceAvatars.Children.Add(new TextBlock
                {
                    Text = "+" + extra, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = _dim,
                    Width = VoiceOverflowWidth, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
            }
            if (me is not null) AddCompactAvatar(me);

            double width = Math.Max(PillShapes[View.Voice].Width, VoiceWidthPadding + strip.Length * VoiceAvatarSize
                + (extra > 0 ? VoiceOverflowWidth : 0));
            if (width != _voiceWidth)
            {
                _voiceWidth = width;
                if (_view == View.Voice) _morphing = true;
            }
        }

        foreach (VoiceMember member in strip)
        {
            if (!_compactAvatars.TryGetValue(member.Id, out Avatar? avatar)) continue;
            avatar.Speaking = Settings.DiscordSpeaking && _discord.IsSpeaking(member.Id);
            avatar.Status = StatusOf(member);
            avatar.AfkBadge = member.Self && isAfk;
            avatar.Live = member.Stream;
        }
    }

    void AddCompactAvatar(VoiceMember member)
    {
        var avatar = new Avatar { Width = VoiceAvatarSize, Height = VoiceAvatarSize, Source = member.Avatar, Label = member.Name };
        _compactAvatars[member.Id] = avatar;
        VoiceAvatars.Children.Add(avatar);
    }

    /// <summary>Свой микрофон и наушники берём у клиента: он меняется раньше, чем приходит состояние в канале.</summary>
    AvatarStatus StatusOf(VoiceMember member) => StatusOf(member, _discord.Voice);

    internal static AvatarStatus StatusOf(VoiceMember member, VoiceState voice)
    {
        if (member.Mute) return AvatarStatus.ServerMuted;
        bool deaf = member.Deaf || (member.Self ? voice.SelfDeaf : member.SelfDeaf);
        bool muted = member.Self ? voice.SelfMute : member.SelfMute;
        return deaf ? AvatarStatus.Deafened : muted ? AvatarStatus.Muted : AvatarStatus.None;
    }

    VoiceMember[] ChooseShown(VoiceMember[] others, int limit)
    {
        List<VoiceMember> shown = [.. others.Take(limit)];
        foreach (VoiceMember talker in others.Skip(limit).Where(member => _discord.IsSpeaking(member.Id)))
        {
            int slot = shown.FindLastIndex(member => !_discord.IsSpeaking(member.Id));
            if (slot < 0) break;
            shown[slot] = talker;
        }
        return [.. shown];
    }

    void SyncVoiceBig()
    {
        VoiceState voice = _discord.Voice;
        VoiceChannel? channel = voice.Channel;
        string channelName = channel?.Name is { Length: > 0 } name ? name : "Звонок";
        VoiceChannelName.Text = IsAfkChannel(channel) && !channelName.Equals("AFK", StringComparison.OrdinalIgnoreCase)
            ? channelName + " · AFK" : channelName;
        if (!_voiceErrorTimer.IsEnabled) VoiceGuildName.Text = channel?.GuildName ?? "Личный звонок";

        VoiceMembers.Children.Clear();
        _bigAvatars.Clear();
        _rowVolumes.Clear();
        VoiceMember[] ordered = [.. voice.Members.OrderByDescending(member => member.Self).ThenBy(member => member.Name, StringComparer.CurrentCultureIgnoreCase)];
        foreach (VoiceMember member in ordered.Take(VoiceBigRows)) VoiceMembers.Children.Add(CreateMemberRow(member));
        int more = ordered.Length - VoiceBigRows;
        if (more > 0)
        {
            VoiceMembers.Children.Add(new TextBlock
            {
                Text = "и ещё " + more, FontSize = 12, Foreground = _dim, Height = VoiceMoreHeight,
                Margin = new Thickness(10, 4, 0, 0),
            });
        }

        double rows = Math.Min(ordered.Length, VoiceBigRows) * VoiceRowHeight + (more > 0 ? VoiceMoreHeight : 0);
        double height = VoiceBigChrome + Math.Max(rows, VoiceRowHeight);
        if (height != VoiceBigView.Height)
        {
            VoiceBigView.Height = height;
            if (_view == View.VoiceBig) _morphing = true;
        }

        bool serverMute = voice.Members.Any(member => member.Self && member.Mute);
        bool channelAfk = IsAfkChannel(channel);
        bool micOff = voice.SelfMute || voice.SelfDeaf;
        SetDisc(_muteDisc, serverMute || micOff);
        SetDisc(_deafenDisc, voice.SelfDeaf);
        VoiceMuteIcon.Kind = serverMute ? VoiceGlyph.MicLocked : (micOff || channelAfk) ? VoiceGlyph.MicOff : VoiceGlyph.Mic;
        VoiceMuteIcon.Fill = serverMute ? _orange : micOff ? _red : channelAfk ? _dim : Brushes.White;
        System.Windows.Automation.AutomationProperties.SetHelpText(VoiceMuteButton, serverMute ? "Микрофон отключён сервером" : channelAfk ? "Канал бездействия (AFK)" : "Переключить микрофон");
        SyncAfkMarkButton(channel);
        VoiceDeafenIcon.Kind = voice.SelfDeaf ? VoiceGlyph.HeadsetOff : VoiceGlyph.Headset;
        VoiceDeafenIcon.Fill = voice.SelfDeaf ? _red : Brushes.White;
    }

    internal static bool IsAfkChannel(VoiceChannel? channel) => channel is not null &&
        (channel.IsAfk == true || (channel.GuildId is not null && Settings.IsManuallyMarkedAfk(channel.Id)));

    void SyncAfkMarkButton(VoiceChannel? channel)
    {
        bool canMark = channel is { GuildId: not null };
        bool marked = canMark && Settings.IsManuallyMarkedAfk(channel!.Id);
        DiscordAfkMarkButton.IsEnabled = canMark && (channel!.IsAfk != true || marked);
        DiscordAfkMarkLabel.Text = marked ? "Убрать ручную метку AFK"
            : !canMark ? "Сначала зайди в канал сервера"
            : channel!.IsAfk == true ? "AFK назначен сервером"
            : "Отметить этот канал как AFK";
    }

    void DiscordAfkMark_Click(object sender, RoutedEventArgs e)
    {
        if (_discord.Voice.Channel is not { GuildId: not null } channel) return;
        bool marked = Settings.IsManuallyMarkedAfk(channel.Id);
        if (channel.IsAfk == true && !marked) return;
        Settings.SetManuallyMarkedAfk(channel.Id, !marked);
        OnDiscordVoice();
    }

    static void SetDisc(SolidColorBrush disc, bool active)
    {
        Color to = active ? Color.FromRgb(0xFF, 0x45, 0x3A).WithAlpha(MutedDiscAlpha) : Colors.White.WithAlpha(PlainDiscAlpha);
        disc.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, Ms(220)));
    }

    /// <summary>В раскрытом списке состояние показано значками справа в строке, а аватарка глушится у тех, кто без наушников.</summary>
    Grid CreateMemberRow(VoiceMember member)
    {
        AvatarStatus state = StatusOf(member);
        var row = new Grid { Height = VoiceRowHeight, Background = Brushes.Transparent, Tag = member };
        var avatar = new Avatar
        {
            Width = VoiceRowAvatar, Height = VoiceRowAvatar, Source = member.Avatar, Label = member.Name,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0), Dimmed = state == AvatarStatus.Deafened,
            Speaking = Settings.DiscordSpeaking && _discord.IsSpeaking(member.Id),
        };
        _bigAvatars[member.Id] = avatar;
        row.Children.Add(avatar);

        row.Children.Add(new TextBlock
        {
            Text = member.Self ? member.Name + " (вы)" : member.Name, FontSize = 13.5, FontWeight = FontWeights.Medium,
            Margin = new Thickness(52, 0, 96, 0), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var volume = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 76, 0),
        };
        _rowVolumes[member.Id] = volume;
        row.Children.Add(volume);

        var status = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
        };
        if (member.Stream) status.Children.Add(Chip("LIVE", _red));
        if (member.Video) status.Children.Add(StatusIcon(VoiceGlyph.Screen, _dim));
        if (state == AvatarStatus.Deafened) status.Children.Add(StatusIcon(VoiceGlyph.HeadsetOff, _red));
        else if (state == AvatarStatus.ServerMuted) status.Children.Add(StatusIcon(VoiceGlyph.MicLocked, _orange));
        else if (state == AvatarStatus.Muted) status.Children.Add(StatusIcon(VoiceGlyph.MicOff, _red));
        row.Children.Add(status);
        return row;
    }

    static VoiceIcon StatusIcon(VoiceGlyph kind, Brush fill) =>
        new() { Kind = kind, Fill = fill, Width = 16, Height = 16, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    static Border Chip(string text, Brush tint) => new()
    {
        Background = tint, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.Black },
    };

    void UpdateVoiceTime()
    {
        if (!_discord.InCall || !VoiceBigView.IsVisible) return;
        int seconds = (int)(DateTime.UtcNow - _discord.JoinedAt).TotalSeconds;
        if (seconds == _shownVoiceSeconds) return;
        _shownVoiceSeconds = seconds;
        VoiceTime.Text = DescribeElapsed(TimeSpan.FromSeconds(Math.Max(seconds, 0)));
    }

    bool AdjustMemberVolume(int step)
    {
        foreach (UIElement child in VoiceMembers.Children)
        {
            if (child is not Grid { Tag: VoiceMember member } row || !row.IsMouseOver || member.Self) continue;

            int now = (int)Math.Round((member.Volume ?? 100) / VolumeStepPercent) * VolumeStepPercent;
            int next = Math.Clamp(now + step * VolumeStepPercent, 0, 200);
            // Accumulate rapid wheel ticks even before Discord acknowledges the first change.
            row.Tag = member with { Volume = next };
            _discord.SetUserVolume(member.Id, next);
            if (_rowVolumes.TryGetValue(member.Id, out TextBlock? label))
            {
                label.Text = next + "%";
                var show = new DoubleAnimationUsingKeyFrames { Duration = Ms(1500) };
                show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100))));
                show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1100))));
                show.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1500))));
                label.BeginAnimation(OpacityProperty, show);
            }
            return true;
        }
        return false;
    }

    void VoiceControlPressed(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        _pressedCall = _discord.Voice.Target;

    VoiceTarget? TakePressedCall()
    {
        var call = _pressedCall;
        _pressedCall = null;
        return call;
    }

    void VoiceMute_Click(object sender, RoutedEventArgs e) => _discord.ToggleMute(TakePressedCall());

    void VoiceDeafen_Click(object sender, RoutedEventArgs e) => _discord.ToggleDeafen(TakePressedCall());

    // OnDiscordVoice closes the panel once Discord confirms that the call has ended.
    void VoiceLeave_Click(object sender, RoutedEventArgs e) => _discord.Leave(TakePressedCall());

    // ---------- сообщения ----------

    void OnDiscordMessage(ChatMessage message)
    {
        if (!ShouldShow(message)) return;

        MessageAvatar.Source = message.Author.Avatar;
        MessageAvatar.Label = message.Author.Name;
        MessageAuthor.Text = message.Author.Name;
        MessageWhere.Text = Where(message);
        MessageText.Text = Settings.DiscordPreview ? Describe(message) : "Новое сообщение";
        _messageOpen = () => OpenChat(message.DeepLink);

        bool shown = _view == View.Message;
        ShowTransient(View.Message, Settings.DiscordMessageSeconds);
        if (shown) FadeIn(MessageView);
    }

    bool ShouldShow(ChatMessage message)
    {
        if (_doNotDisturb == true) return false;
        bool wanted = message.Reason switch
        {
            "dm" => Settings.DiscordDm,
            "mention" or "role" => Settings.DiscordMention,
            "everyone" => Settings.DiscordEveryone,
            _ => true,
        };
        if (!wanted) return false;
        return !(Settings.DiscordQuietFocused && message.WindowFocused && message.CurrentChannelId == message.ChannelId);
    }

    static string Where(ChatMessage message)
    {
        if (message.IsDM) return "";
        string channel = message.ChannelName.Length > 0 ? "#" + message.ChannelName : "";
        return message.GuildName is { Length: > 0 } guild ? (channel.Length > 0 ? channel + " · " : "") + guild : channel;
    }

    internal static string Describe(ChatMessage message)
    {
        if (message.Text.Trim().Length > 0) return message.Text.Trim();
        if (message.Attachments.Count > 0)
        {
            string first = message.Attachments[0].Name;
            if (message.Attachments.Count > 1) return $"Вложения: {message.Attachments.Count}";
            return message.AllowAttachmentName && !string.IsNullOrWhiteSpace(first) ? "Вложение: " + first : "Вложение";
        }
        if (message.Stickers > 0) return "Стикер";
        return message.Embeds > 0 ? "Ссылка" : "Сообщение";
    }

    static void OpenChat(string link)
    {
        if (!ChatLink.IsMatch(link)) return;
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { App.Log(ex); }
    }

    // ---------- меню и настройки ----------

    void DiscordRow_Click(object sender, RoutedEventArgs e)
    {
        SyncDiscordTexts();
        ShowPanel(Panel.Discord);
    }

    void DiscordEnabled_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordEnabled = !Settings.DiscordEnabled;
        if (Settings.DiscordEnabled)
        {
            StartDiscord();
        }
        else
        {
            _discord.Stop();
            VoiceAvatars.Children.Clear();
            VoiceMembers.Children.Clear();
            _compactAvatars.Clear();
            _shownVoiceSeconds = -1;
        }
        UpdateSwitches(true);
        SyncDiscordTexts();
        UpdateView();
        UpdateTargets();
    }

    void DiscordBack_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Menu);

    void DiscordVoiceRow_Click(object sender, RoutedEventArgs e)
    {
        SyncAfkMarkButton(_discord.Voice.Channel);
        ShowPanel(Panel.DiscordVoice);
    }

    void DiscordUsePlugin_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordUsePlugin = !Settings.DiscordUsePlugin;
        _discord.SetBridgeEnabled(Settings.DiscordUsePlugin);
        SyncDiscordSwitches(true);
        SyncDiscordTexts();
    }

    void DiscordVoiceBack_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Discord);

    void DiscordMessagesRow_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.DiscordMessages);

    void DiscordMessagesBack_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Discord);

    void SyncDiscordSwitches(bool animate)
    {
        DiscordEnabledSwitch.Set(Settings.DiscordEnabled, animate);
        DiscordUsePluginSwitch.Set(Settings.DiscordUsePlugin, animate);
        DiscordLinkSwitch.Set(Settings.DiscordLink, animate);
        DiscordVoiceSwitch.Set(Settings.DiscordVoice, animate);
        DiscordBassToggle.Set(Settings.DiscordBass, animate);
        DiscordEarSegments.Set((int)Settings.DiscordEarMode, animate);
        DiscordMusicLayoutSegments.Set((int)Settings.DiscordMusicState, animate);
        SyncDiscordBassPreview();
        DiscordSpeakingSwitch.Set(Settings.DiscordSpeaking, animate);
        DiscordMovesSwitch.Set(Settings.DiscordMoves, animate);
        DiscordInGamesSwitch.Set(Settings.DiscordInGames, animate);
        DiscordMusicBubbleSwitch.Set(Settings.DiscordMusicBubble, animate);
        DiscordAvatarsSegments.Set(Settings.DiscordAvatars, animate);
        DiscordDmSwitch.Set(Settings.DiscordDm, animate);
        DiscordMentionSwitch.Set(Settings.DiscordMention, animate);
        DiscordEveryoneSwitch.Set(Settings.DiscordEveryone, animate);
        DiscordPreviewSwitch.Set(Settings.DiscordPreview, animate);
        DiscordQuietSwitch.Set(Settings.DiscordQuietFocused, animate);
        DiscordMessageTimeSegments.Set(Settings.DiscordMessageTime, animate);
    }

    void DiscordLink_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordLink = !Settings.DiscordLink;
        UpdateSwitches(true);
    }

    void DiscordVoice_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordVoice = !Settings.DiscordVoice;
        UpdateSwitches(true);
        UpdateView();
    }

    void DiscordSpeaking_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordSpeaking = !Settings.DiscordSpeaking;
        UpdateSwitches(true);
        SyncVoice();
    }

    void DiscordMoves_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordMoves = !Settings.DiscordMoves;
        UpdateSwitches(true);
    }

    void DiscordInGames_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordInGames = !Settings.DiscordInGames;
        UpdateSwitches(true);
    }

    void DiscordMusicLayout_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordMusicState = (DiscordMusicState)DiscordMusicLayoutSegments.PickUnderPointer();
        SyncDiscordSwitches(true);
        UpdateTargets();
        UpdateLyric(true);
    }

    void DiscordMusicBubble_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordMusicBubble = !Settings.DiscordMusicBubble;
        UpdateSwitches(true);
        UpdateView();
    }

    void DiscordAvatars_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordAvatars = DiscordAvatarsSegments.PickUnderPointer();
        UpdateSwitches(true);
        SyncVoiceCompact();
        UpdateTargets();
    }

    void DiscordDm_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordDm = !Settings.DiscordDm;
        UpdateSwitches(true);
    }

    void DiscordMention_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordMention = !Settings.DiscordMention;
        UpdateSwitches(true);
    }

    void DiscordEveryone_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordEveryone = !Settings.DiscordEveryone;
        UpdateSwitches(true);
    }

    void DiscordPreview_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordPreview = !Settings.DiscordPreview;
        UpdateSwitches(true);
    }

    void DiscordQuiet_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordQuietFocused = !Settings.DiscordQuietFocused;
        UpdateSwitches(true);
    }

    void DiscordMessageTime_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordMessageTime = DiscordMessageTimeSegments.PickUnderPointer();
        UpdateSwitches(true);
    }

    void Music_Click(object sender, RoutedEventArgs e)
    {
        Settings.Music = !Settings.Music;
        UpdateSwitches(true);
        TrackLyrics();
        SyncRim();
        UpdateView();
    }
}
