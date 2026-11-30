mergeInto(LibraryManager.library,{
    Bench_DisplayRate__deps: ['$MainLoop', 'emscripten_set_main_loop_timing'],
    Bench_DisplayRate: function(fps) {
        // WebKit can throttle timer-driven animation. Pace the game's own rAF callbacks
        // against the display clock while leaving Web Audio and other page work alone.
        var period = 1000 / fps;
        var next = performance.now();
        MainLoop.requestAnimationFrame = function(callback) {
            function tick(now) {
                if (now + 1 < next) {
                    requestAnimationFrame(tick);
                    return;
                }
                next += period;
                if (next <= now) next = now + period;
                callback(now);
            }
            requestAnimationFrame(tick);
        };
        return _emscripten_set_main_loop_timing(1, 1);
    },
    Bench_Frame: function(ms,rendered,bytes) { if (window.releaseFrame) window.releaseFrame(ms,rendered,bytes); },
    Bench_Memory: function(objects,managed,unityBytes,voices) { window.releaseMemory({objects,managed,unityBytes,voices}); },
    Bench_Block: function(ms,bytes) { window.releaseBlock(ms,bytes); },
    Bench_AllocationControl: function(bytes) { window.releaseAllocationControl = bytes; }
});
