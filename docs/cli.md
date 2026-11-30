# Work with scores from the command line

Run these commands from the source checkout with the .NET 10 SDK. The CLI reads the same UTF-8 score text as the Unity player.

## Check a score

```sh
dotnet run -c Release --project src/Notamorph.Cli -- validate examples/tooling/night-drive.nota
```

A valid score prints its track count. A score error prints a diagnostic and returns a nonzero exit code.

## Inspect events

```sh
dotnet run -c Release --project src/Notamorph.Cli -- events examples/tooling/night-drive.nota --from 1/2 --cycles 1 --seed 0
```

The JSON lists events overlapping the selected interval. Times are fractions of a cycle. An event that began before the interval keeps its original onset and duration. Its `partStart` and `partEnd` show the portion inside the interval. Use the same seed to repeat a score's random choices.

## Export audio

```sh
dotnet run -c Release --project src/Notamorph.Cli -- render examples/suspense/the-unseen.nota --duration 54 --sample-rate 48000 --output the-unseen.wav
```

To export a stem, add `--solo TRACK` to the render command. For example, `--solo '#6'` isolates the acid sequence in Astral Temple. Anonymous tracks are numbered from one in score order.

Output is a stereo Float32 WAV. Choose 44,100 or 48,000 Hz with `--sample-rate`. The defaults are eight seconds and 48,000 Hz. Include enough time for the releases and echoes you want to hear. To use your own sample, add `--sample tap=./tap.wav` for a score that calls `s("tap")`. You can supply `--sample` more than once. [Sample playback and effects](dsp.md)
