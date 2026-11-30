// Record only the dedicated test window and its audio producer.
const state = window.runState = {
    visibility: [document.visibilityState], state: null, errors: [], maxQueue: 0,
    maxBlockGapMs: 0, lastBlock: 0, maxRafGapMs: 0, moves: [], gaps: []
};
function appendRecent(list, value) {
    list.push(value);
    if (list.length > 30) list.shift();
}
function gap(kind, ms) {
    if (ms > 120) appendRecent(state.gaps, {kind, ms: Math.round(ms), at: Math.round(performance.now())});
}
let position = "", lastFrame = performance.now(), lastTimer = lastFrame;
function frame() {
    const now = performance.now();
    const delta = now - lastFrame;
    lastFrame = now;
    state.maxRafGapMs = Math.max(state.maxRafGapMs, delta);
    gap("raf", delta);
    const current = [screenX, screenY, devicePixelRatio].join(",");
    if (current !== position) {
        position = current;
        appendRecent(state.moves, {at: Math.round(now), position});
    }
    requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
setInterval(() => {
    const now = performance.now();
    gap("timer", now - lastTimer);
    lastTimer = now;
}, 50);

const post = MessagePort.prototype.postMessage;
MessagePort.prototype.postMessage = function(message) {
    if (message?.type === "block") {
        const now = performance.now();
        if (state.lastBlock) {
            const delta = now - state.lastBlock;
            state.maxBlockGapMs = Math.max(state.maxBlockGapMs, delta);
            gap("upload", delta);
        }
        state.lastBlock = now;
    }
    return post.apply(this, arguments);
};
document.addEventListener("visibilitychange", () => state.visibility.push(document.visibilityState));
addEventListener("score-command", event => {
    if (event.detail.error) state.errors.push(event.detail.error);
});
addEventListener("score-state", event => {
    state.state = event.detail;
    state.maxQueue = Math.max(state.maxQueue, event.detail.rendered - event.detail.audible);
});
