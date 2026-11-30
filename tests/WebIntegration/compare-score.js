// Selenium installs this after Unity loads and before clicking Play.
const ready = arguments[arguments.length - 1];
(async () => {
    const reference = await (await fetch(window.referenceUrl || "/reference.wav")).arrayBuffer();
    const wav = new DataView(reference);
    const tag = at => String.fromCharCode(...new Uint8Array(reference, at, 4));
    let rate, expected;
    for (let at = 12; at + 8 <= reference.byteLength;) {
        const size = wav.getUint32(at + 4, true);
        if (tag(at) === "fmt ") {
            if (wav.getUint16(at + 8, true) !== 3 || wav.getUint16(at + 10, true) !== 2 ||
                wav.getUint16(at + 22, true) !== 32) throw Error("Expected Float32 stereo WAV");
            rate = wav.getUint32(at + 12, true);
        }
        if (tag(at) === "data") expected = new Float32Array(reference, at + 8, size / 4);
        at += 8 + size + size % 2;
    }
    if (!rate || !expected?.length) throw Error("Missing reference audio");
    const originalModule = Worklet.prototype.addModule;
    Worklet.prototype.addModule = async function(url, ...args) {
        if (String(url).endsWith("/notamorph-pcm.js"))
            await originalModule.call(this, "/recorder.js");
        return originalModule.call(this, url, ...args);
    };
    const originalConnect = AudioNode.prototype.connect;
    const originalClose = AudioContext.prototype.close;
    let recordingContext, done;
    const captured = new Promise(resolve => { done = resolve; });
    AudioContext.prototype.close = function() {
        // The player disconnects its source before closing. Keep the silent recorder
        // clocked long enough to capture padding on both sides of playback.
        return this === recordingContext ? captured.then(() => originalClose.call(this)) : originalClose.call(this);
    };
    AudioNode.prototype.connect = function(target, ...args) {
        const result = originalConnect.call(this, target, ...args);
        if (!(this instanceof AudioWorkletNode) || target !== this.context.destination || recordingContext) return result;
        recordingContext = this.context;
        const recorder = new AudioWorkletNode(recordingContext, "stereo-recorder", {
            numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: "explicit"
        });
        originalConnect.call(this, recorder);
        originalConnect.call(recorder, target);
        const data = new Float32Array(expected.length + rate * 2 * 5);
        let offset = 0;
        recorder.port.onmessage = async ({data: message}) => {
            if (ArrayBuffer.isView(message)) { data.set(message, offset); offset += message.length; }
            if (message !== "done") return;
            try {
                const first = samples => Math.floor(samples.findIndex(x => x !== 0) / 2);
                const a = first(expected), b = first(data);
                if (a < 0 || b < a || offset !== data.length) throw Error(`Invalid alignment: offline=${a}, browser=${b}, received=${offset}/${data.length}`);
                const shift = (b - a) * 2;
                if (shift + expected.length > offset) throw Error("Capture ended early");
                let maxError = 0, firstMismatch = -1;
                // A looping player's next notes legitimately continue beyond an excerpt.
                const end = window.compareLivePrefix ? shift + expected.length : offset;
                // Keep the browser delivering audio while the test checks millions of samples.
                for (let start = 0; start < end; start += 16384) {
                    const stop = Math.min(start + 16384, end);
                    for (let i = start; i < stop; i++) {
                        const j = i - shift;
                        const ref = j >= 0 && j < expected.length ? expected[j] : 0;
                        const error = Math.abs(data[i] - ref);
                        if (error > 2e-6 && firstMismatch === -1) firstMismatch = Math.floor(j / 2);
                        maxError = Math.max(maxError, error);
                    }
                    if (stop < end) await new Promise(resolve => setTimeout(resolve, 0));
                }
                if (!(maxError <= 2e-6)) throw Error(`Peak PCM error ${maxError}, first mismatch at frame ${firstMismatch}, alignment ${shift / 2}`);
                window.scoreComparison = {frames: expected.length / 2, alignmentFrames: shift / 2, maxError};
            } catch (error) { window.scoreComparison = {error: String(error)}; }
            finally { done(); }
        };
        recorder.port.postMessage(data.length / 2);
        return result;
    };
    ready(rate);
})().catch(error => ready(String(error)));
