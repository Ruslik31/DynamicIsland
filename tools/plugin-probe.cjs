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
global.document = { hasFocus: () => false };
const p = new Bridge();
const frames = [];
p.send = frame => { frames.push(frame); return true; };
p.nameOf = () => "Test";
p.settings = { includeText: false, forward: "notify" };
p.m = {
    user: { getCurrentUser: () => ({ id: "11" }), getUser: () => null },
    channel: { getChannel: () => ({ type: 1, id: "100" }) },
    rel: { isBlocked: () => false }, ugs: { isChannelMuted: () => false },
    selChannel: { getVoiceChannelId: () => "100" }
};
const msg = { channelId: "100", message: { id: "1", author: { id: "333" }, content: "private",
    attachments: [{ filename: "private.txt", content_type: "text/plain" }] } };
function deliver() {
    frames.length = 0;
    p.onMessage(msg);
    return frames.find(f => f.t === "message");
}
const hidden = deliver();
assert.equal(hidden.text, "");
assert.equal(hidden.attachments.length, 1);
assert.ok(!JSON.stringify(hidden).includes("private"));
p.settings.includeText = true;
assert.equal(deliver().attachments[0].name, "private.txt");
const broken = () => { throw new Error("Store unavailable"); };
for (const [key, fn] of [["rel", "isBlocked"], ["ugs", "isChannelMuted"]]) {
    const store = p.m[key];
    for (const bad of [null, {}, { [fn]: broken }, { [fn]: () => undefined }]) {
        p.m[key] = bad;
        assert.equal(deliver(), undefined);
        assert.ok(frames.some(f => f.t === "filters" && f.available === false));
        p.m[key] = store;
        assert.ok(deliver());
        assert.ok(frames.some(f => f.t === "filters" && f.available === true));
    }
    p.m[key] = { [fn]: () => true };
    assert.equal(deliver(), undefined);
    p.m[key] = store;
}
msg.message.flags = 4096;
assert.equal(deliver(), undefined);
console.log("PASS hidden filenames, missing, broken and recovered filters, mute, block and silent");

let leaves = 0;
p.m.channelActions = { disconnect() { leaves++; } };
for (const [accountId, channelId] of [["22", "100"], ["11", "101"], ["11", "100"]]) {
    p.onCommand({ c: "leave", id: "cmd", accountId, channelId });
    assert.equal(frames.at(-1).ok, accountId === "11" && channelId === "100");
}
assert.equal(leaves, 1);
console.log("PASS plugin revalidates account and channel immediately before command");
