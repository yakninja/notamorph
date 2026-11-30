# Score function reference

`FunctionRegistry.Signatures` lists accepted call names, receiver types and arities. Score evaluation starts at 30 cycles per minute. One cycle defaults to four quarter notes. Chains apply from left to right.

| Functions | Event behavior |
|---|---|
| `setcpm(x)`, `setcps(x)`, `setbpm(x)` | Top-level positive tempo in cycles/minute, cycles/second or beats/minute. The last setting supplies the composition tempo. `setbpm` is a Notamorph extension. |
| `note(x)`, `s(x)`, `sound(x)` | Construct pitched or sound events. The method forms replace the corresponding selector. Notes accept pitch names or MIDI 0–127. Sound strings support an optional sample index. |
| `silence`, `silence()`, `stack(...)`, `cat(...)`, `fastcat(...)` | Rest, overlay voices, select successive patterns across cycles, or sequence equally within a cycle. |
| `fast(x)`, `slow(x)` | Scale pattern or signal time by a positive factor. |
| `every(n, p => p.method(...))` | Apply the transformation on cycle indices divisible by the positive integer n, including cycle zero. |
| `mask(x)`, `when(x)` | Gate each original onset by a boolean, a numeric value, a numeric pattern or a signal. Zero is false. A later query of a held note uses the decision at its onset. With a game parameter, the renderer decides when it reaches the candidate onset. |
| `sine`, `rand`, `range(lo,hi)` | One-cycle sine in [0,1], seeded random value at a musical position, and linear signal mapping. Event controls sample signals at the original onset. |
| `param(name,default)`, `smooth(seconds)` | Read a named game input. A changed target starts a linear ramp from the current value over the given duration of rendered audio. Repeating the same target preserves the existing ramp. Zero seconds applies immediately. |
| `clamp(lo,hi)`, `gt(x)`, `lt(x)`, `eq(x)` | Clamp or compare signal values. Comparisons return 0 or 1. Greater-than and less-than are strict. |
| `gain`, `pan`, `freq` | Linear nonnegative gain (default 1), stereo pan (0 left to 1 right), and frequency in Hz. |
| `attack`, `decay`, `sustain`, `release` | Envelope times in seconds and a sustain level. |
| `lpf`, `hpf`, `lpq` | Filter cutoff in Hz and low-pass resonance. |
| `delay`, `delaytime`, `delayfeedback`, `room` | Per-track stereo delay wet level (0–1), time (one frame to 4 seconds, default 0.25), feedback (0–0.95), and post-delay room send (0–1). Wet, feedback and room default to zero. |
| `orbit(x)` | Select the shared stereo reverb bus, an integer from 0 to 3. Default 0. |
| `n(pattern)`, `.n(x)` | Select a zero-based sample index, or a scale degree before calling `scale`. Negative degrees wrap into the preceding octave. Indexed sample triggers require a nonnegative integer. |
| `scale(name)`, `transpose(x)` | Convert degrees to MIDI pitches, then shift by integer semitones. Tonic defaults to C4. For example, `n("0 2 4").scale("d3:dorian")` plays D3, F3 and A3. Modes include major, minor, harmonic minor, phrygian, phrygian dominant, dorian, locrian, chromatic, major pentatonic and minor pentatonic. `transpose` is a Notamorph extension. |
| `early(x)`, `late(x)`, `rev()` | Shift onsets and ends by x cycles or mirror events within each cycle. Fractional shifts can cross zero. Reversal clips multi-cycle events at cycle boundaries. |
| `euclid(pulses,steps[,rotation])` | Distribute 0–steps pulses in 1–4,096 steps. A positive rotation shifts the sequence to the right. Each active slot plays the receiver. |
| `struct(pattern)` | Take onsets and lengths from enabled rhythm slots. Each slot plays the receiver values present at its onset. Accepts numeric slots and the mini-notation tokens `t` and `f`. |
| `degrade()`, `degradeBy(p)` | Drop events with probability p in [0,1], default 0.5. The score position, seed and location of the call determine the decision. |
| `add(x)`, `sub(x)`, `mul(x)`, `div(x)` | Apply arithmetic to indices, MIDI pitches or signal values. A numeric pattern can supply event operands. MIDI results must be integral and in [0,127]. Division by zero produces a diagnostic. |
| `cosine`, `triangle`, `square`, `saw` | One-cycle signals in [0,1]. Cosine and square start at 1. Triangle and the ascending saw start at 0. Square has a 50% duty cycle. |
| `velocity(x)`, `legato(x)` | Multiply amplitude by velocity (0–1, default 1) and gate duration by legato (0–1,024, default 1). Release is measured from the resulting gate end. |
| `bpf(hz)`, `hpq(q)`, `bpq(q)` | Band-pass cutoff and high-pass/band-pass Q. All three filters default to bypass. Active cutoffs clamp to 1 Hz–49% of the render rate. Q defaults to 0.707 and clamps to 0.1–20. |
| `lpenv(x)`, `lpa`, `lpd`, `lps`, `lpr` | Low-pass envelope depth in octaves (−12 to 12, default 0). Attack, decay and release default to 0.01, 0.1 and 0.1 seconds. Sustain defaults to 0 and clamps to [0,1]. With depth alone the base cutoff is 1,000 Hz. |
| `roomsize(x)`, `distort(x)`, `phaser(x)` | Orbit reverb size (0–1, default 0.5). Onsets with an explicit size update their shared orbit. Per-voice distortion and swept four-stage phaser amounts range from 0 to 1 and default to 0. |
| `bank(name)`, `begin(x)`, `end(x)`, `speed(x)`, `loop(x)` | Select a named bank and sample region. Built-in `Techno909` and `Uzu` each offer `bd`, `cp`, `hh` and `oh` at index zero. Fractions default to [0,1], clamp to the file and must satisfy begin < end. Start rounds down and exclusive end rounds up to sample frames. Rate defaults to 1. Negative speeds start on the last selected frame, zero holds the first frame. Loop defaults to false and wraps interpolation across the region boundary. |
| `_pianoroll()` | Set `ShowInPianoRoll` on the selected events. Synthesis ignores this display flag. |

Numeric event controls accept numbers, numeric mini-patterns or signals. Gain is available as `Controls.Gain`. Other explicit numeric controls and sample indices are available in `Controls.Parameters`. Assigning the same control again replaces its value on the intersecting fragment. Unspecified renderer parameters are absent from the event. The [DSP renderer](dsp.md) documents audible controls, their defaults and their ranges.

Parameter-derived gain, pan and filter cutoff follow the signal on active voices through release. A parameter-derived gate tests each onset once. The playback instance owns the game inputs and smoothing state. These adaptive controls are Notamorph extensions. Calling a function outside the implemented registry produces a source diagnostic.
