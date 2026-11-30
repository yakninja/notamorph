using System;
using System.Collections.Generic;
using Notamorph.Core;
using Notamorph.Language;
using Notamorph.Samples;

namespace Notamorph.Dsp;

/// <summary>Single-owner stereo renderer. Schedule preparation and control calls run outside Render.</summary>
public sealed class ScoreRenderer
{
    private sealed class Schedule
    {
        public readonly Composition Score;
        public readonly TempoSection Tempo;
        public readonly VoiceSettings[] Events;
        public readonly Dictionary<string, TrackMix> Tracks;
        public readonly TrackMix[] Buses;
        public readonly int Until, Ordinal;
        public Schedule(Composition score, TempoSection tempo, List<VoiceSettings> events,
            Dictionary<string, TrackMix> tracks, List<TrackMix> buses, int until, int ordinal)
        { Until = until; Ordinal = ordinal; Score = score; Tempo = tempo; Events = events.ToArray(); Tracks = tracks; Buses = buses.ToArray(); }
    }

    private Schedule current;
    private Schedule? pending;
    private ApplyMode pendingMode;
    private readonly List<TempoSection> history = new();
    private readonly Voice[] voices;
    private readonly LiveParameters parameters;
    private readonly IReadOnlyDictionary<string, WaveSample>? samples;
    private readonly int seed, trackLimit, lookahead;
    private readonly RoomReverb?[] orbits = new RoomReverb?[4];
    private int nextEvent, active;
    private long order;
    private string? solo;
    private double master = 1;
    public int SampleRate { get; }
    public int TotalFrames { get; }
    public int Position { get; private set; }
    public int ActiveVoices => active;
    public int StolenVoices { get; private set; }
    public MusicalTime RenderCycle => CycleAt(Position);
    public double CurrentBpm => BpmAt(Position);
    public int PreparedThrough => pending != null && pending.Tempo.Frame <= current.Until ? pending.Until : current.Until;
    public Composition CurrentScore => current.Score;
    public int? PendingFrame => pending?.Tempo.Frame;

    public ScoreRenderer(Composition score, int sampleRate, int frames, int seed = 0, int voiceLimit = 64, int trackLimit = 16)
        : this(score, sampleRate, frames, null, seed, voiceLimit, trackLimit) { }

    public ScoreRenderer(Composition score, int sampleRate, int frames, IReadOnlyDictionary<string, WaveSample>? samples,
        int seed = 0, int voiceLimit = 64, int trackLimit = 16)
        : this(score, sampleRate, frames, samples, seed, voiceLimit, trackLimit, false) { }

    public static ScoreRenderer CreateLive(Composition score, int sampleRate,
        IReadOnlyDictionary<string, WaveSample>? samples = null, int seed = 0, int voiceLimit = 64, int trackLimit = 16) =>
        new ScoreRenderer(score, sampleRate, int.MaxValue, samples, seed, voiceLimit, trackLimit, true);

    private ScoreRenderer(Composition score, int sampleRate, int frames, IReadOnlyDictionary<string, WaveSample>? samples,
        int seed, int voiceLimit, int trackLimit, bool live)
    {
        if (score == null) throw new ArgumentNullException(nameof(score));
        if (sampleRate != 44100 && sampleRate != 48000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (frames < 1) throw new ArgumentOutOfRangeException(nameof(frames));
        if (voiceLimit < 1) throw new ArgumentOutOfRangeException(nameof(voiceLimit));
        this.samples = samples; this.seed = seed; this.trackLimit = trackLimit;
        SampleRate = sampleRate; TotalFrames = frames; lookahead = live ? sampleRate * 4 : 0;
        voices = new Voice[voiceLimit];
        for (int i = 0; i < voices.Length; i++) voices[i] = new Voice();
        parameters = new LiveParameters(sampleRate);
        var origin = new TempoSection(0, 0, score.CyclesPerMinute, sampleRate);
        current = Prepare(score, origin, 0, null);
        history.Add(origin);
    }

    private Schedule Prepare(Composition score, TempoSection tempo, MusicalTime previousCycle, Schedule? previous,
        bool replace = false, int firstFrame = -1, int ordinal = 0, int required = 0)
    {
        if (trackLimit < 1 || score.Tracks.Count > trackLimit) throw new ArgumentOutOfRangeException(nameof(trackLimit));
        var tracks = new Dictionary<string, TrackMix>(StringComparer.Ordinal);
        var buses = new List<TrackMix>();
        if (previous != null)
        {
            foreach (var bus in previous.Buses)
            {
                bool needed = (previous.Tracks.TryGetValue(bus.Id, out var scheduled) && scheduled == bus) || bus.HasTail;
                for (int i = 0; !needed && i < active; i++) needed = voices[i].Track == bus;
                if (needed) buses.Add(bus);
            }
        }
        foreach (var track in score.Tracks)
        {
            TrackMix? bus = null;
            previous?.Tracks.TryGetValue(track.Id, out bus);
            if (bus == null || replace) { bus = new TrackMix(track.Id, bus); buses.Add(bus); }
            tracks.Add(track.Id, bus);
        }
        var notes = new List<VoiceSettings>();
        var capacity = new Dictionary<TrackMix, int>();
        var needsDelay = new HashSet<TrackMix>();
        if (firstFrame < 0) firstFrame = tempo.Frame;
        int until = lookahead == 0 ? TotalFrames :
            (int)Math.Min(TotalFrames, (long)firstFrame + Math.Max(lookahead, required));
        var endCycle = tempo.CycleAt(until);
        foreach (var e in score.QueryCandidates(new TimeRange(previousCycle, endCycle), seed))
        {
            if (!e.HasOnset || (e.Whole.Start < tempo.Cycle && e.Whole.Start <= previousCycle)) continue;
            int start = Math.Max(tempo.Frame, tempo.FrameAt(e.Whole.Start, TotalFrames));
            int end = tempo.FrameAt(VoiceSettings.GateEnd(e), TotalFrames);
            if (end <= start || start < firstFrame || start >= until) continue;
            var bus = tracks[e.TrackId];
            uint noiseSeed = unchecked((uint)seed + (uint)(ordinal + notes.Count + 1) * 2654435761u);
            var note = new VoiceSettings(e, bus, start, end, SampleRate, noiseSeed, samples, parameters);
            notes.Add(note);
            capacity.TryGetValue(bus, out int max);
            capacity[bus] = Math.Max(max, note.DelayFrames);
            if (note.DelayWet > 0) needsDelay.Add(bus);
        }
        foreach (var bus in needsDelay) bus.Reserve(capacity[bus]);
        foreach (var note in notes)
            if (note.Room > 0 || note.RoomSize.HasValue) orbits[note.Orbit] ??= new RoomReverb(SampleRate);
        return new Schedule(score, tempo, notes, tracks, buses, until, ordinal);
    }

    /// <summary>On the control thread, extend a continuous player's schedule before its next pull.</summary>
    public void PrepareAhead(int frames)
    {
        if (frames < 0) throw new ArgumentOutOfRangeException(nameof(frames));
        int end = (int)Math.Min(TotalFrames, (long)Position + frames);
        int beforeSwap = pending == null ? end : Math.Min(end, pending.Tempo.Frame);
        if (beforeSwap > current.Until)
        {
            var lower = Position == 0 ? (MusicalTime)0 : CycleAt(Position - 1);
            current = Prepare(current.Score, current.Tempo, lower, current, firstFrame: Position,
                ordinal: current.Ordinal + nextEvent, required: beforeSwap - Position);
            nextEvent = 0;
            parameters.Prune();
        }
        if (pending != null && end > pending.Until)
            pending = Prepare(pending.Score, pending.Tempo, CycleAt(pending.Tempo.Frame - 1), current,
                replace: true, required: end - pending.Tempo.Frame);
    }

    private TempoSection SectionAt(int frame)
    {
        if (frame < 0 || frame > TotalFrames) throw new ArgumentOutOfRangeException(nameof(frame));
        if (pending != null && frame >= pending.Tempo.Frame) return pending.Tempo;
        for (int i = history.Count - 1; i >= 0; i--) if (frame >= history[i].Frame) return history[i];
        return history[0];
    }
    public MusicalTime CycleAt(int frame) => SectionAt(frame).CycleAt(frame);
    public double BpmAt(int frame)
    {
        var cpm = SectionAt(frame).Cpm;
        return 4.0 * cpm.Numerator / cpm.Denominator;
    }

    private TempoSection Boundary(TempoSection clock, MusicalTime newCpm, ApplyMode mode)
    {
        var cycle = clock.CycleAt(Position);
        if (mode == ApplyMode.Immediate) return new TempoSection(Position, cycle, newCpm, SampleRate);
        int divisions = mode switch { ApplyMode.NextBeat => 4, ApplyMode.NextCycle or ApplyMode.NextBar => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(mode)) };
        // A grid point whose ceiling is the first uncommitted frame is still eligible.
        long tick = Position == 0 ? 0 : checked((clock.CycleAt(Position - 1) * divisions).Floor() + 1);
        var target = new MusicalTime(tick, divisions);
        int frame = Math.Max(Position, clock.FrameAt(target, TotalFrames));
        if (frame == TotalFrames) throw new InvalidOperationException("The next boundary is outside this performance.");
        return new TempoSection(frame, target, newCpm, SampleRate);
    }

    public int Evaluate(string source, ApplyMode mode = ApplyMode.NextCycle)
    {
        var score = ScoreCompiler.Compile(source);
        var tempo = Boundary(current.Tempo, score.CyclesPerMinute, mode);
        var lower = tempo.Frame == 0 ? (MusicalTime)0 : current.Tempo.CycleAt(tempo.Frame - 1);
        var ready = Prepare(score, tempo, lower, current, replace: true);
        parameters.Prune();
        if (history.Capacity < history.Count + 1) history.Capacity = history.Count * 2 + 2;
        pending = ready; pendingMode = mode;
        ApplyDue();
        return tempo.Frame;
    }

    private void RecordTempo(TempoSection tempo)
    {
        if (history[history.Count - 1].Frame == tempo.Frame) history[history.Count - 1] = tempo;
        else history.Add(tempo);
    }

    private void ApplyDue()
    {
        if (pending == null || Position != pending.Tempo.Frame) return;
        for (int i = 0; i < active; i++) voices[i].ReleaseNow();
        current = pending; pending = null; nextEvent = 0;
        RecordTempo(current.Tempo);
        if (solo != null && !current.Tracks.ContainsKey(solo)) solo = null;
    }

    public int SetBpm(MusicalTime bpm)
    {
        if (bpm <= 0) throw new ArgumentOutOfRangeException(nameof(bpm));
        var tempo = new TempoSection(Position, current.Tempo.CycleAt(Position), bpm / 4, SampleRate);
        var lower = Position == 0 ? (MusicalTime)0 : CycleAt(Position - 1);
        var ready = Prepare(current.Score, tempo, lower, current);
        Schedule? queued = null;
        if (pending != null)
        {
            var boundary = Boundary(tempo, pending.Score.CyclesPerMinute, pendingMode);
            queued = Prepare(pending.Score, boundary, boundary.Frame == 0 ? (MusicalTime)0 :
                tempo.CycleAt(boundary.Frame - 1), ready, replace: true);
        }
        for (int i = 0; i < active; i++) voices[i].Retime(tempo.FrameAt(voices[i].Settings.EndCycle, TotalFrames));
        current = ready; nextEvent = 0; pending = queued;
        if (history.Capacity < history.Count + 2) history.Capacity = history.Count * 2 + 2;
        RecordTempo(tempo); ApplyDue();
        return Position;
    }

    public int SetParameter(string name, double value) { parameters.Set(name, value, Position); return Position; }
    public void SetMasterGain(double gain) => master = ValidGain(gain);
    public void SetTrackGain(string id, double gain) => current.Tracks[id].Controls.Gain = ValidGain(gain);
    public void Mute(string id, bool mute = true) => current.Tracks[id].Controls.Muted = mute;
    public void Solo(string? id) { if (id != null) _ = current.Tracks[id]; solo = id; }
    public int Onsets(string id) => current.Tracks[id].Onsets;
    public int LastOnset(string id) => current.Tracks[id].LastOnset;
    public bool TryGetHeldControls(string id, out double gain, out double lowPassHz)
    {
        var track = current.Tracks[id];
        for (int i = 0; i < active; i++)
        {
            var note = voices[i].Settings;
            if (note.Track != track) continue;
            gain = note.GainAt(Position); lowPassHz = note.LowAt(Position); return true;
        }
        gain = lowPassHz = 0; return false;
    }

    private static double ValidGain(double gain) => gain >= 0 && !double.IsInfinity(gain) ? gain :
        throw new ArgumentOutOfRangeException(nameof(gain));

    private void Trigger(VoiceSettings note)
    {
        if (!note.Enabled(Position)) return;
        int index = active;
        if (active < voices.Length) active++;
        else
        {
            index = 0;
            for (int i = 1; i < active; i++)
                if (voices[i].Order < voices[index].Order) index = i;
            StolenVoices++;
        }
        if (note.RoomSize.HasValue && orbits[note.Orbit] != null) orbits[note.Orbit]!.Size = note.RoomSize.Value;
        note.Track.Configure(note);
        voices[index].Start(note, order++);
    }

    private static float Limit(double sample)
    {
        if (double.IsNaN(sample)) return 0;
        double magnitude = Math.Abs(sample);
        if (magnitude <= 0.8) return (float)sample;
        double limited = 1 - 0.2 / (1 + (magnitude - 0.8) * 5);
        return (float)(sample < 0 ? -limited : limited);
    }

    public int Render(Span<float> stereo)
    {
        if ((stereo.Length & 1) != 0) throw new ArgumentException("Expected interleaved stereo.", nameof(stereo));
        int frames = Math.Min(stereo.Length / 2, TotalFrames - Position);
        int end = Position + frames;
        if (Math.Min(end, pending?.Tempo.Frame ?? end) > current.Until || (pending != null && end > pending.Until))
            throw new InvalidOperationException("Call PrepareAhead before pulling beyond the prepared live schedule.");
        for (int frame = 0; frame < frames; frame++, Position++)
        {
            ApplyDue();
            while (nextEvent < current.Events.Length && current.Events[nextEvent].Start == Position)
                Trigger(current.Events[nextEvent++]);
            double left = 0, right = 0;
            for (int i = 0; i < active;)
            {
                var voice = voices[i];
                var bus = voice.Track;
                voice.Mix(ref bus.Left, ref bus.Right);
                if (voice.Finished)
                {
                    voices[i] = voices[--active];
                    voices[active] = voice;
                }
                else i++;
            }
            foreach (var bus in current.Buses)
            {
                bus.Pull(out double l, out double r);
                if (bus.Controls.Muted || (solo != null && solo != bus.Id)) continue;
                l *= bus.Controls.Gain; r *= bus.Controls.Gain;
                left += l; right += r;
                if (bus.Room > 0)
                {
                    var orbit = orbits[bus.Orbit]!;
                    orbit.SendL += l * bus.Room;
                    orbit.SendR += r * bus.Room;
                }
            }
            foreach (var room in orbits) room?.Mix(ref left, ref right);
            stereo[frame * 2] = Limit(left * master);
            stereo[frame * 2 + 1] = Limit(right * master);
        }
        ApplyDue();
        stereo.Slice(frames * 2).Clear();
        return frames;
    }
}
