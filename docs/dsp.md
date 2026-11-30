# Rendering a finite score

Compile the score and create a single-owner renderer before entering the playback loop. Initialization queries the requested interval, resolves pitch and controls, and allocates voices and filter state. The score query has the same event and traversal limits as a direct language query.

```csharp
var composition = Notamorph.Language.ScoreCompiler.Compile(source);
var renderer = new Notamorph.Dsp.ScoreRenderer(composition, sampleRate: 48000, frames: 384000);
var stereo = new float[2048 * 2];
int frames;
while ((frames = renderer.Render(stereo)) > 0)
    WriteStereoFrames(stereo, frames); // Send this many frames to your backend.
```

The first frame is time zero. Onsets and gate ends round up to the first sample at or after their exact musical time. Only events with an onset inside the requested interval trigger a voice. The gate uses the whole event duration. Release can overlap subsequent notes. Playback ends exactly at the requested frame count, including any part of a release inside that window. The final pull zero-fills unused space in the caller's buffer and returns the number of valid frames.

| Control | Playback |
|---|---|
| Sound | Sine (default), triangle, band-limited sawtooth and square, white noise and pink noise, plus the procedural instruments and preloaded WAV sounds below. Each voice starts with independent phase or seeded noise state. Pink noise uses octave-rate random rows with an additional white component. |
| Pitch | Note name or MIDI number in equal temperament, A4 = 440 Hz. Default A4. Explicit frequency overrides pitch and clamps to 0–49% of the sample rate. |
| Envelope | Linear attack, decay and release in seconds. Defaults are 0.005, 0, and 0.02. Kick, hi-hat and piano default to a 0.001-second attack. Sustain defaults to 1 and clamps to 0–1. Gate-off releases from the current envelope level. |
| Filters | Optional second-order low-pass, high-pass and band-pass filters in series, applied per voice. Cutoffs clamp to 1 Hz–49% of the sample rate. Q defaults to approximately 0.707 and clamps to 0.1–20. Static cutoff coefficients are set at onset. A parameter-bound cutoff updates coefficients during the note and its release. |
| Mixing | Linear gain, equal-power pan (0 left, 0.5 center, 1 right), track and master gains defaulting to 1. The master soft limiter is linear through 0.8 and approaches full scale above it. |
| Polyphony | Defaults to 64 pooled voices and 16 tracks. Both limits are configurable. When full, the oldest voice is replaced. Simultaneous events follow query order. Track overflow and unsupported sources or audio controls raise an error during preparation. |

`Mute(trackId, bool)`, `Solo(trackId)`, `Solo(null)`, `SetTrackGain` and `SetMasterGain` apply from the next pull. Muted voices advance normally. Call these methods on the renderer owner. A new renderer begins again from frame zero. The same score, duration, sample rate and seed produce identical samples across pull sizes on the same runtime.

For continuous playback and live edits, use the live player. [Live playback](live-playback.md)

## Playback in a Unity Web game

Install the packed UPM archive and add `Notamorph.Unity.WebScorePlayer` to an enabled GameObject. Call `Play(source, rate, frames, seed)` from a user gesture to unlock audio. `Stop()` ends playback. The component exposes `Status` and `Underruns`. The package stages the worklet into the build's StreamingAssets. The browser receives stereo Float32 blocks of up to 2,048 frames to an AudioWorklet. The queue holds up to 200 ms. Changing tabs drains queued audio and resumes generation on return.

## Sounds and effects in The Unseen

The heartbeat (`bd`) is a sine with a fast downward pitch sweep and a decaying body. The closed hi-hat (`hh`) differentiates seeded noise and applies a short decay. The piano combines a pitched fundamental with three upper partials, and its upper partials decay more quickly than its fundamental. The two sawtooth tracks use a polynomial correction around each phase wrap. The tension voice uses a triangle oscillator. All nine tracks use locally generated sound.

Each track sums its voices and feeds its own stereo delay. Wet level and feedback are independent, and time rounds to the nearest output frame. Effect settings follow the most recent onset on that track in score order. Track gain, solo and mute apply to the dry-plus-echo signal and its room send. Each of the four orbits can accumulate room sends from multiple tracks and returns one stereo reverb to the master. The room uses four damped delay lines mixed through an orthogonal feedback matrix. Once audio has entered the room, its tail decays independently of new sends. All delay and room memory is reserved during preparation.

| Track | Delay interval | Wet level | Feedback |
|---|---:|---:|---:|
| Tension | 0.42 s | 0.6 | 0.65 |
| Piano | 0.25 s | 0.5 | 0.6 |
| Metallic echo | 0.60 s | 0.7 | 0.75 |

## Drum banks

`s("bd cp hh oh").bank("Techno909")` plays the original swept kick, layered clap and two metallic hats. The engine synthesizes the one-shots once at 48 kHz and shares them across players. Use `.bank("Uzu")` for the same four instruments played from bundled recordings. Both kits work offline and use index zero. Their hats can overlap. Unqualified names such as `s("bd")` select the default instruments. A missing bank entry raises a diagnostic during playback preparation. [Recording credits](../THIRD-PARTY-NOTICES.md)

## Playing a local WAV

Use `s("tap")` in a score and pass `--sample tap=./tap.wav` to the render command. In Unity, preload bundled bytes before playback with `player.Samples["tap"] = WaveSample.Decode(bytes)`. The standalone `ScoreRenderer` constructor accepts the same dictionary. A supplied name overrides a procedural source of the same name. Decoding supports little-endian mono or stereo 8-, 16-, 24- and 32-bit integer PCM and IEEE Float32 RIFF WAV. Voices read the shared decoded sample at the selected playback speed, using linear interpolation for rate conversion, the score's envelope and filters, and per-channel pan gains. A non-looping voice emits silence outside its selected region. Use `--sample kit/tap:2=./tap.wav` with `s("tap:2").bank("kit")` to select a bank entry. Onsets share the decoded data. Stereo interpolation wraps at the loop seam in either direction.
