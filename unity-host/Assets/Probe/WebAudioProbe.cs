using System;
using UnityEngine;

namespace Notamorph.Probe
{
    public sealed class WebAudioProbe : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        readonly WorkletProbe worklet = new WorkletProbe();
        bool useWorklet = true;
        bool workletSelected;
#endif
        const double LeadSeconds = 0.12;
        const double HorizonSeconds = 0.20;
        const int Block = ProbeSignal.BlockFrames;
        enum State { Idle, Playing, Draining, Paused, Finished, Failed }

        sealed class Slot
        {
            public AudioSource Source;
            public AudioClip Clip;
            public float[] Pcm;
            public double BusyUntil;
        }

        readonly Slot[] slots = new Slot[8];
        State state;
        int rate = 48000;
        long next, end, originFrame;
        int clipFrames, underruns, uploads;
        double originTime;
        float gain = 1;
        string status = "Ready";
        bool autoResume;
        double NextTime => originTime + (double)(next - originFrame) / rate;

        void Awake()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            for (int i = 0; i < slots.Length; i++)
            {
                var source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0;
                slots[i] = new Slot { Source = source };
            }
        }

        // String entry points also allow a browser test to drive this exact player.
        public void StartProbe(string mode)
        {
            StopProbe();
#if UNITY_WEBGL && !UNITY_EDITOR
            workletSelected = mode.StartsWith("pcm-", StringComparison.Ordinal);
            if (workletSelected)
            {
                worklet.Start(mode.Substring(4), rate);
                return;
            }
#endif
            clipFrames = mode == "baseline" ? rate * 8 : Block;
            end = mode == "single" ? Block : mode == "baseline" || mode == "short" ? rate * 8L : rate * 600L;
            next = 0;
            gain = 1;
            underruns = uploads = 0;
            state = State.Playing;
            EnsureClip(slots[0], (int)Math.Min(end, clipFrames));
            ProbeSignal.Fill(slots[0].Pcm, 0, rate, gain);
            // A long baseline can take longer to generate than the initial scheduling lead.
            // Upload before choosing the origin so initialization cannot truncate its start.
            if (!Upload(slots[0])) return;
            Rebase();
            Schedule(slots[0]);
            Log("start " + mode + " SetData=true clipHz=" + slots[0].Clip.frequency + " deviceHz=" + AudioSettings.outputSampleRate);
            Pump();
        }

        public void StopProbe()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (workletSelected) worklet.Stop();
            workletSelected = false;
#endif
            foreach (var slot in slots)
            {
                slot.Source.Stop();
                slot.BusyUntil = 0;
            }
            next = end = originFrame = 0;
            autoResume = false;
            state = State.Idle;
        }

        public void PauseProbe()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (workletSelected) { worklet.Pause(); return; }
#endif
            if (state != State.Playing) return;
            state = State.Draining;
            Log("pause boundary=" + next);
        }

        public void ResumeProbe()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (workletSelected) { worklet.Resume(); return; }
#endif
            if (state != State.Paused) return;
            Rebase();
            state = State.Playing;
            Log("resume frame=" + next);
            Pump();
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && state == State.Playing)
            {
                autoResume = true;
                PauseProbe();
            }
            else if (focused && autoResume)
            {
                autoResume = false;
                // On a suspended DSP clock, already committed clips still own their
                // original frame range. Let them finish before scheduling new PCM.
                if (state == State.Draining && AudioSettings.dspTime < NextTime)
                    state = State.Playing;
                else
                {
                    Pump();
                    ResumeProbe();
                }
            }
        }

        public void ToggleGain()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (workletSelected) { worklet.ToggleGain(); return; }
#endif
            gain = gain == 1 ? 0.5f : 1;
            Log("gain=" + gain + " firstFrame=" + next);
        }

        public void SetRate(string hz)
        {
            if (state == State.Playing || state == State.Draining || state == State.Paused) return;
            if (hz == "44100" || hz == "48000") rate = int.Parse(hz);
        }

        public void SetFps(string fps)
        {
            if (fps == "30" || fps == "60") Application.targetFrameRate = int.Parse(fps);
        }

        public void Stall()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!workletSelected && state != State.Playing) return;
#else
            if (state != State.Playing) return;
#endif
            Log("injected 400 ms main-thread stall");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 400) { }
        }

        void Rebase()
        {
            originTime = AudioSettings.dspTime + LeadSeconds;
            originFrame = next;
        }

        void Update()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (workletSelected) { worklet.Pump(); return; }
#endif
            Pump();
        }

        void OnDestroy()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            worklet.Close();
#endif
        }

        void StartFromUi(string mode)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (useWorklet && mode != "baseline") mode = "pcm-" + mode;
#endif
            StartProbe(mode);
        }

        void Pump()
        {
            if (state != State.Playing && state != State.Draining) return;
            double now = AudioSettings.dspTime;
            if (next >= end || state == State.Draining)
            {
                if (now >= NextTime)
                {
                    state = next >= end ? State.Finished : State.Paused;
                    Log(state + " frame=" + next + " underruns=" + underruns + " uploads=" + uploads);
                }
                return;
            }
            if (NextTime <= now)
            {
                underruns++;
                Log("underrun frame=" + next);
                Rebase();
            }
            while (next < end && NextTime < now + HorizonSeconds)
            {
                Slot free = null;
                foreach (var slot in slots)
                {
                    if (slot.BusyUntil <= now && !slot.Source.isPlaying)
                    {
                        free = slot;
                        break;
                    }
                }
                if (free == null) return;
                EnsureClip(free, (int)Math.Min(clipFrames, end - next));
                ProbeSignal.Fill(free.Pcm, next, rate, gain);
                if (!Upload(free)) return;
                Schedule(free);
            }
        }

        void EnsureClip(Slot slot, int frames)
        {
            if (slot.Clip && slot.Clip.samples == frames && slot.Clip.frequency == rate) return;
            slot.Source.clip = null;
            if (slot.Clip) Destroy(slot.Clip);
            slot.Clip = AudioClip.Create("Probe PCM", frames, 2, rate, false);
            slot.Pcm = new float[frames * 2];
            slot.Source.clip = slot.Clip;
        }

        bool Upload(Slot slot)
        {
            if (slot.Clip && slot.Clip.SetData(slot.Pcm, 0))
            {
                uploads++;
                return true;
            }
            StopProbe();
            state = State.Failed;
            Log("SetData failed");
            return false;
        }

        void Schedule(Slot slot)
        {
            slot.Source.PlayScheduled(NextTime);
            next += slot.Pcm.Length / 2;
            slot.BusyUntil = NextTime;
        }

        void Log(string message)
        {
            status = message;
            Debug.Log(FormattableString.Invariant($"PROBE {message} dsp={AudioSettings.dspTime:F6} realtime={Time.realtimeSinceStartupAsDouble:F6}"));
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(20, 20, 740, 500), GUI.skin.box);
            GUILayout.Label("Notamorph stereo output probe");
#if UNITY_WEBGL && !UNITY_EDITOR
            useWorklet = GUILayout.Toggle(useWorklet, "Use AudioWorklet for blocks");
            if (workletSelected)
                GUILayout.Label($"Worklet {worklet.Status}    Read {worklet.Audible}    Queued {worklet.Committed - worklet.Audible}    Underruns {worklet.Underruns}");
#endif
            GUILayout.Label($"State {state}    Rate {rate} Hz    Target {Application.targetFrameRate} FPS");
            GUILayout.Label($"DSP {AudioSettings.dspTime:F3} s    Committed frames {next}    Underruns {underruns}");
            GUILayout.Label(status);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Single clip")) StartFromUi("single");
            if (GUILayout.Button("8 s baseline")) StartFromUi("baseline");
            if (GUILayout.Button("8 s blocks")) StartFromUi("short");
            if (GUILayout.Button("10 min blocks")) StartFromUi("run");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Pause")) PauseProbe();
            if (GUILayout.Button("Resume")) ResumeProbe();
            if (GUILayout.Button("Stop")) StopProbe();
            if (GUILayout.Button("Toggle gain")) ToggleGain();
            if (GUILayout.Button("400 ms stall")) Stall();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("44.1 kHz")) SetRate("44100");
            if (GUILayout.Button("48 kHz")) SetRate("48000");
            if (GUILayout.Button("30 FPS")) SetFps("30");
            if (GUILayout.Button("60 FPS")) SetFps("60");
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
