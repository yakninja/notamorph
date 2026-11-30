"use strict";
const arm = document.querySelector("#arm");
const record = document.querySelector("#record");
const statusText = document.querySelector("#status");
const save = document.querySelector("#save");
const taps = new Map();
const workletContexts = new Set();
const originalConnect = AudioNode.prototype.connect;
const originalDisconnect = AudioNode.prototype.disconnect;

// Group only connections to the final destination through a unity-gain summing node.
// Redirect matching disconnects as well, so clip recycling preserves graph lifetime.
AudioNode.prototype.connect = function (target, ...args) {
    if (target === this.context.destination) {
        if (this instanceof AudioWorkletNode) workletContexts.add(this.context);
        if (!taps.has(this.context)) {
            const tap = this.context.createGain();
            originalConnect.call(tap, target);
            taps.set(this.context, tap);
        }
        originalConnect.call(this, taps.get(this.context), ...args);
        return target;
    }
    return originalConnect.call(this, target, ...args);
};
AudioNode.prototype.disconnect = function (...args) {
    if (args[0] === this.context.destination && taps.has(this.context))
        args[0] = taps.get(this.context);
    return originalDisconnect.apply(this, args);
};

function wavHeader(bytes, rate) {
    const header = new ArrayBuffer(44);
    const view = new DataView(header);
    function tag(offset, letters) {
        for (let i = 0; i < letters.length; i++) view.setUint8(offset + i, letters.charCodeAt(i));
    }
    tag(0, "RIFF"); view.setUint32(4, bytes + 36, true); tag(8, "WAVE");
    tag(12, "fmt "); view.setUint32(16, 16, true);
    view.setUint16(20, 3, true); view.setUint16(22, 2, true);
    view.setUint32(24, rate, true); view.setUint32(28, rate * 8, true);
    view.setUint16(32, 8, true); view.setUint16(34, 32, true);
    tag(36, "data"); view.setUint32(40, bytes, true);
    return header;
}

const logToConsole = console.log.bind(console);
console.log = (...args) => {
    logToConsole(...args);
    if (String(args[0]).startsWith("PROBE "))
        document.querySelector("#log").append(document.createTextNode(args[0] + "\n"));
};

// Measure producer stalls using port traffic from this test page's PCM transport.
const postMessageToPort = MessagePort.prototype.postMessage;
MessagePort.prototype.postMessage = function (data, ...args) {
    const active = window.probeObservations;
    if (active && data?.type === "block" && data.pcm instanceof Float32Array) {
        const now = performance.now();
        if (active.lastBlockTime !== undefined && now - active.lastBlockTime > 100)
            active.producerGaps.push({time: now, interval: now - active.lastBlockTime});
        active.lastBlockTime = now;
    }
    return postMessageToPort.call(this, data, ...args);
};

async function main() {
    const player = await createUnityInstance(document.querySelector("#canvas"), {
        streamingAssetsUrl: "StreamingAssets",
        dataUrl: "Build/Web.data", frameworkUrl: "Build/Web.framework.js",
        codeUrl: "Build/Web.wasm", productName: "Notamorph Audio Probe",
        companyName: "Notamorph", productVersion: "0.1.0"
    });
    arm.disabled = false;
    statusText.textContent = "Ready";
    let recorder, context, parts, pcmMode;
    const recorders = new Map();
    async function prepare(ctx) {
        if (recorders.has(ctx)) return recorders.get(ctx);
        await ctx.resume();
        await ctx.audioWorklet.addModule("recorder.js");
        const node = new AudioWorkletNode(ctx, "stereo-recorder", {
            numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: "explicit"
        });
        taps.get(ctx).connect(node);
        originalConnect.call(node, ctx.destination); // Silent output keeps the recorder clocked across gaps.
        recorders.set(ctx, node);
        return node;
    }
    arm.onclick = async () => {
        arm.disabled = true;
        try {
            pcmMode = document.querySelector("#transport").value === "pcm";
            player.SendMessage("AudioProbe", "SetRate", document.querySelector("#rate").value);
            // Prime both routes for a one-clip reference and the candidate transport.
            const log = document.querySelector("#log");
            const logOffset = log.textContent.length;
            player.SendMessage("AudioProbe", "StartProbe", "single");
            if (pcmMode) player.SendMessage("AudioProbe", "StartProbe", "pcm-single");
            const deadline = performance.now() + 8000;
            while ((!taps.size || pcmMode && !workletContexts.size) && performance.now() < deadline)
                await new Promise(resolve => setTimeout(resolve, 20));
            context = pcmMode ? [...workletContexts][0] : [...taps.keys()][0];
            if (!context) throw Error("No destination connection for selected transport");
            recorder = await prepare(context);
            // A new browser may take several frames to start Unity. Keep its
            // priming signal out of the independent calibration recording.
            const finished = (pcmMode ? "PROBE worklet " : "PROBE ") + "Finished frame=2048 ";
            while (!log.textContent.slice(logOffset).includes(finished)) {
                if (performance.now() >= deadline) throw Error("Priming signal did not finish");
                await new Promise(resolve => setTimeout(resolve, 20));
            }
            record.disabled = false;
            document.querySelector("#transport").disabled = true;
            document.querySelector("#rate").disabled = true;
            statusText.textContent = "Armed at " + context.sampleRate + " Hz";
        } catch (error) {
            arm.disabled = false;
            statusText.textContent = String(error);
        }
    };
    record.onclick = async () => {
        record.disabled = true;
        save.hidden = true;
        const mode = document.querySelector("#mode").value;
        // A fresh WebDriver session may still be compiling/loading its first frames.
        // Exercise this same player before timing steady foreground playback.
        if (mode === "run" && !document.querySelector("#log").textContent.includes("Finished frame=" + Number(document.querySelector("#rate").value) * 8)) {
            statusText.textContent = "Warming the player before the foreground trial";
            const log = document.querySelector("#log");
            const start = log.textContent.length;
            player.SendMessage("AudioProbe", "StartProbe", pcmMode ? "pcm-short" : "short");
            const deadline = performance.now() + 25000;
            while (!log.textContent.slice(start).includes("Finished frame=") && performance.now() < deadline)
                await new Promise(resolve => setTimeout(resolve, 50));
            if (!log.textContent.slice(start).includes("Finished frame=")) {
                statusText.textContent = "Warmup did not complete in the foreground";
                record.disabled = false;
                return;
            }
        }
        const route = () => [...taps.keys()].find(ctx => workletContexts.has(ctx) === (pcmMode && mode !== "baseline"));
        context = route();
        if (!context && mode === "baseline") {
            player.SendMessage("AudioProbe", "StartProbe", "single");
            const deadline = performance.now() + 4000;
            while (!route() && performance.now() < deadline)
                await new Promise(resolve => setTimeout(resolve, 20));
            context = route();
            // Allow the warmup impulse to finish before capturing the baseline.
            await new Promise(resolve => setTimeout(resolve, 350));
        }
        if (!context) {
            statusText.textContent = "Missing capture route: reload and arm again";
            record.disabled = false;
            return;
        }
        recorder = await prepare(context);
        const gainTest = mode === "gain30" || mode === "gain60";
        const interrupt = ["pause", "stall", "hide"].includes(mode);
        const seconds = mode === "run" ? 604 : gainTest || interrupt ? 13 : mode === "single" || mode === "control" ? 2 : 10;
        const observations = {mode, captureRate: context.sampleRate, actions: [], visibility: [], memory: [], producerGaps: []};
        let sampleTimer;
        if (mode === "run") {
            function sampleMemory() {
                let unity;
                try { unity = player.GetMetricsInfo?.(); } catch { /* Browser/build dependent. */ }
                observations.memory.push({time: performance.now(), jsUsed: performance.memory?.usedJSHeapSize, unity});
            }
            sampleMemory();
            sampleTimer = setInterval(sampleMemory, 60000);
        }
        window.probeObservations = observations;
        const visibility = () => {
            observations.visibility.push({time: performance.now(), state: document.visibilityState});
            if (mode === "run" && document.hidden) {
                observations.invalid = "Foreground run interrupted by a hidden tab";
            }
        };
        document.addEventListener("visibilitychange", visibility);
        visibility();
        // Stream long captures into origin-private storage so recorded audio does not
        // appear as increasing browser heap usage during the stability measurement.
        let diskFile, writer, failed;
        let writes = Promise.resolve();
        let queuedBytes = 0, bytes = 0;
        if (mode === "run") {
            try {
                const directory = await navigator.storage.getDirectory();
                diskFile = await directory.getFileHandle("notamorph-run.wav", {create: true});
                writer = await diskFile.createWritable();
                await writer.write(wavHeader(seconds * context.sampleRate * 8, context.sampleRate));
            } catch (error) {
                statusText.textContent = "Capture storage: " + error;
                record.disabled = false;
                return;
            }
        }
        if (save.href) URL.revokeObjectURL(save.href);
        save.hidden = true;
        parts = [];
        statusText.textContent = "Recording " + mode;
        let notifyArmed;
        const captureStarted = new Promise(resolve => { notifyArmed = resolve; });
        recorder.port.onmessage = async ({data}) => {
            if (data && data.firstFrame !== undefined) {
                observations.firstFrame = data.firstFrame;
                notifyArmed();
                return;
            }
            if (data !== "done") {
                bytes += data.byteLength;
                if (!writer) { parts.push(data); return; }
                if (failed) return;
                queuedBytes += data.byteLength;
                if (queuedBytes > 16 * 1024 * 1024) {
                    failed = Error("Capture storage cannot keep up");
                    return;
                }
                writes = writes.then(() => writer.write(data)).then(() => {
                    queuedBytes -= data.byteLength;
                }).catch(error => { failed = error; });
                return;
            }
            clearInterval(sampleTimer);
            document.removeEventListener("visibilitychange", visibility);
            let wav;
            try {
                await writes;
                if (failed) throw failed;
                if (writer) {
                    await writer.close();
                    wav = await diskFile.getFile();
                } else {
                    wav = new Blob([wavHeader(bytes, context.sampleRate), ...parts], {type: "audio/wav"});
                }
            } catch (error) {
                if (writer) await writer.abort().catch(() => {});
                statusText.textContent = String(error);
                record.disabled = false;
                return;
            }
            save.href = URL.createObjectURL(wav);
            save.download = mode + ".wav";
            save.hidden = false;
            record.disabled = false;
            statusText.textContent = "Captured " + bytes / 8 + " stereo frames";
            parts = [];
        };
        recorder.port.postMessage(seconds * context.sampleRate);
        await captureStarted;
        if (mode === "control") {
            const source = context.createBufferSource();
            const buffer = context.createBuffer(2, 2048, context.sampleRate);
            buffer.getChannelData(0).fill(0.65, 32, 40);
            buffer.getChannelData(1).fill(-0.48, 64, 72);
            source.buffer = buffer;
            source.connect(context.destination);
            source.onended = () => source.disconnect();
            source.start(context.currentTime + 0.12);
        } else {
            const sourceMode = gainTest ? "run" : interrupt ? "short" : mode;
            player.SendMessage("AudioProbe", "SetFps", mode === "gain30" ? "30" : "60");
            player.SendMessage("AudioProbe", "StartProbe", pcmMode && mode !== "baseline" ? "pcm-" + sourceMode : sourceMode);
            function command(method) {
                const stamp = context.getOutputTimestamp?.();
                observations.actions.push({method, time: performance.now(), contextTime: context.currentTime,
                    epochTime: performance.timeOrigin + performance.now(),
                    outputTime: stamp?.contextTime, outputPerformanceTime: stamp?.performanceTime});
                player.SendMessage("AudioProbe", method);
                if (method === "ToggleGain") {
                    const line = document.querySelector("#log").textContent.trim().split("\n").at(-1);
                    const match = line.match(/firstFrame=(\d+)/);
                    if (match) observations.actions.at(-1).firstAffectedFrame = Number(match[1]);
                }
            }
            if (gainTest) {
                for (let i = 0; i < 20; i++)
                    setTimeout(() => command("ToggleGain"), 1200 + 500 * i);
                setTimeout(() => command("StopProbe"), 12000);
            } else if (mode === "pause") {
                setTimeout(() => command("PauseProbe"), 2400);
                setTimeout(() => command("ResumeProbe"), 3250);
            } else if (mode === "stall") {
                setTimeout(() => command("Stall"), 2400);
            }
        }
    };
}
main().catch(error => { statusText.textContent = String(error); });
