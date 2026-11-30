using System;
using Notamorph.Core;
using Notamorph.Samples;
using System.Collections.Generic;

namespace Notamorph.Dsp;

// Computed on the control thread. Render only updates oscillator, envelope and filter state.
internal sealed class VoiceSettings
{
    internal enum Source { Sine, White, Pink, Saw, Triangle, Square, Kick, Hat, OpenHat, Snare, Clap, Perc, Piano, Sample }
    public readonly Source Sound;
    public readonly int Start, Gate;
    public readonly MusicalTime EndCycle;
    public readonly TrackMix Track;
    private readonly LiveValue? gainSignal, panSignal, lowSignal, highSignal, bandSignal;
    private readonly LiveValue[] conditions;
    private readonly double gain, pan, lowQ, highQ, bandQ, velocity;
    private readonly double filterDepth, filterAttack, filterDecay, filterSustain, filterRelease;
    public readonly double Speed, Distortion, Phaser;
    public readonly double? RoomSize;
    public readonly int Begin, End;
    public readonly bool Loop, Stereo, DirectSample, DynamicControls, Filtered;
    private double lowCutoff, highCutoff, bandCutoff;
    public readonly double PhaseStep, Attack, Decay, Sustain, Release, GateLevel, Left, Right;
    public Biquad LowPass, HighPass, BandPass;
    public readonly uint Seed;
    public readonly int DelayFrames, Orbit;
    public readonly double DelayWet, Feedback, Room, Rate;
    public readonly WaveSample? Sample;

    public VoiceSettings(MusicalEvent e, TrackMix track, int start, int end, int rate, uint seed, IReadOnlyDictionary<string, WaveSample>? samples, LiveParameters parameters)
    {
        EndCycle = GateEnd(e);
        Start = start;
        Gate = end - start;
        Track = track;
        Seed = seed == 0 ? 1u : seed;
        var controls = e.Controls;
        double Read(string name, double fallback) =>
            controls.Parameters.TryGetValue(name, out double value) ? value : fallback;
        LiveValue? Bind(string control) => controls.LiveControls.TryGetValue(control, out var expr) ? parameters.Bind(expr) : null;
        gainSignal = Bind("gain"); panSignal = Bind("pan"); lowSignal = Bind("lpf"); highSignal = Bind("hpf"); bandSignal = Bind("bpf");
        conditions = controls.Conditions.Count == 0 ? Array.Empty<LiveValue>() : new LiveValue[controls.Conditions.Count];
        for (int i = 0; i < conditions.Length; i++) conditions[i] = parameters.Bind(controls.Conditions[i]);
        Rate = rate;
        string name = controls.Sound ?? "sine";
        string key = controls.Bank == null ? name : controls.Bank + "/" + name;
        double index = Read("n",0);
        if (index < 0 || index != Math.Truncate(index) || index > int.MaxValue)
            throw new ArgumentOutOfRangeException("n","Sample indices must be nonnegative integers.");
        string indexed = key + ":" + ((int)index).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (samples != null && (samples.TryGetValue(indexed,out Sample) || (index == 0 && samples.TryGetValue(key,out Sample))))
            Sound = Source.Sample;
        else if (index == 0 && BuiltInDrums.TryGet(controls.Bank, name, out Sample))
            Sound = Source.Sample;
        else if (controls.Bank != null || index != 0) throw new NotSupportedException($"Missing sample '{indexed}' on track '{e.TrackId}'.");
        else Sound = name switch
        {
            "sawtooth" or "saw" => Source.Saw, "square" => Source.Square, "triangle" => Source.Triangle,
            "sd" => Source.Snare, "oh" => Source.OpenHat, "cp" => Source.Clap, "perc" => Source.Perc, "bd" => Source.Kick, "hh" => Source.Hat, "piano" => Source.Piano,
            "sine" => Source.Sine, "white" => Source.White, "pink" => Source.Pink,
            _ => throw new NotSupportedException($"Track '{e.TrackId}' uses unsupported sound '{controls.Sound}'.")
        };
        foreach (string control in controls.Parameters.Keys)
            if (!(control is "freq" or "pan" or "attack" or "decay" or "sustain" or "release" or "lpf" or "hpf" or "lpq"
                or "n" or "velocity" or "legato" or "bpf" or "bpq" or "hpq" or "lpenv" or "lpa" or "lpd" or "lps" or "lpr"
                or "roomsize" or "distort" or "phaser" or "speed" or "begin" or "end" or "loop"
                or "delay" or "delaytime" or "delayfeedback" or "room" or "orbit"))
                throw new NotSupportedException($"Track '{e.TrackId}' uses unsupported audio control '{control}'.");

        Speed = Read("speed",1);
        Loop = Read("loop",0) != 0;
        if (Sample != null)
        {
            double first = Math.Clamp(Read("begin",0),0,1), last = Math.Clamp(Read("end",1),0,1);
            if (first >= last) throw new ArgumentException("Sample begin must precede end.");
            Stereo = Sample.Channels == 2;
            DirectSample = !Loop && Speed == 1 && Sample.Rate == rate;
            Begin = (int)Math.Floor(first*Sample.Frames);
            End = (int)Math.Ceiling(last*Sample.Frames);
        }
        RoomSize = controls.Parameters.ContainsKey("roomsize") ? Math.Clamp(Read("roomsize",0.5),0,1) : (double?)null;
        Distortion = Math.Clamp(Read("distort",0),0,1);
        Phaser = Math.Clamp(Read("phaser",0),0,1);
        velocity = Math.Clamp(Read("velocity",1),0,1);
        DelayWet = Math.Clamp(Read("delay", 0), 0, 1);
        DelayFrames = Math.Max(1, (int)Math.Round(rate * Math.Clamp(Read("delaytime", 0.25), 0, 4)));
        Feedback = Math.Clamp(Read("delayfeedback", 0), 0, 0.95);
        Room = Math.Clamp(Read("room", 0), 0, 1);
        double orbit = Read("orbit", 0);
        if (orbit != Math.Truncate(orbit) || orbit < 0 || orbit > 3)
            throw new ArgumentOutOfRangeException("orbit", "Choose an integer orbit from 0 to 3.");
        Orbit = (int)orbit;

        int midi = controls.Note == null ? 69 : Pitch.ToMidi(controls.Note);
        double pitch = Sound == Source.Kick && controls.Note == null ? 48 : 440 * Math.Pow(2, (midi - 69) / 12.0);
        double hz = Read("freq", pitch);
        PhaseStep = 2 * Math.PI * Math.Clamp(hz, 0, rate * 0.49) / rate;
        gain = controls.Gain;
        pan = Math.Clamp(Read("pan", 0.5), 0, 1);
        Left = pan == 1 ? 0 : velocity * gain * Math.Cos(pan * Math.PI / 2);
        Right = velocity * gain * Math.Sin(pan * Math.PI / 2);
        Attack = Math.Max(0, Read("attack", Sound == Source.Kick || Sound == Source.Hat || Sound == Source.Piano || controls.Bank is "Techno909" or "Uzu" ? 0.001 : 0.005)) * rate;
        Decay = Math.Max(0, Read("decay", 0)) * rate;
        Sustain = Math.Clamp(Read("sustain", 1), 0, 1);
        Release = Math.Max(0, Read("release", 0.02)) * rate;
        GateLevel = HeldLevel(Gate);
        filterDepth = Math.Clamp(Read("lpenv",0),-12,12);
        filterAttack = rate * Math.Max(0,Read("lpa",0.01)); filterDecay = rate * Math.Max(0,Read("lpd",0.1));
        filterSustain = Math.Clamp(Read("lps",0),0,1); filterRelease = rate * Math.Max(0,Read("lpr",0.1));
        baseCutoff = lowCutoff = Read("lpf",filterDepth == 0 ? 0 : 1000);
        DynamicControls = gainSignal != null || panSignal != null || lowSignal != null ||
            highSignal != null || bandSignal != null || filterDepth != 0;
        Filtered = controls.Parameters.ContainsKey("lpf") || controls.Parameters.ContainsKey("hpf") ||
            controls.Parameters.ContainsKey("bpf") || filterDepth != 0;
        highCutoff = Read("hpf", 0);
        lowQ = Read("lpq", 0.70710678);
        highQ = Read("hpq",0.70710678);
        bandCutoff = Read("bpf",1000); bandQ = Read("bpq",0.70710678);
        if (controls.Parameters.ContainsKey("bpf")) BandPass = Biquad.Band(rate,bandCutoff,bandQ);
        if (controls.Parameters.ContainsKey("lpf") || filterDepth != 0)
            LowPass = Biquad.Create(rate, lowCutoff, lowQ, false);
        if (controls.Parameters.ContainsKey("hpf"))
            HighPass = Biquad.Create(rate, highCutoff, highQ, true);
    }

    private readonly double baseCutoff;
    public static MusicalTime GateEnd(MusicalEvent e)
    {
        if (!e.Controls.Parameters.TryGetValue("legato",out double length)) return e.Whole.End;
        if (length < 0 || length > 1024) throw new ArgumentOutOfRangeException("legato","Use a gate multiplier between 0 and 1024.");
        return e.Whole.Start + (e.Whole.End-e.Whole.Start)*new MusicalTime((long)Math.Round(length*1000000),1000000);
    }

    private double FilterHeld(int age) => age < filterAttack ? age/filterAttack :
        age < filterAttack + filterDecay ? 1+(filterSustain-1)*(age-filterAttack)/filterDecay : filterSustain;

    public bool Enabled(int frame)
    {
        foreach (var condition in conditions) if (condition.At(frame) == 0) return false;
        return true;
    }

    public double GainAt(int frame) => velocity * Math.Max(0, gainSignal?.At(frame) ?? gain);
    public double LowAt(int frame) => lowSignal?.At(frame) ?? lowCutoff;

    public void UpdateControls(int frame, int gate, out double left, out double right)
    {
        left = Left; right = Right;
        if (gainSignal != null || panSignal != null)
        {
            double g = GainAt(frame), p = Math.Clamp(panSignal?.At(frame) ?? pan, 0, 1);
            left = p == 1 ? 0 : g * Math.Cos(p * Math.PI / 2);
            right = g * Math.Sin(p * Math.PI / 2);
        }
        if (lowSignal != null || filterDepth != 0)
        {
            double cutoff = lowSignal?.At(frame) ?? baseCutoff;
            if (filterDepth != 0)
            {
                int age = frame - Start;
                double level = age < gate ? FilterHeld(age) : filterRelease == 0 ? 0 :
                    FilterHeld(gate) * Math.Max(0,1-(age-gate)/filterRelease);
                if (level != 0) cutoff *= Math.Pow(2,filterDepth*level);
            }
            if (cutoff != lowCutoff) LowPass = Biquad.Create((int)Rate, lowCutoff = cutoff, lowQ, false);
        }
        if (bandSignal != null)
        {
            double cutoff = bandSignal.At(frame);
            if (cutoff != bandCutoff) BandPass = Biquad.Band((int)Rate,bandCutoff = cutoff,bandQ);
        }
        if (highSignal != null)
        {
            double cutoff = highSignal.At(frame);
            if (cutoff != highCutoff) HighPass = Biquad.Create((int)Rate, highCutoff = cutoff, highQ, true);
        }
    }

    public double HeldLevel(int age)
    {
        if (age < Attack) return age / Attack;
        if (age < Attack + Decay) return 1 + (Sustain - 1) * ((age - Attack) / Decay);
        return Sustain;
    }

}

// Normalized second-order low/high-pass coefficients, transposed direct form II.
internal readonly struct Biquad
{
    private readonly double b0, b1, b2, a1, a2;
    private readonly bool enabled;

    private Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        this.b0 = b0; this.b1 = b1; this.b2 = b2; this.a1 = a1; this.a2 = a2;
        enabled = true;
    }

    public static Biquad Create(int rate, double hz, double q, bool highPass)
    {
        double w = 2 * Math.PI * Math.Clamp(hz, 1, rate * 0.49) / rate;
        double cosine = Math.Cos(w);
        double norm = 1 / (1 + Math.Sin(w) / (2 * Math.Clamp(q, 0.1, 20)));
        double b = (highPass ? 1 + cosine : 1 - cosine) * norm / 2;
        return new Biquad(b, (highPass ? -2 : 2) * b, b, -2 * cosine * norm, 2 * norm - 1);
    }

    public static Biquad Band(int rate, double hz, double q)
    {
        double w = 2*Math.PI*Math.Clamp(hz,1,rate*0.49)/rate;
        double alpha = Math.Sin(w)/(2*Math.Clamp(q,0.1,20)), norm = 1/(1+alpha);
        return new Biquad(alpha*norm,0,-alpha*norm,-2*Math.Cos(w)*norm,(1-alpha)*norm);
    }

    public double Process(double input, ref double z1, ref double z2)
    {
        if (!enabled) return input;
        double output = b0 * input + z1;
        z1 = b1 * input - a1 * output + z2;
        z2 = b2 * input - a2 * output;
        return output;
    }
}
