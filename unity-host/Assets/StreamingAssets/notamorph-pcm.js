// The output thread owns the read cursor. Each transferable block contains only C# PCM.
class NotamorphPcm extends AudioWorkletProcessor {
    constructor(options) {
        super();
        this.capacity = options.processorOptions.capacity;
        this.blocks = new Array(16);
        this.reset(0);
        this.port.onmessage = ({data}) => {
            if (data.type === "reset") {
                this.reset(data.epoch);
            } else if (data.epoch === this.epoch) {
                if (data.type === "block") {
                    const pcm = data.pcm;
                    if (!pcm.length || pcm.length % 2 || this.count === this.blocks.length ||
                        this.queued + pcm.length / 2 > this.capacity) {
                        this.failed = true;
                        this.port.postMessage({epoch: this.epoch, error: "PCM queue overflow"});
                        return;
                    }
                    this.blocks[(this.head + this.count) % this.blocks.length] = pcm;
                    this.count++;
                    this.queued += pcm.length / 2;
                } else if (data.type === "drain") {
                    this.draining = true;
                } else if (data.type === "play") {
                    // Visibility and transport can request play on the same boundary.
                    // Keep consuming a partially played buffer when already running.
                    this.draining = false;
                }
            }
        };
    }

    reset(epoch) {
        this.blocks.fill(null);
        this.epoch = epoch;
        this.head = this.count = this.offset = this.queued = this.consumed = 0;
        this.lastReport = this.underruns = 0;
        this.playing = this.draining = this.drained = this.failed = false;
    }

    process(_, outputs) {
        const [left, right] = outputs[0];
        if (this.failed) return true;
        if (!this.playing && (this.queued >= this.capacity / 2 || this.draining && this.queued))
            this.playing = true;
        if (this.playing) {
            let frame = 0;
            while (frame < left.length && this.count) {
                const pcm = this.blocks[this.head];
                const n = Math.min(left.length - frame, (pcm.length - this.offset) / 2);
                for (let i = 0; i < n; i++) {
                    left[frame] = pcm[this.offset++];
                    right[frame++] = pcm[this.offset++];
                }
                this.queued -= n;
                this.consumed += n;
                if (this.offset === pcm.length) {
                    this.blocks[this.head] = null;
                    this.head = (this.head + 1) % this.blocks.length;
                    this.count--;
                    this.offset = 0;
                }
            }
            if (frame < left.length && !this.draining) {
                this.underruns++;
                this.playing = false;
            }
        }
        const drained = this.draining && this.queued === 0;
        if (drained) this.playing = false;
        if (drained !== this.drained || this.consumed - this.lastReport >= 512 ||
            this.underruns !== this.reportedUnderruns) {
            this.lastReport = this.consumed;
            this.reportedUnderruns = this.underruns;
            this.drained = drained;
            this.port.postMessage({epoch: this.epoch, consumed: this.consumed,
                underruns: this.underruns, drained});
        }
        return true;
    }
}
registerProcessor("notamorph-pcm", NotamorphPcm);
