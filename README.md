# Notamorph

Notamorph turns text scores into music for Unity games. Write drum patterns, chords and melodies in a `.nota` file, then control them from your game. A single score can grow louder, open a filter or bring in another instrument as the player approaches danger. You can also render the music to a stereo WAV without Unity.

Notamorph’s pattern notation is inspired by [Strudel](https://strudel.cc/). Its score compiler, scheduler, and synthesizer were written independently in C#, without porting Strudel’s code.

## Play your first score in Unity

1. Install the Notamorph `.tgz` in Unity 6.6 through **Window → Package Management → Package Manager → + → Install package from tarball**. If you have the source checkout, the packaging instructions below produce this file.
2. Open a scene with an **Audio Listener**, enter Play Mode, and open **Window → Audio → Notamorph**.
3. Paste the following score and press **Play**. Change `c3` to `g3` and press **Evaluate** to hear the bass line change at the next cycle. Press **Save** to keep the composition as a Unity asset.

```text
setbpm(100)
beat: s("bd ~ bd hh").gain(0.3)
bass: note("c3 ~ eb3 g2").s("triangle").gain(0.18)
```

The four slots on each line span the same cycle. The kick and bass begin together, and `~` leaves a slot silent. Each cycle lasts four beats at the chosen tempo.

To make the music part of your game, assign the saved composition to a **NotamorphPlayer** component. Call its `Play()` method from a button to start playback. On Web, the button click also unlocks browser audio. [Unity playback guide](docs/unity.md)

## Try a soundtrack

| Score | What you can hear |
|---|---|
| [Astral Temple](examples/goa-trance/astral-temple.nota) | A 148 BPM Goa trance loop with rolling bass, resonant acid, and a lead that enters after 16 cycles. |
| [The Unseen](examples/suspense/the-unseen.nota) | A heartbeat, a sustained drone and delayed piano build a nine-track suspense cue. |
| [The Unseen · Adaptive](examples/suspense/adaptive-the-unseen.nota) | Set the `danger` parameter between 0 and 1 to swell the drone, brighten the texture and bring in chase hi-hats. |
| [Undertow](examples/dsp/undertow.nota) | Sine chords and a bass line over filtered noise percussion. |
| [Night Drive](examples/tooling/night-drive.nota) | A D Dorian square-wave riff with claps and Euclidean percussion. |

In Unity’s Package Manager, open Notamorph’s **Samples** tab and import **Astral Temple**. Paste the imported score into the Notamorph window and press **Play**. To hear the sampled kit, replace the four `.bank("Techno909")` calls with `.bank("Uzu")` and press **Evaluate**.

## Render a WAV

With the .NET 10 SDK installed, run this from the source checkout. It writes eight seconds of stereo audio to `undertow.wav`.

```sh
dotnet run -c Release --project src/Notamorph.Cli -- render examples/dsp/undertow.nota --duration 8 --output undertow.wav
```

To install the Unity package from source, run `python3 scripts/pack-unity.py` with Python 3 and the .NET 10 SDK installed. The command prints the path to the tarball. Once packaged, Unity can install it directly.

## Guides

- [Writing a score](docs/language-spec.md) covers tracks, tempo, chords, rests and mini-notation.
- [Score function reference](docs/function-reference.md) lists instruments, transformations, signals and effects.
- [Live playback](docs/live-playback.md) covers game parameters, transitions and tempo changes.
- [Command-line tools](docs/cli.md) explains validation, event export and WAV rendering.
- [Rendering from C#](docs/dsp.md) covers sample banks and pulling stereo audio into your own application.
- [Strudel syntax compatibility](docs/compatibility.md) explains which patterns you can bring across.

Notamorph is distributed under the MIT license. [License](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)
