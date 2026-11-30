// Replay the browser's acknowledged commands on an independent offline renderer.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Notamorph.Dsp;
using Notamorph.Language;

using var log = JsonDocument.Parse(File.ReadAllText(args[0]));
var run = log.RootElement;
var renderer = new ScoreRenderer(ScoreCompiler.Compile(run.GetProperty("source").GetString()!), 48000, 180 * 48000);
using var output = File.Create(args[1]);
float[] block = new float[514];
void Until(int frame)
{
    if (frame < renderer.Position) throw new InvalidDataException("Command cursor regressed.");
    while (renderer.Position < frame)
    {
        var slice = block.AsSpan(0, 2 * Math.Min(block.Length / 2, frame - renderer.Position));
        renderer.Render(slice);
        output.Write(MemoryMarshal.AsBytes(slice));
    }
}
foreach (var command in run.GetProperty("commands").EnumerateArray())
{
    Until(command.GetProperty("issued").GetInt32());
    var value = command.GetProperty("value");
    switch (command.GetProperty("name").GetString())
    {
        case "Danger": renderer.SetParameter("danger", value.GetDouble()); break;
        case "Tempo": renderer.SetBpm(value.GetInt32()); break;
        case "Mute": renderer.Mute(value.GetString()!); break;
        case "Unmute": renderer.Mute(value.GetString()!, false); break;
        case "Solo": renderer.Solo(value.GetString()); break;
        case "Clear solo": renderer.Solo(null); break;
        case "Apply":
            if (renderer.Evaluate(value.GetString()!, ApplyMode.NextBeat) != command.GetProperty("frame").GetInt32())
                throw new InvalidDataException("Offline and Web chose different reload boundaries.");
            break;
        default: throw new InvalidDataException("Unknown replay command.");
    }
}
Until(run.GetProperty("frames").GetInt32());
