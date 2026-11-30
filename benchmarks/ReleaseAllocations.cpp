// Test-host-only observation of the Unity IL2CPP collector's cumulative allocation count.
// The Web player runs game code on one thread. Sample around synchronous calls before
// returning to Unity or JS. A known allocation verifies the counter in each build.
#include <stddef.h>
#include <emscripten/emscripten.h>
extern "C" size_t GC_get_total_bytes(void);
extern "C" double Bench_AllocatedBytes(void) {
    return static_cast<double>(GC_get_total_bytes());
}

// Drive Unity's existing Web main loop at a known cadence on high-refresh displays.
extern "C" int Bench_FrameRate(int fps) {
    return emscripten_set_main_loop_timing(EM_TIMING_SETTIMEOUT, (1000 + fps / 2) / fps);
}
