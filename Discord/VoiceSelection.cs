namespace DynamicIsland.Discord;

internal static class VoiceSelection
{
    internal static bool UseRpc(bool rpcConnected, VoiceState rpc, bool bridgeConnected, VoiceState bridge)
        => rpcConnected && (rpc.Channel is not null || !bridgeConnected || bridge.Channel is null)
           && !(bridgeConnected && rpc.AwaitingRoster && rpc.Target?.SameCall(bridge.Target) == true
               && bridge.Members.Count > 0);

    internal static bool? MatchingBridgeAfk(VoiceChannel? selected, VoiceChannel? bridge)
        => selected is not null && bridge is not null &&
           selected.Id == bridge.Id && selected.GuildId == bridge.GuildId ? bridge.IsAfk : null;

    internal static VoiceState Select(bool rpcConnected, VoiceState rpc, bool bridgeConnected, VoiceState bridge)
    {
        if (!UseRpc(rpcConnected, rpc, bridgeConnected, bridge))
            return bridgeConnected ? bridge : new(null, [], false, false);

        if (bridgeConnected && rpc.Channel is { } channel &&
            MatchingBridgeAfk(channel, bridge.Channel) is { } afk && afk != channel.IsAfk)
            return rpc with { Channel = channel with { IsAfk = afk } };

        return rpc;
    }

    internal static VoiceState WithSpeaker(VoiceState state, string id, bool speaking)
    {
        for (int i = 0; i < state.Members.Count; i++)
        {
            VoiceMember member = state.Members[i];
            if (member.Id != id || member.Speaking == speaking) continue;
            var members = state.Members.ToArray();
            members[i] = member with { Speaking = speaking };
            return state with { Members = members };
        }
        return state;
    }
}
