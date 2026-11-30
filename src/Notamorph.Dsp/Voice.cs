using System;

namespace Notamorph.Dsp;

internal sealed class Voice
{
    private VoiceSettings settings = null!;
    private uint random, noiseFrame;
    private readonly double[] pinkRows = new double[16];
    private double pinkSum, phase, low1, low2, high1, high2;
    private int age, gate;
    private double band1, band2, rightBand1, rightBand2;
    private readonly double[] phaserState = new double[8];
    private double gateLevel, release;
    private double body, transient, bodyDecay, transientDecay, lastNoise;
    private double rightLow1, rightLow2, rightHigh1, rightHigh2;

    public long Order { get; private set; }
    public TrackMix Track => settings.Track;
    public VoiceSettings Settings => settings;
    public void ReleaseNow()
    {
        if (age >= gate) return;
        SetGateAge(age);
        release = Math.Max(release, settings.Rate * 0.003);
    }
    public void Retime(int endFrame) { if (age < gate) SetGateAge(Math.Max(age, endFrame - settings.Start)); }
    private void SetGateAge(int value) { gate = value; gateLevel = settings.HeldLevel(value); }
    public bool Finished => age >= gate + release;

    public void Start(VoiceSettings note, long order)
    {
        settings = note;
        Order = order;
        age = 0; gate = note.Gate; gateLevel = note.GateLevel; release = note.Release;
        phase = low1 = low2 = high1 = high2 = 0;
        random = note.Seed;
        band1 = band2 = rightBand1 = rightBand2 = 0;
        if (note.Phaser > 0) Array.Clear(phaserState,0,phaserState.Length);
        rightLow1 = rightLow2 = rightHigh1 = rightHigh2 = lastNoise = 0;
        body = transient = 1;
        switch (note.Sound)
        {
            case VoiceSettings.Source.Kick:
                bodyDecay = Math.Exp(-1 / (0.115 * note.Rate));
                transientDecay = Math.Exp(-1 / (0.021 * note.Rate));
                break;
            case VoiceSettings.Source.OpenHat: bodyDecay = Math.Exp(-1/(0.22*note.Rate)); break;
            case VoiceSettings.Source.Snare: bodyDecay = Math.Exp(-1/(0.095*note.Rate)); break;
            case VoiceSettings.Source.Clap: bodyDecay = Math.Exp(-1/(0.075*note.Rate)); break;
            case VoiceSettings.Source.Perc: bodyDecay = Math.Exp(-1/(0.14*note.Rate)); break;
            case VoiceSettings.Source.Hat:
                bodyDecay = Math.Exp(-1 / (0.037 * note.Rate));
                break;
            case VoiceSettings.Source.Piano:
                bodyDecay = Math.Exp(-1 / (1.35 * note.Rate));
                transientDecay = Math.Exp(-1 / (0.22 * note.Rate));
                break;
        }
        if (note.Sound != VoiceSettings.Source.Pink) return;
        pinkSum = 0;
        noiseFrame = 0;
        for (int i = 0; i < pinkRows.Length; i++)
            pinkSum += pinkRows[i] = White();
    }

    private double White()
    {
        random ^= random << 13;
        random ^= random >> 17;
        random ^= random << 5;
        return random * (2.0 / 4294967296.0) - 1;
    }

    private void Advance(double step)
    {
        phase += step;
        if (phase >= 2 * Math.PI) phase -= 2 * Math.PI;
    }

    // Polynomial band-limited step correction on each side of the saw's phase wrap.
    private static double Saw(double t, double dt)
    {
        double value = 2 * t - 1;
        if (t < dt) { double x = 1 - t / dt; return value + x * x; }
        if (t > 1 - dt) { double x = 1 + (t - 1) / dt; return value - x * x; }
        return value;
    }

    // Integrated polynomial step correction rounds the two slope discontinuities.
    private static double Corner(double distance, double step)
    {
        if (distance >= step) return 0;
        double x = 1 - distance / step;
        return (4.0 / 3) * step * x * x * x;
    }

    private double Sample()
    {
        switch (settings.Sound)
        {
            case VoiceSettings.Source.White: return White();
            case VoiceSettings.Source.Pink:
                // Voss-McCartney: update one octave band per frame, plus a full-rate row.
                uint bits = ++noiseFrame;
                int row = 0;
                while ((bits & 1) == 0 && row < pinkRows.Length - 1) { row++; bits >>= 1; }
                pinkSum -= pinkRows[row];
                pinkSum += pinkRows[row] = White();
                return (pinkSum + White()) / 5;
            case VoiceSettings.Source.Saw:
                double saw = Saw(phase / (2 * Math.PI), settings.PhaseStep / (2 * Math.PI));
                Advance(settings.PhaseStep);
                return saw;
            case VoiceSettings.Source.Square:
                double t = phase / (2*Math.PI), dt = settings.PhaseStep / (2*Math.PI);
                double square = Saw((t+0.5)%1,dt)-Saw(t,dt);
                Advance(settings.PhaseStep);
                return square;
            case VoiceSettings.Source.Triangle:
                double position = phase / (2 * Math.PI), width = settings.PhaseStep / (2 * Math.PI);
                double peakDistance = Math.Abs(position - 0.5);
                double triangle = 1 - 4 * peakDistance + Corner(0.5 - peakDistance, width) - Corner(peakDistance, width);
                Advance(settings.PhaseStep);
                return triangle;
            case VoiceSettings.Source.Kick:
                double kick = Math.Sin(phase) * body;
                Advance(Math.Min(Math.PI * 0.98, settings.PhaseStep * (1 + 2.5 * transient)));
                body *= bodyDecay; transient *= transientDecay;
                return kick;
            case VoiceSettings.Source.Snare:
                double snare = body*(0.7*White()+0.3*Math.Sin(phase));
                Advance(2*Math.PI*185/settings.Rate); body *= bodyDecay;
                return snare;
            case VoiceSettings.Source.Clap:
                double seconds = age/settings.Rate;
                double pulse = seconds < 0.035 ? Math.Exp(-230*(seconds%0.012)) : 0.5;
                double clap = (White()-lastNoise)*0.45*pulse*body;
                lastNoise = White(); body *= bodyDecay;
                return clap;
            case VoiceSettings.Source.Perc:
                double perc = body*(0.65*Math.Sin(phase)+0.35*Math.Sin(phase*3));
                Advance(settings.PhaseStep); body *= bodyDecay;
                return perc;
            case VoiceSettings.Source.OpenHat:
            case VoiceSettings.Source.Hat:
                double noise = White();
                double hat = (noise - lastNoise) * 0.52 * body;
                lastNoise = noise; body *= bodyDecay;
                return hat;
            case VoiceSettings.Source.Piano:
                double overtones = 0;
                if (settings.PhaseStep * 2 < Math.PI) overtones += 0.33 * Math.Sin(2 * phase);
                if (settings.PhaseStep * 3 < Math.PI) overtones += 0.19 * Math.Sin(3 * phase);
                if (settings.PhaseStep * 5 < Math.PI) overtones += 0.09 * Math.Sin(5 * phase);
                double piano = body * (0.72 * Math.Sin(phase) + transient * overtones);
                Advance(settings.PhaseStep);
                body *= bodyDecay; transient *= transientDecay;
                return piano;
            default:
                double sample = Math.Sin(phase);
                Advance(settings.PhaseStep);
                return sample;
        }
    }

    private double Phase(double dry,int start,double a)
    {
        double wet = dry;
        for (int i=start;i<start+4;i++)
        {
            double y = wet*a + phaserState[i];
            phaserState[i] = wet-a*y;
            wet = y;
        }
        return dry+(wet-dry)*0.5*settings.Phaser;
    }

    public void Mix(ref double left, ref double right)
    {
        double leftGain = settings.Left, rightGain = settings.Right;
        if (settings.DynamicControls)
            settings.UpdateControls(settings.Start + age, gate, out leftGain, out rightGain);
        double l, r = 0;
        var wave = settings.Sample;
        if (wave == null) l = Sample();
        else if (settings.DirectSample)
        {
            if (age < settings.End - settings.Begin) wave.ReadFrame(settings.Begin + age, out l, out r);
            else l = 0;
        }
        else
        {
            double distance = (double)age * wave.Rate / settings.Rate * settings.Speed;
            double position = (settings.Speed < 0 ? settings.End-1 : settings.Begin) + distance;
            wave.ReadSegment(position, settings.Begin, settings.End, settings.Loop, out l, out r);
        }

        // Mono sources have one signal path until the final pan. Stereo recordings
        // keep independent filter and phaser histories for their two channels.
        bool stereo = settings.Stereo;
        if (settings.Filtered)
        {
            l = settings.LowPass.Process(l, ref low1, ref low2);
            l = settings.HighPass.Process(l, ref high1, ref high2);
            l = settings.BandPass.Process(l, ref band1, ref band2);
            if (stereo)
            {
                r = settings.LowPass.Process(r, ref rightLow1, ref rightLow2);
                r = settings.HighPass.Process(r, ref rightHigh1, ref rightHigh2);
                r = settings.BandPass.Process(r, ref rightBand1, ref rightBand2);
            }
        }
        if (settings.Phaser > 0)
        {
            double cutoff = 800 + 650*Math.Sin(2*Math.PI*0.4*age/settings.Rate);
            double k = Math.Tan(Math.PI*cutoff/settings.Rate), a = (k-1)/(k+1);
            l = Phase(l, 0, a);
            if (stereo) r = Phase(r, 4, a);
        }
        if (settings.Distortion > 0)
        {
            double drive = 1+12*settings.Distortion;
            l = Math.Tanh(l*drive);
            if (stereo) r = Math.Tanh(r*drive);
        }
        if (!stereo) r = l;
        double level = age < gate ? settings.HeldLevel(age) : release <= 0 ? 0 : gateLevel * (1 - (age - gate) / release);
        age++;
        left += l * level * leftGain;
        right += r * level * rightGain;
    }
}
