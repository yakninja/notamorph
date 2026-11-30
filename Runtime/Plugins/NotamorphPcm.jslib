mergeInto(LibraryManager.library, {
    $NotaPcm: {
        ctx: null, node: null, epoch: 0, ready: 0, consumed: 0, sent: 0, underruns: 0,
        drained: false, explicitDrain: false, capacity: 0, installed: false,
        failure: function(error) {
            NotaPcm.ready = -1;
            console.error("Notamorph PCM output:", error);
        },
        visibility: function() {
            var s = NotaPcm;
            if (s.node) s.node.port.postMessage({type: document.hidden || s.explicitDrain ? "drain" : "play", epoch: s.epoch});
        },
        resume: function() {
            var ctx = NotaPcm.ctx;
            if (ctx && ctx.state !== "running" && ctx.state !== "closed")
                ctx.resume().catch(function(error) { console.warn("PCM unlock:", error); });
        }
    },

    Nota_Open__deps: ["$NotaPcm"],
    Nota_Open: function(urlPtr, rate, capacity) {
        var url = UTF8ToString(urlPtr);
        var s = NotaPcm;
        s.epoch++;
        if (s.ctx) {
            if (s.node) s.node.disconnect();
            s.ctx.close().catch(function() {});
        }
        s.node = null;
        s.ctx = null;
        s.explicitDrain = false;
        s.ready = s.consumed = s.sent = s.underruns = 0;
        s.drained = false;
        s.capacity = capacity;
        if (!s.installed) {
            s.installed = true;
            document.addEventListener("visibilitychange", s.visibility);
            document.addEventListener("pointerdown", s.resume);
            document.addEventListener("keydown", s.resume);
        }
        try {
            var ctx = new AudioContext({sampleRate: rate, latencyHint: "interactive"});
            s.ctx = ctx;
            s.resume();
            ctx.audioWorklet.addModule(url).then(function() {
                if (s.ctx !== ctx) return;
                if (ctx.sampleRate !== rate) throw Error("Requested PCM sample rate unavailable");
                var node = new AudioWorkletNode(ctx, "notamorph-pcm", {
                    numberOfInputs: 0, numberOfOutputs: 1, outputChannelCount: [2],
                    processorOptions: {capacity: capacity}
                });
                node.port.onmessage = function(event) {
                    var data = event.data;
                    if (s.node !== node || data.epoch !== s.epoch) return;
                    if (data.error) { s.failure(data.error); return; }
                    s.consumed = data.consumed;
                    s.underruns = data.underruns;
                    s.drained = data.drained;
                };
                node.onprocessorerror = function() {
                    if (s.node === node) s.failure("AudioWorklet processor error");
                };
                s.node = node;
                node.connect(ctx.destination);
                node.port.postMessage({type: "reset", epoch: s.epoch});
                s.ready = 1;
            }).catch(function(error) { if (s.ctx === ctx) s.failure(error); });
        } catch (error) { s.failure(error); }
    },
    Nota_Reset__deps: ["$NotaPcm"],
    Nota_Reset: function() {
        var s = NotaPcm;
        s.epoch++;
        s.explicitDrain = false;
        s.consumed = s.sent = s.underruns = 0;
        s.drained = false;
        if (s.node) s.node.port.postMessage({type: "reset", epoch: s.epoch});
    },
    Nota_State__deps: ["$NotaPcm"],
    Nota_State: function() {
        var s = NotaPcm;
        return s.ready === 1 && s.ctx.state !== "running" ? 0 : s.ready;
    },
    Nota_Push__deps: ["$NotaPcm"],
    Nota_Push: function(ptr, frames) {
        var s = NotaPcm;
        if (s.ready !== 1 || s.sent - s.consumed + frames > s.capacity) return 0;
        var start = ptr >>> 2;
        var pcm = HEAPF32.slice(start, start + 2 * frames);
        s.node.port.postMessage({type: "block", epoch: s.epoch, pcm: pcm}, [pcm.buffer]);
        s.sent += frames;
        return 1;
    },
    Nota_Drain__deps: ["$NotaPcm"],
    Nota_Drain: function(drain) {
        var s = NotaPcm;
        s.explicitDrain = !!drain;
        s.visibility();
        s.drained = false;
    },
    Nota_Consumed__deps: ["$NotaPcm"],
    Nota_Consumed: function() { return NotaPcm.consumed; },
    Nota_Underruns__deps: ["$NotaPcm"],
    Nota_Underruns: function() { return NotaPcm.underruns; },
    Nota_Drained__deps: ["$NotaPcm"],
    Nota_Drained: function() { return NotaPcm.drained ? 1 : 0; },
    Nota_Hidden: function() { return document.hidden ? 1 : 0; },
    Nota_Close__deps: ["$NotaPcm"],
    Nota_Close: function() {
        var s = NotaPcm;
        if (s.node) s.node.disconnect();
        if (s.ctx) s.ctx.close().catch(function() {});
        s.node = s.ctx = null;
        s.ready = 0;
        if (s.installed) {
            document.removeEventListener("visibilitychange", s.visibility);
            document.removeEventListener("pointerdown", s.resume);
            document.removeEventListener("keydown", s.resume);
            s.installed = false;
        }
    }
});
