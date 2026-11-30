# Change music during play

Give a score a named input when you want a sound to follow the game. This score opens a filter as danger rises. When the smoothed input crosses 0.7, hi-hats enter on the next eligible hit.

```text
let danger = param("danger", 0).smooth(0.5)
drone: note("d2").s("sawtooth").lpf(danger.range(100,650)).gain(0.15)
chase: s("hh*16").when(danger.gt(0.7)).gain(0.15)
```

Call `music.SetParameter("danger", value)` on your `NotamorphPlayer`. An input can be set before playback. During playback, gain and filter changes also affect notes already sounding. Here, `smooth(0.5)` takes half a second of music to reach a new target. Pausing freezes the ramp. [Complete adaptive score](../examples/suspense/adaptive-the-unseen.nota)

## Switch scores on a beat

```csharp
using Notamorph.Dsp;

// music is the playing NotamorphPlayer. replacement is the new score text.
int changeFrame = music.Evaluate(replacement, ApplyMode.NextBeat);
```

Use `NextBeat` for a beat-aligned entrance or `NextCycle` to let the current cycle finish. `NextBar` uses the same whole-cycle grid. `Immediate` takes effect at the first audio frame still available to change. These methods return the scheduled frame. The old notes release and their echoes continue under the new score. If an edit fails to compile, playback and any previously scheduled edit continue.

## Mix tracks and change tempo

`Mute("drone")`, `Unmute("drone")`, `Solo("chase")` and `ClearSolo()` act on named tracks. Use `SetTrackGain("drone", 0.5)` for half amplitude and `SetMasterGain` for the whole mix. Track faders survive a score edit when the track keeps its name.

Call `SetBpm(96)` to change tempo without jumping to another point in the score. A cycle has four beats. Use `CurrentCycle`, `CurrentBpm` and `AudibleFrame` to follow playback from your game. `RenderFrame` includes audio already prepared for the output device. On Web the queue can hold up to 200 ms of music, so a control change can take a moment to reach the speakers.

## Pause, resume and stop

`Pause()` lets queued audio finish and returns its ending frame. `Resume()` continues the notes and effects from that point. On Web, hiding the tab also drains the queue. Returning to the tab resumes playback unless you explicitly paused it. `Stop()` discards playback state and resets the position.
