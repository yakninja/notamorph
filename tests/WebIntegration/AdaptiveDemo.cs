using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Notamorph.Core;
using Notamorph.Dsp;
using Notamorph.Unity;
using UnityEngine;
using UnityEngine.Scripting;

public sealed class AdaptiveDemo : MonoBehaviour
{
    [DllImport("__Internal")] static extern void Demo_State(string state, int audible, int rendered, double cycle, double renderCycle, double bpm, int underruns);
    [DllImport("__Internal")] static extern void Demo_Result(string command, int frame, string error);
    NotamorphPlayer player;
    ApplyMode quantize = ApplyMode.NextCycle;
    float nextReport;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create() => new GameObject("AdaptiveDemo").AddComponent<AdaptiveDemo>();
    void Awake() => player = gameObject.AddComponent<NotamorphPlayer>();
    static double Number(MusicalTime t) => (double)t.Numerator / t.Denominator;
    void Update()
    {
        if (Time.unscaledTime < nextReport) return;
        nextReport = Time.unscaledTime + 0.2f;
        Demo_State(player.Status, player.AudibleFrame, player.RenderFrame, Number(player.CurrentCycle),
            Number(player.RenderCycle), player.CurrentBpm, player.Underruns);
    }
    void Run(string name, Func<int> command)
    {
        try { Demo_Result(name, command(), ""); }
        catch (Exception e) { Demo_Result(name, -1, e.Message); }
    }

    [Preserve] public void PlaySource(string text) => Run("Play", () => { player.PlayLive(text); return 0; });
    [Preserve] public void ApplySource(string text) => Run("Apply", () => player.Evaluate(text, quantize));
    [Preserve] public void Quantize(string mode) => quantize = (ApplyMode)Enum.Parse(typeof(ApplyMode), mode);
    [Preserve] public void Danger(string value) => Run("Danger", () => player.SetParameter("danger", double.Parse(value, CultureInfo.InvariantCulture)));
    [Preserve] public void Tempo(string value) => Run("Tempo", () => player.SetBpm(int.Parse(value, CultureInfo.InvariantCulture)));
    [Preserve] public void PauseMusic() => Run("Pause", player.Pause);
    [Preserve] public void ResumeMusic() => Run("Resume", () => { player.Resume(); return player.RenderFrame; });
    [Preserve] public void StopMusic() => Run("Stop", () => { player.Stop(); return 0; });
    [Preserve] public void MuteTrack(string id) => Run("Mute", () => player.Mute(id));
    [Preserve] public void UnmuteTrack(string id) => Run("Unmute", () => player.Unmute(id));
    [Preserve] public void SoloTrack(string id) => Run("Solo", () => player.Solo(id));
    [Preserve] public void ClearSoloTrack() => Run("Clear solo", player.ClearSolo);
}
