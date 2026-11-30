using System;
using System.Globalization;
using System.Collections.Generic;
using Notamorph.Samples;
using System.IO;
using System.Text;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Core;
using System.Linq;
using System.Text.Json;

if (args.Length < 2 || args[0] is not ("render" or "events" or "validate") || args.Length % 2 != 0)
{
    Console.Error.WriteLine("Usage: validate SCORE | events SCORE [--from CYCLE] [--cycles LENGTH] [--seed INTEGER] | render SCORE --output FILE [--duration SECONDS] [--sample-rate 44100|48000] [--seed INTEGER] [--sample NAME=WAV] [--solo TRACK]");
    return 2;
}

try
{
    if (args[0] != "render")
    {
        MusicalTime start = 0, length = 1;
        int querySeed = 0;
        for (int i = 2; i < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--from": start = Fraction(args[i+1]); break;
                case "--cycles": length = Fraction(args[i+1]); break;
                case "--seed": querySeed = int.Parse(args[i+1], CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException("Unknown query option " + args[i]);
            }
        }
        if (length <= 0) throw new ArgumentException("Cycle length must be positive.");
        var composition = ScoreCompiler.Compile(File.ReadAllText(args[1]));
        var rows = composition.Query(new TimeRange(start,start+length),querySeed);
        if (args[0] == "validate") Console.WriteLine($"Valid score with {composition.Tracks.Count} tracks.");
        else Console.WriteLine(JsonSerializer.Serialize(rows.Select(e => new
        {
            track = e.TrackId, onset = e.Whole.Start.ToString(), duration = (e.Whole.End-e.Whole.Start).ToString(),
            partStart = e.Part.Start.ToString(), partEnd = e.Part.End.ToString(), note = e.Controls.Note,
            sound = e.Controls.Sound, gain = e.Controls.Gain, bank = e.Controls.Bank, controls = e.Controls.Parameters
        })));
        return 0;
    }
    string? output = null, solo = null;
    int rate = 48000, seed = 0;
    decimal duration = 8;
    var samples = new Dictionary<string, WaveSample>(StringComparer.Ordinal);
    for (int i = 2; i < args.Length; i += 2)
    {
        string value = args[i + 1];
        switch (args[i])
        {
            case "--sample":
                int split = value.IndexOf('=');
                if (split <= 0 || split == value.Length - 1) throw new ArgumentException("Expected --sample NAME=WAV.");
                samples.Add(value.Substring(0, split), WaveSample.Decode(File.ReadAllBytes(value.Substring(split + 1))));
                break;
            case "--solo": solo = value; break;
            case "--output": output = value; break;
            case "--duration": duration = decimal.Parse(value, CultureInfo.InvariantCulture); break;
            case "--sample-rate": rate = int.Parse(value, CultureInfo.InvariantCulture); break;
            case "--seed": seed = int.Parse(value, CultureInfo.InvariantCulture); break;
            default: throw new ArgumentException("Unknown option " + args[i]);
        }
    }
    if (output == null) throw new ArgumentException("Specify --output FILE.");
    if (Path.GetFullPath(output) == Path.GetFullPath(args[1])) throw new ArgumentException("Choose a separate WAV file.");
    var score = ScoreCompiler.Compile(File.ReadAllText(args[1]));
    int frames = checked((int)decimal.Ceiling(duration * rate));
    var renderer = new ScoreRenderer(score, rate, frames, samples, seed);
    if (solo != null)
    {
        if (!score.Tracks.Any(track => track.Id == solo)) throw new ArgumentException($"Unknown solo track '{solo}'.");
        renderer.Solo(solo);
    }
    uint bytes = checked((uint)frames * 8);
    uint riffSize = checked(bytes + 48);
    string temporary = Path.GetFullPath(output) + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        using (var writer = new BinaryWriter(File.Open(temporary, FileMode.CreateNew), Encoding.ASCII))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(riffSize); writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16); writer.Write((ushort)3); writer.Write((ushort)2); writer.Write(rate);
            writer.Write(rate * 8); writer.Write((ushort)8); writer.Write((ushort)32);
            writer.Write(Encoding.ASCII.GetBytes("fact")); writer.Write(4); writer.Write(frames);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(bytes);
            var pcm = new float[8192];
            int count;
            while ((count = renderer.Render(pcm)) != 0)
                for (int i = 0; i < count * 2; i++) writer.Write(pcm[i]);
        }
        File.Move(temporary, output, true);
    }
    finally { File.Delete(temporary); }
    Console.WriteLine($"{frames} stereo frames at {rate} Hz written to {output}");
    return 0;
}
catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or FormatException
    or ArithmeticException or NotSupportedException or ScoreException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static MusicalTime Fraction(string text)
{
    var parts = text.Split('/');
    if (parts.Length > 2) throw new FormatException("Expected integer or fractional cycles.");
    long numerator = long.Parse(parts[0],CultureInfo.InvariantCulture);
    long denominator = parts.Length == 2 ? long.Parse(parts[1],CultureInfo.InvariantCulture) : 1;
    return new MusicalTime(numerator,denominator);
}
