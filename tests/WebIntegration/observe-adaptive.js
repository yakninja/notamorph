// Capture only this page's PCM output. No microphone, device tap or system audio.
window.audit = {actions: [], state: {}, firstFrame: null};
audit.sent = 0;
const post = MessagePort.prototype.postMessage;
MessagePort.prototype.postMessage = function(data,...args) {
    if (data?.type === "block" && ArrayBuffer.isView(data.pcm)) audit.sent += data.pcm.length / 2;
    return post.call(this,data,...args);
};
document.addEventListener("visibilitychange",() => { if (document.hidden) audit.hiddenFrame = audit.sent; });
const workletModule = Worklet.prototype.addModule;
Worklet.prototype.addModule = async function(url, ...args) {
    if (String(url).endsWith("/notamorph-pcm.js")) await workletModule.call(this, "/recorder.js");
    return workletModule.call(this, url, ...args);
};
const connect = AudioNode.prototype.connect;
AudioNode.prototype.connect = function(target, ...args) {
    const result = connect.call(this,target,...args);
    if (!(this instanceof AudioWorkletNode) || target !== this.context.destination || audit.context) return result;
    const ctx = audit.context = this.context;
    const recorder = new AudioWorkletNode(ctx,"stereo-recorder",{numberOfOutputs:1,outputChannelCount:[2],channelCount:2,channelCountMode:"explicit"});
    connect.call(this,recorder); connect.call(recorder,target);
    const chunks = [];
    recorder.port.onmessage = async ({data}) => {
        if (ArrayBuffer.isView(data)) chunks.push(data);
        else if (data === "done") {
            const response = await fetch("/capture", {method:"POST",body:new Blob(chunks)});
            audit.saved = response.ok;
        } else audit.firstFrame = data.firstFrame;
    };
    recorder.port.postMessage(ctx.sampleRate * 16);
    return result;
};
window.addEventListener("score-state",e => { audit.state = e.detail; });
window.addEventListener("score-command",e => { audit.actions.push({...e.detail,time:audit.commandTime}); });
document.addEventListener("input",() => { audit.commandTime = audit.context?.currentTime; },true);
