using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Notamorph.Samples;
using Notamorph.Dsp;
using Notamorph.Core;
using Notamorph.Runtime;
using Notamorph.Language;
using UnityEngine;

namespace Notamorph.Unity
{
    public class NotamorphPlayer : MonoBehaviour
    {
        public NotamorphComposition Composition;
        public NotamorphAudioSettings Settings;
        public NotamorphSampleBank SampleBank;
        public NotamorphParameter[] Parameters = Array.Empty<NotamorphParameter>();
        protected void Awake()
        {
            if (SampleBank != null) SampleBank.Preload(Samples);
            foreach (var parameter in Parameters)
                if (parameter != null) SetParameter(parameter.ParameterName,parameter.Initial);
        }
        public void Play() => PlayLive(Composition != null ? Composition.Source : throw new InvalidOperationException("Assign a composition."));
        // Preload local WAV bytes before Play. The prepared render keeps the decoded samples it uses.
        public Dictionary<string, WaveSample> Samples { get; } = new Dictionary<string, WaveSample>(StringComparer.Ordinal);
        public string Status { get; private set; } = "Ready";
        public int Underruns { get; private set; }
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void Nota_Open(string url, int rate, int capacity);
        [DllImport("__Internal")] static extern int Nota_State();
        [DllImport("__Internal")] static extern int Nota_Push(float[] pcm, int frames);
        [DllImport("__Internal")] static extern int Nota_Consumed();
        [DllImport("__Internal")] static extern int Nota_Underruns();
        [DllImport("__Internal")] static extern int Nota_Hidden();
        [DllImport("__Internal")] static extern void Nota_Drain(int drain);
        [DllImport("__Internal")] static extern int Nota_Drained();
        [DllImport("__Internal")] static extern void Nota_Close();

        static NotamorphPlayer owner;
        const int Block = 2048;
        readonly float[] buffer = new float[Block * 2];
        int capacity;
#else
        NativeAudioOutput output;
        NativePcmStream native;
#endif

        ScoreTransport transport;
        readonly Dictionary<string, double> inputs = new Dictionary<string, double>(StringComparer.Ordinal);
        private T Access<T>(Func<ScoreTransport,T> action)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (native != null) return native.Control(action);
#endif
            if (transport == null) throw new InvalidOperationException("Start playback first.");
            return action(transport);
        }
        public int AudibleFrame => transport == null ? 0 : Access(t => t.AudibleFrame);
        public int RenderFrame => transport == null ? 0 : Access(t => t.RenderFrame);
        public MusicalTime CurrentCycle => transport == null ? 0 : Access(t => t.CurrentCycle);
        public MusicalTime RenderCycle => transport == null ? 0 : Access(t => t.RenderCycle);
        public double CurrentBpm => transport == null ? 0 : Access(t => t.CurrentBpm);
        public bool IsPlaying => transport != null && Access(t => t.State == PlaybackState.Playing || t.State == PlaybackState.Draining);
        public int ActiveVoices => transport == null ? 0 : Access(t => t.Renderer.ActiveVoices);
        public int StolenVoices => transport == null ? 0 : Access(t => t.Renderer.StolenVoices);
        public Composition PlayingScore => transport == null ? null : Access(t => t.Renderer.CurrentScore);
        public int SetParameter(string name, double value)
        {
            if (string.IsNullOrWhiteSpace(name) || !double.IsFinite(value)) throw new ArgumentException("Invalid game parameter.");
            inputs[name] = value;
            return transport == null ? 0 : Access(t => t.Renderer.SetParameter(name,value));
        }
        public int Evaluate(string source, ApplyMode mode = ApplyMode.NextCycle) => Access(t => t.Renderer.Evaluate(source,mode));
        public int SetBpm(int bpm) => Access(t => t.Renderer.SetBpm(bpm));
        public int Mute(string id, bool muted = true) => Access(t => { t.Renderer.Mute(id,muted); return t.RenderFrame; });
        public int Unmute(string id) => Mute(id, false);
        public int Solo(string id) => Access(t => { t.Renderer.Solo(id); return t.RenderFrame; });
        public int ClearSolo() => Solo(null);
        public int SetTrackGain(string id,double gain) => Access(t => { t.Renderer.SetTrackGain(id,gain); return t.RenderFrame; });
        public int SetMasterGain(double gain) => Access(t => { t.Renderer.SetMasterGain(gain); return t.RenderFrame; });
        public int Pause()
        {
            if (transport == null) return 0;
            int boundary = Access(t => t.Pause());
#if UNITY_WEBGL && !UNITY_EDITOR
            Nota_Drain(1);
#endif
            Status = Access(t => t.State).ToString();
            return boundary;
        }
        public void Resume()
        {
            if (transport == null) return;
            Access(t => { t.Resume(); return 0; });
#if UNITY_WEBGL && !UNITY_EDITOR
            if (RenderFrame < transport.TotalFrames) Nota_Drain(0);
#endif
        }

        public void Play(string score, int rate, int frames, int seed = 0) => StartScore(score, rate, frames, seed);
        public void PlayLive(string score, int rate = 48000, int seed = 0) => StartScore(score, rate, null, seed);

        void StartScore(string score, int rate, int? frames, int seed)
        {
            if (!isActiveAndEnabled) throw new InvalidOperationException("Enable the player before playback.");
            var composition = ScoreCompiler.Compile(score);
            int voices = Settings ? Settings.Voices : 64, tracks = Settings ? Settings.Tracks : 16;
            var ready = frames.HasValue ? new ScoreRenderer(composition, rate, frames.Value, Samples, seed,voices,tracks)
                : ScoreRenderer.CreateLive(composition, rate, Samples, seed,voices,tracks);
#if UNITY_WEBGL && !UNITY_EDITOR
            if (owner != null) owner.Stop();
            owner = this;
#endif
            foreach (var input in inputs) ready.SetParameter(input.Key, input.Value);
            transport = new ScoreTransport(ready);
            Underruns = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
            capacity = rate / 5;
            Nota_Open(Application.streamingAssetsPath + "/notamorph-pcm.js", rate, capacity);
            Status = "Opening audio";
#else
            if (!output)
            {
                var child = new GameObject("Notamorph audio output");
                child.transform.SetParent(transform,false);
                output = child.AddComponent<NativeAudioOutput>();
            }
            native = new NativePcmStream(transport,Settings ? Settings.NativeReserveFrames : 4096);
            output.SetStream(native,Settings ? Settings.OutputGroup : null);
            Status = "Playing";
#endif
        }

        public void Stop()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (owner == this)
            {
                Nota_Close();
                owner = null;
            }
            transport?.Stop();
#else
            if (output) output.SetStream(null,null);
            native = null;
#endif
            transport = null;
            Status = "Stopped";
        }

        protected void OnDisable() { Stop(); }

#if UNITY_WEBGL && !UNITY_EDITOR
        protected void Update()
        {
            var render = transport;
            if (render == null) return;
            int state = Nota_State();
            if (state < 0) { Stop(); Status = "PCM transport failed"; Debug.LogError(Status); return; }
            render.ObserveOutput(Nota_Consumed(), Nota_Hidden() != 0);
            if (state == 0) return;
            Underruns = Nota_Underruns();
            if (render.RenderFrame == render.TotalFrames)
            {
                if (Nota_Drained() != 0)
                {
                    int finished = render.TotalFrames;
                    Stop();
                    Status = "Finished";
                    Debug.Log($"NOTAMORPH_SCORE_FINISHED frames={finished} underruns={Underruns}");
                }
                return;
            }
            // The transport drains any committed PCM while the page is hidden.
            if (render.State != PlaybackState.Playing) { Status = render.State.ToString(); return; }
            Status = "Playing";
            int free = capacity - (render.RenderFrame - render.AudibleFrame);
            while (render.RenderFrame < render.TotalFrames)
            {
                int frames = Math.Min(Block, render.TotalFrames - render.RenderFrame);
                if (frames > free) return;
                try { render.Renderer.PrepareAhead(frames); }
                catch (Exception error)
                {
                    Stop();
                    Status = "Score scheduling failed: " + error.Message;
                    Debug.LogError(Status);
                    return;
                }
                render.Render(buffer.AsSpan(0, frames * 2));
                if (Nota_Push(buffer, frames) == 0)
                {
                    Stop(); Status = "PCM queue rejected a block"; Debug.LogError(Status); return;
                }
                free -= frames;
            }
            Nota_Drain(1);
        }
#else
        protected void Update()
        {
            if (native == null) return;
            try
            {
                PlaybackState state = native.Control(t => { t.Renderer.PrepareAhead(t.Renderer.SampleRate); return t.State; });
                Underruns = native.Underruns;
                if (state == PlaybackState.Finished) Stop();
                Status = state.ToString();
            }
            catch (Exception e) { Stop(); Status = e.Message; Debug.LogError(e.Message); }
        }
#endif
    }
}
