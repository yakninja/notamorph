using System;
using System.IO;
using System.Threading;
using Notamorph.Unity;
using UnityEngine;
using UnityEngine.Audio;

public sealed class NativeSmoke : MonoBehaviour
{
    public AudioMixerGroup Mixer;
    NotamorphPlayer player;
    NativeSmokeTap tap;
    int phase, boundary, beforeReset;
    float start;
    bool done;
    string routeState;
    int signalAtChange;
    int lastPhysicalFrame;

    void DeviceChanged(bool deviceChanged)
    {
        Debug.Log($"NOTAMORPH_CONFIGURATION deviceChanged={deviceChanged} rate={AudioSettings.outputSampleRate} frame={player.AudibleFrame}");
    }
    void OnDestroy() => AudioSettings.OnAudioConfigurationChanged -= DeviceChanged;

    void Start()
    {
        try
        {
            Application.runInBackground = true;
            string[] args = Environment.GetCommandLineArgs();
            int routeArgument = Array.IndexOf(args, "-notamorph-route-state");
            if (routeArgument >= 0) routeState = args[routeArgument + 1];
            tap = gameObject.AddComponent<NativeSmokeTap>();
            player = GetComponent<NotamorphPlayer>();
            if (!ReferenceEquals(player.Samples["kit/tap:0"],player.Samples["kit/tap:1"]))
                throw new Exception("Bank preload did not reuse the WAV.");
            if (routeState != null) AudioSettings.OnAudioConfigurationChanged += DeviceChanged;
            player.Play();
            var output = player.GetComponentInChildren<NativeAudioOutput>();
            if (!Mixer || output.GetComponent<AudioSource>().outputAudioMixerGroup != Mixer)
                throw new Exception("Mixer routing failed.");
            start = Time.realtimeSinceStartup;
        }
        catch (Exception e) { Finish(e.ToString()); }
    }

    void Update()
    {
        if (done) return;
        try
        {
            if (Time.realtimeSinceStartup-start > (routeState != null ? 100 : 35))
                throw new Exception($"Timed out at phase {phase}, frame {player.AudibleFrame}, status {player.Status}, callbacks {tap.Callbacks}.");
            if (routeState != null) { CheckPhysicalSwitch(); return; }
            switch (phase)
            {
                case 0:
                    if (player.AudibleFrame < 24000 || !tap.HasSignal) return;
                    boundary = player.Pause();
                    phase++;
                    break;
                case 1:
                    if (player.Status != "Paused") return;
                    if (player.AudibleFrame != boundary) throw new Exception("Pause failed to drain.");
                    player.Resume();
                    player.SetMasterGain(0.7);
                    player.Evaluate("a: n('0 2 4').scale('d3:dorian').s('square').gain(0.15)");
                    phase++;
                    break;
                case 2:
                    if (player.AudibleFrame < boundary+12000) return;
                    beforeReset = player.AudibleFrame;
                    if (!AudioSettings.Reset(AudioSettings.GetConfiguration())) throw new Exception("Audio reset rejected.");
                    phase++;
                    break;
                case 3:
                    if (player.AudibleFrame < beforeReset+24000 || player.PlayingScore.Tracks[0].Id != "a") return;
                    if (player.Underruns != 0) throw new Exception("Native PCM underrun.");
                    player.Play("stack(s('cp oh perc sd'), s('tap:1').bank('kit').speed(-1).loop(true))",48000,12000);
                    phase++;
                    break;
                case 4:
                    if (player.Status != "Finished") return;
                    player.Stop();
                    if (player.AudibleFrame != 0) throw new Exception("Stop failed.");
                    Finish(null);
                    break;
            }
        }
        catch (Exception e) { Finish(e.ToString()); }
    }

    void CheckPhysicalSwitch()
    {
        int frame = player.AudibleFrame;
        if (frame < lastPhysicalFrame) throw new Exception("Transport moved backwards during route change.");
        lastPhysicalFrame = frame;
        if (phase == 0)
        {
            if (!tap.HasSignal || frame < 24000) return;
            Debug.Log($"NOTAMORPH_ROUTE_READY frame={frame} rate={AudioSettings.outputSampleRate}");
            phase++;
            return;
        }
        if (phase == 1 || phase == 3)
        {
            string expected = phase == 1 ? "switched" : "restored";
            if (!File.Exists(routeState) || File.ReadAllText(routeState) != expected) return;
            beforeReset = frame;
            signalAtChange = tap.SignalBuffers;
            Debug.Log($"NOTAMORPH_ROUTE_OBSERVED {expected} frame={frame} signalBuffers={signalAtChange} rate={AudioSettings.outputSampleRate}");
            phase++;
            return;
        }
        if (frame < beforeReset + 24000 || tap.SignalBuffers <= signalAtChange || AudioSettings.outputSampleRate <= 0) return;
        if (phase == 2)
        {
            Debug.Log($"NOTAMORPH_ROUTE_CHANGED frame={frame} rate={AudioSettings.outputSampleRate}");
            phase++;
            return;
        }
        Debug.Log($"NOTAMORPH_ROUTE_RESTORED frame={frame} rate={AudioSettings.outputSampleRate}");
        Finish(player.Underruns == 0 ? null : "Underrun after physical device switch.");
    }

    void Finish(string error)
    {
        done = true;
        if (error == null) Debug.Log("NOTAMORPH_NATIVE_OK callbacks="+tap.Callbacks+" resetFrame="+beforeReset);
        else Debug.LogError(error);
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(error == null ? 0 : 1);
#else
        Application.Quit(error == null ? 0 : 1);
#endif
    }
}

public sealed class NativeSmokeTap : MonoBehaviour
{
    int signal, callbacks;
    public int Callbacks => Volatile.Read(ref callbacks);
    public int SignalBuffers => Volatile.Read(ref signal);
    public bool HasSignal => SignalBuffers != 0;
    void OnAudioFilterRead(float[] data,int channels)
    {
        Interlocked.Increment(ref callbacks);
        for (int i=0; i<data.Length; i++)
            if (Math.Abs(data[i]) > 0.00001f) { Interlocked.Increment(ref signal); break; }
        Array.Clear(data,0,data.Length);
    }
}
