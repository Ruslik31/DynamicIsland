namespace DynamicIsland.Discord;

public sealed record DiscordUser(string Id, string Name, string? Avatar);

public sealed record VoiceChannel(string Id, string Name, string? GuildId, string? GuildName, int Type, bool? IsAfk = null);

public sealed record VoiceMember(
    string Id, string Name, string? Avatar, bool Self,
    bool SelfMute, bool SelfDeaf, bool Mute, bool Deaf,
    bool Stream, bool Video, bool Speaking,
    double? Volume, bool LocalMute);

// Immutable per call, including reconnects to the same channel.
internal sealed record VoiceTarget(bool Rpc, string AccountId, string ChannelId, string? GuildId)
{
    static long _generation;
    internal long Generation { get; } = Interlocked.Increment(ref _generation);
    internal bool SameCall(VoiceTarget? other) => other is not null && AccountId == other.AccountId &&
        ChannelId == other.ChannelId && GuildId == other.GuildId;
}

internal sealed record VoiceControl(string Name, bool Value = false, string? UserId = null, int Volume = 0)
{
    internal string Capability => Name switch
    {
        "leave" => "channelActions",
        "setVolume" => "volumeActions",
        _ => "mediaActions"
    };

    internal bool Applied(VoiceState state) => Name switch
    {
        "setMute" => state.SelfMute == Value,
        "setDeaf" => state.SelfDeaf == Value,
        "setVolume" => state.Members.Any(m => m.Id == UserId && m.Volume == Volume),
        "leave" => state.Channel is null,
        _ => false
    };
}

internal enum RpcAuthorization { Waiting, Authorizing, Retrying, Denied, Failed, Connected, Reset }

public sealed record VoiceState(
    VoiceChannel? Channel, IReadOnlyList<VoiceMember> Members, bool SelfMute, bool SelfDeaf)
{
    internal VoiceTarget? Target { get; init; }
    // A channel selection arrives before its initial member list.
    internal bool AwaitingRoster { get; init; }
}

public sealed record MessageAuthor(string Id, string Name, string? Avatar, bool Bot);

public sealed record MessageAttachment(string Name, string Type);

/// <summary>Reason: dm, mention, role, everyone или all.</summary>
public sealed record ChatMessage(
    string Id, string Reason, bool Muted,
    string ChannelId, string? GuildId, string ChannelName, string? GuildName, bool IsDM,
    MessageAuthor Author, string Text,
    IReadOnlyList<MessageAttachment> Attachments, int Stickers, int Embeds,
    string? Timestamp, bool WindowFocused, string? CurrentChannelId)
{
    public bool AllowAttachmentName { get; init; }
    /// <summary>Ссылка, которую открывает Discord и переходит в нужный канал.</summary>
    public string DeepLink => $"discord://-/channels/{GuildId ?? "@me"}/{ChannelId}";
}

public sealed record HelloInfo(string Plugin, string? Discord, IReadOnlyDictionary<string, bool> Caps);
