// Test instrumentation only. Capture the page's destination mix before device latency.
class StereoRecorder extends AudioWorkletProcessor {
    constructor() {
        super();
        this.remaining = 0;
        this.port.onmessage = ({data}) => {
            this.remaining = data;
            this.starting = true;
            this.offset = 0;
            this.buffer = new Float32Array(8192);
        };
    }

    process(inputs, outputs) {
        if (!this.remaining) return true;
        if (this.starting) {
            this.starting = false;
            this.port.postMessage({firstFrame: currentFrame});
        }
        const channels = inputs[0];
        const count = Math.min(outputs[0][0].length, this.remaining);
        for (let frame = 0; frame < count; frame++) {
            this.buffer[this.offset++] = channels[0]?.[frame] ?? 0;
            this.buffer[this.offset++] = channels[1]?.[frame] ?? 0;
            if (this.offset === this.buffer.length) {
                this.port.postMessage(this.buffer, [this.buffer.buffer]);
                this.buffer = new Float32Array(8192);
                this.offset = 0;
            }
        }
        this.remaining -= count;
        if (!this.remaining) {
            if (this.offset) this.port.postMessage(this.buffer.slice(0, this.offset));
            this.port.postMessage("done");
        }
        return true;
    }
}
registerProcessor("stereo-recorder", StereoRecorder);
