using System;
using System.Collections.Generic;

namespace Notamorph.Samples;

/// <summary>Offline one-shots shared by renderers. Each kit initializes on its first use.</summary>
public static class BuiltInDrums
{
    private static readonly string[] Instruments = { "bd", "cp", "hh", "oh" };
    private static readonly Lazy<Dictionary<string, WaveSample>> Techno = new(() => Kit(Synthesize));
    private static readonly Lazy<Dictionary<string, WaveSample>> Uzu = new(() => Kit(name => WaveSample.Decode(UzuRecordings.Read(name))));

    public static bool TryGet(string? bank, string instrument, out WaveSample? sample)
    {
        sample = null;
        var kit = bank switch { "Techno909" => Techno, "Uzu" => Uzu, _ => null };
        return kit != null && kit.Value.TryGetValue(instrument, out sample);
    }

    private static Dictionary<string, WaveSample> Kit(Func<string, WaveSample> create)
    {
        var kit = new Dictionary<string, WaveSample>(StringComparer.Ordinal);
        foreach (string name in Instruments) kit.Add(name, create(name));
        return kit;
    }

    private static WaveSample Synthesize(string name)
    {
        const int rate = 48000;
        double duration = name switch { "bd" => 0.32, "cp" => 0.23, "hh" => 0.085, _ => 0.32 };
        var pcm = new float[(int)(duration * rate)];
        uint seed = 19351;
        double previous = 0;
        for (int i = 0; i < pcm.Length; i++)
        {
            double t = (double)i / rate;
            seed = unchecked(seed * 1664525u + 1013904223u);
            double noise = seed * (2.0 / uint.MaxValue) - 1;
            double bright = (noise - previous) * 0.5;
            previous = noise;
            double value;
            if (name == "bd")
            {
                // Integral of a 49 Hz body plus an exponentially falling pitch transient.
                double phase = 2 * Math.PI * (49*t + 165*0.014*(1-Math.Exp(-t/0.014)));
                value = 0.92*Math.Sin(phase)*Math.Exp(-t/0.062) + 0.12*bright*Math.Exp(-t/0.003);
            }
            else if (name == "cp")
            {
                double bursts = t < 0.033 ? Math.Exp(-(t % 0.011)/0.004) : 0;
                value = (0.75*bright + 0.25*noise)*(0.83*bursts + 0.46*Math.Exp(-t/0.048));
            }
            else
            {
                double metallic = Math.Sin(2*Math.PI*5471*t) * Math.Sin(2*Math.PI*3299*t);
                double decay = name == "hh" ? 0.015 : 0.065;
                value = (0.78*bright + 0.22*metallic)*Math.Exp(-t/decay);
            }
            double fade = Math.Min(1, (pcm.Length - 1 - i)/(0.003*rate));
            pcm[i] = (float)(value * fade);
        }
        return new WaveSample(pcm, rate, 1);
    }
}
