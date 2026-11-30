// Install before the first click so allocation and timing cover the producer's entire run.
(() => {
    const measurement = window.measure = {
        state: null, last: null, errors: [], visibility: [document.visibilityState], memory: null,
        maxQueue: 0, misses: 0, intervals: 0, fps: 60, lastTick: 0,
        blockBytes: 0, copyBytes: 0, updateBytes: 0
    };

    // Bounded storage regardless of test duration. Each bin spans 0.05 ms.
    function histogram() { return {bins: new Uint32Array(2002), n: 0, max: 0}; }
    function record(h, ms) {
        h.bins[Math.min(h.bins.length - 1, Math.ceil(ms * 20))]++;
        h.n++;
        h.max = Math.max(h.max, ms);
    }
    function stats(h) {
        const limit = Math.ceil(h.n * 0.95);
        let sum = 0;
        for (let i = 0; i < h.bins.length; i++) {
            sum += h.bins[i];
            if (sum >= limit) return {n: h.n, p95: i / 20, max: h.max};
        }
    }
    for (const key of ["frame", "renderFrame", "block", "copy", "send"]) measurement[key] = histogram();

    window.releaseFrame = (ms, frames, bytes = 0) => {
        measurement.updateBytes += bytes;
        record(measurement.frame, ms);
        if (frames > 0) record(measurement.renderFrame, ms);
        const now = performance.now();
        if (measurement.lastTick) {
            measurement.intervals++;
            if (now - measurement.lastTick > 1500 / measurement.fps) measurement.misses++;
        }
        measurement.lastTick = now;
    };
    window.resetBlocks = () => {
        measurement.block = histogram();
        measurement.blockBytes = 0;
    };
    window.releaseBlock = (ms, bytes) => {
        record(measurement.block, ms);
        measurement.blockBytes += bytes;
    };
    window.releaseMemory = memory => { measurement.memory = memory; };

    const slice = Float32Array.prototype.slice;
    Float32Array.prototype.slice = function(start, end) {
        if (end - start !== 4096) return slice.apply(this, arguments);
        const t = performance.now();
        const result = slice.apply(this, arguments);
        record(measurement.copy, performance.now() - t);
        measurement.copyBytes += result.byteLength;
        return result;
    };
    const post = MessagePort.prototype.postMessage;
    MessagePort.prototype.postMessage = function(message) {
        if (message?.type !== "block" || !(message.pcm instanceof Float32Array)) return post.apply(this, arguments);
        const t = performance.now();
        const result = post.apply(this, arguments);
        record(measurement.send, performance.now() - t);
        return result;
    };
    addEventListener("score-state", ({detail}) => {
        measurement.state = detail;
        measurement.maxQueue = Math.max(measurement.maxQueue, detail.rendered - detail.audible);
    });
    addEventListener("score-command", ({detail}) => {
        measurement.last = detail;
        if (detail.error) measurement.errors.push(detail);
    });
    document.addEventListener("visibilitychange", () => measurement.visibility.push(document.visibilityState));

    window.readRelease = () => ({
        state: measurement.state, errors: measurement.errors, visibility: measurement.visibility,
        memory: measurement.memory, queue: measurement.maxQueue, missedIntervals: measurement.misses,
        intervals: measurement.intervals, frame: stats(measurement.frame), renderFrame: stats(measurement.renderFrame),
        block: stats(measurement.block), updateBytes: measurement.updateBytes, blockBytes: measurement.blockBytes,
        allocationControl: window.releaseAllocationControl, copy: stats(measurement.copy), copyBytes: measurement.copyBytes,
        send: stats(measurement.send), metrics: unity.GetMetricsInfo?.() ?? {}
    });
})();
