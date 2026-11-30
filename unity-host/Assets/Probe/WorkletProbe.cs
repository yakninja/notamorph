#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Notamorph.Probe
{
    // Probe controller. The transport owns only bounded PCM delivery and its read cursor.
    internal sealed class WorkletProbe
    {
        [DllImport("__Internal")] static extern void Nota_Open(string url, int rate, int capacity);
        [DllImport("__Internal")] static extern void Nota_Reset();
        [DllImport("__Internal")] static extern int Nota_State();
        [DllImport("__Internal")] static extern int Nota_Push(float[] pcm, int frames);
        [DllImport("__Internal")] static extern void Nota_Drain(int drain);
        [DllImport("__Internal")] static extern int Nota_Consumed();
        [DllImport("__Internal")] static extern int Nota_Underruns();
        [DllImport("__Internal")] static extern int Nota_Drained();
        [DllImport("__Internal")] static extern int Nota_Hidden();
        [DllImport("__Internal")] static extern void Nota_Close();

        const int Block = ProbeSignal.BlockFrames;
        readonly float[] pcm = new float[Block * 2];
        int rate, total, capacity, next;
        bool active, draining, userPaused, hidden;
        float gain;
        public string Status { get; private set; } = "Ready";
        public bool Active => active;
        public int Committed => next;
        public int Audible => Nota_Consumed();
        public int Underruns => Nota_Underruns();

        public void Start(string mode, int sourceRate)
        {
            if (rate != sourceRate || Nota_State() < 0)
            {
                rate = sourceRate;
                capacity = rate / 5;
                Nota_Open(Application.streamingAssetsPath + "/notamorph-pcm.js", rate, capacity);
            }
            else Nota_Reset();
            total = mode == "single" ? Block : mode == "run" ? rate * 600 : rate * 8;
            active = true;
            draining = userPaused = hidden = false;
            gain = 1;
            next = 0;
            Log("start " + mode + " clipHz=" + rate);
            Pump();
        }

        public void Pause() { userPaused = true; Pump(); }
        public void Resume() { userPaused = false; Pump(); }
        public void ToggleGain()
        {
            gain = gain == 1 ? 0.5f : 1;
            Log("gain=" + gain + " firstFrame=" + next);
        }

        public void Stop()
        {
            if (rate != 0) Nota_Reset();
            active = draining = userPaused = false;
            next = 0;
            Status = "Stopped";
        }

        public void Close()
        {
            if (rate != 0) Nota_Close();
            rate = 0;
        }

        public void Pump()
        {
            if (!active) return;
            int state = Nota_State();
            if (state < 0) { active = false; Log("failed to open or deliver PCM"); return; }
            if (state == 0) { Status = "Opening audio — click to enable"; return; }
            hidden = Nota_Hidden() != 0;
            bool hold = userPaused || hidden || next == total;
            if (hold != draining)
            {
                draining = hold;
                Nota_Drain(hold ? 1 : 0);
                if (hold && next < total) Log("pause boundary=" + next);
                if (!hold) Log("resume frame=" + next);
            }
            if (hold)
            {
                if (Nota_Drained() != 0)
                {
                    if (next == total)
                    {
                        active = false;
                        Log("Finished frame=" + next + " underruns=" + Underruns);
                    }
                    else Status = "Paused at frame " + next;
                }
                return;
            }
            int free = capacity - (next - Audible);
            while (next < total)
            {
                int frames = Mathf.Min(Block, total - next);
                if (free < frames) break;
                ProbeSignal.Fill(pcm, next, rate, gain);
                if (Nota_Push(pcm, frames) == 0) break;
                next += frames;
                free -= frames;
            }
            Status = "Playing";
            if (next == total)
            {
                draining = true;
                Nota_Drain(1);
            }
        }

        void Log(string message)
        {
            Status = message;
            Debug.Log(FormattableString.Invariant($"PROBE worklet {message} realtime={Time.realtimeSinceStartupAsDouble:F6}"));
        }
    }
}
#endif
