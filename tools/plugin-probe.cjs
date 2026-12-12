const assert = require("node:assert/strict");
const Bridge = require("../plugin/DiscordIslandBridge.plugin.js");
global.BdApi = { Data: { load() {} }, Patcher: { unpatchAll() {} } };
let channel = "one", members = [{ userId: "42" }];
const plugin = new Bridge();
plugin.resolveModules = () => {
    plugin.m = {
        selChannel: { getVoiceChannelId: () => channel },
        voice: { getVoiceStatesForChannel: () => members },
    };
};
plugin.nameOf = () => "probe";
plugin.avatarOf = () => null;
plugin.connect = plugin.subscribe = () => {};
plugin.start();
const pending = new Map();
let serial = 0;
global.setTimeout = fn => { pending.set(++serial, fn); return serial; };
global.clearTimeout = id => pending.delete(id);
for (let i = 0; i < 1000; i++) {
    plugin.scheduleVoice();
    plugin.scheduleVoice();
    assert.equal(pending.size, 1);
    const [id, fn] = pending.entries().next().value;
    pending.delete(id);
    fn();
    assert.equal(plugin.timers.size, 0);
}
console.log("PASS 1000 debounced voice refreshes without retained timers");
plugin.onSpeaking({ userId: "42", speaking: true });
assert.equal(plugin.voiceSnapshot().members[0].speaking, true);
channel = "two";
assert.equal(plugin.voiceSnapshot().members[0].speaking, false);
plugin.onSpeaking({ userId: "42", speaking: true });
members = [];
plugin.voiceSnapshot();
assert.equal(plugin.speaking.size, 0);
console.log("PASS switch and removal clear speaker state");
plugin.scheduleVoice();
plugin.stop();
assert.equal(pending.size, 0);
plugin.start();
plugin.scheduleVoice();
assert.equal(pending.size, 1);
plugin.stop();
assert.equal(pending.size, 0);
console.log("PASS stop and restart with a pending timer");
