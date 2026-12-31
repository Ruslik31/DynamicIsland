using DynamicIsland.Discord;

namespace DynamicIsland;

sealed partial class DiscordService
{
    // Commands belong to a displayed call, never just to the last socket that connected.
    sealed record PendingControl(VoiceTarget Displayed, VoiceTarget Destination, VoiceControl Action,
        VoiceTarget? Alternative)
    {
        internal readonly string Id = Guid.NewGuid().ToString("N");
        internal string Key => Action.Name + Action.UserId;
    }

    readonly Dictionary<string, PendingControl> _controls = [];
    internal event Action<string>? ControlFailed;

    public void ToggleMute(VoiceTarget? pressed = null) =>
        Control(new("setMute", !Voice.SelfMute), pressed);

    public void ToggleDeafen(VoiceTarget? pressed = null) =>
        Control(new("setDeaf", !Voice.SelfDeaf), pressed);

    public void Leave(VoiceTarget? pressed = null) => Control(new("leave"), pressed);

    public void SetUserVolume(string userId, int percent) =>
        Control(new("setVolume", UserId: userId, Volume: Math.Clamp(percent, 0, 200)), null);

    bool Live(VoiceTarget call) => call.Rpc
        ? _rpc.IsConnected && ReferenceEquals(_rpc.Target, call)
        : _bridge.IsConnected && ReferenceEquals(_bridge.Target, call);

    bool Current(VoiceTarget call) =>
        ReferenceEquals(Voice.Target, call) && Live(call) && UseRpc == call.Rpc &&
        (call.Rpc || ReferenceEquals(_rpcVoice.Target, _rpc.Target));

    bool Supported(VoiceTarget target, VoiceControl action) => Live(target)
        && (target.Rpc || _bridge.Supports(target, action));

    void Control(VoiceControl action, VoiceTarget? pressed)
    {
        if (!Started || _demo || !InCall) return;
        if (Voice.Target is not { } shown || (pressed != null && !ReferenceEquals(pressed, shown))
            || !Current(shown) || (action.UserId != null && !Voice.Members.Any(m => m.Id == action.UserId && !m.Self)))
        {
            ControlFailed?.Invoke("Звонок изменился");
            Refresh();
            return;
        }

        VoiceTarget? other = shown.Rpc ? _bridgeVoice.Target : _rpcVoice.Target;
        if (other is null || !shown.SameCall(other) || !Supported(other, action)) other = null;
        if (Supported(shown, action)) SendControl(new(shown, shown, action, other));
        else if (other != null) SendControl(new(shown, other, action, null));
        else ControlFailed?.Invoke("Обновите плагин");
    }

    void SendControl(PendingControl pending)
    {
        // A later wheel movement replaces the desired volume, not the current call.
        _controls[pending.Key] = pending;
        if (pending.Destination.Rpc) _ = SendRpcControlAsync(pending);
        else if (!_bridge.Control(pending.Destination, pending.Action, pending.Id))
        {
            Fail(pending);
            return;
        }
        _ = CheckControlAsync(pending);
    }

    async Task SendRpcControlAsync(PendingControl pending)
    {
        var result = await _rpc.ControlAsync(pending.Destination, pending.Action).ConfigureAwait(false);
        if (result == false) Post(() => Rejected(pending));
    }

    void OnBridgeResult(string id, bool ok)
    {
        if (!ok && _controls.Values.FirstOrDefault(c => !c.Destination.Rpc && c.Id == id) is { } pending)
            Rejected(pending);
    }

    bool Pending(PendingControl control) =>
        _controls.TryGetValue(control.Key, out var current) && ReferenceEquals(control, current);

    void Rejected(PendingControl pending)
    {
        if (!Pending(pending)) return;
        // Only a definitive rejection can select another transport. Never retry an
        // unanswered toggle, even when both clients point at the same channel.
        if (pending.Alternative is { } alternative && Current(pending.Displayed)
            && Live(pending.Destination) && Supported(alternative, pending.Action))
            SendControl(new(pending.Displayed, alternative, pending.Action, null));
        else Fail(pending);
    }

    void Fail(PendingControl pending)
    {
        if (!Pending(pending)) return;
        _controls.Remove(pending.Key);
        ControlFailed?.Invoke("Нет подтверждения");
    }

    void ReconcileControls()
    {
        foreach (var pending in _controls.Values.ToArray())
        {
            if (ReferenceEquals(Voice.Target, pending.Displayed) && pending.Action.Applied(Voice)
                || pending.Action.Name == "leave" && !InCall &&
                   (pending.Displayed.Rpc ? _rpc.IsConnected : _bridge.IsConnected))
                _controls.Remove(pending.Key);
            else if (!Current(pending.Displayed) || !Live(pending.Destination))
                Fail(pending);
        }
    }

    async Task CheckControlAsync(PendingControl pending)
    {
        // A successful ack confirms receipt. Only the resulting state confirms the action.
        await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        Post(() =>
        {
            if (!Pending(pending)) return;
            if (Current(pending.Displayed)) Refresh();
            else Fail(pending);
        });
        await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        Post(() => Fail(pending));
    }
}
