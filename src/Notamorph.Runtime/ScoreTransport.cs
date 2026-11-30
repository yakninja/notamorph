using System;
using Notamorph.Core;
using Notamorph.Dsp;

namespace Notamorph.Runtime;

public enum PlaybackState { Playing, Pausing, Paused, Draining, Finished, Stopped }

/// <summary>The backend supplies its consumed cursor. Rendering and controls share one owner.</summary>
public sealed class ScoreTransport
{
    private ScoreRenderer? renderer;
    private bool explicitPause, hidden;
    public int AudibleFrame { get; private set; }
    public int RenderFrame => renderer?.Position ?? 0;
    public int TotalFrames => renderer?.TotalFrames ?? 0;
    public MusicalTime CurrentCycle => renderer?.CycleAt(AudibleFrame) ?? 0;
    public MusicalTime RenderCycle => renderer?.RenderCycle ?? 0;
    public double CurrentBpm => renderer?.BpmAt(AudibleFrame) ?? 0;
    public ScoreRenderer Renderer => renderer ?? throw new InvalidOperationException("Playback has stopped.");
    public PlaybackState State
    {
        get
        {
            if (renderer == null) return PlaybackState.Stopped;
            if (RenderFrame == TotalFrames) return AudibleFrame == TotalFrames ? PlaybackState.Finished : PlaybackState.Draining;
            if (explicitPause || hidden) return AudibleFrame == RenderFrame ? PlaybackState.Paused : PlaybackState.Pausing;
            return PlaybackState.Playing;
        }
    }

    public ScoreTransport(ScoreRenderer renderer) => this.renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
    public int Pause() { explicitPause = true; return RenderFrame; }
    public void Resume() => explicitPause = false;
    public void Stop() { renderer = null; AudibleFrame = 0; explicitPause = hidden = false; }

    public void ObserveOutput(int consumed, bool pageHidden)
    {
        if (consumed < AudibleFrame || consumed > RenderFrame) throw new ArgumentOutOfRangeException(nameof(consumed));
        AudibleFrame = consumed;
        hidden = pageHidden;
    }

    public int Render(Span<float> destination)
    {
        if (State == PlaybackState.Playing) return Renderer.Render(destination);
        destination.Clear();
        return 0;
    }
}
