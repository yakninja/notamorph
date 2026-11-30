// Demo telemetry only. All musical controls and audio rendering run in the packaged C# player.
mergeInto(LibraryManager.library, {
    Demo_State: function(state, audible, rendered, cycle, renderCycle, bpm, underruns) {
        if (window.notamorphState) window.notamorphState(UTF8ToString(state), audible, rendered, cycle, renderCycle, bpm, underruns);
    },
    Demo_Result: function(command, frame, error) {
        if (window.notamorphResult) window.notamorphResult(UTF8ToString(command), frame, UTF8ToString(error));
    }
});
