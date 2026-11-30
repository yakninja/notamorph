using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Unity;
using UnityEngine;
using UnityEngine.Scripting;

// Compiled only in the release acceptance host. Time the packaged player's actual Update.
public sealed class ReleasePlayer : NotamorphPlayer
{
    [DllImport("__Internal")] static extern double Bench_AllocatedBytes();
    [DllImport("__Internal")] static extern int Bench_FrameRate(int fps);
    [DllImport("__Internal")] static extern int Bench_DisplayRate(int fps);
    [DllImport("__Internal")] static extern void Bench_Frame(double ms, int rendered, double bytes);
    [DllImport("__Internal")] static extern void Bench_Memory(int objects, double managed, double unityBytes, int voices);
    [DllImport("__Internal")] static extern void Bench_Block(double ms, double bytes);
    [DllImport("__Internal")] static extern void Bench_AllocationControl(double bytes);
    static double Ms(long start) => (Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
    Transform[] obstacles;

    void Start()
    {
        var camera = new GameObject("Acceptance camera").AddComponent<Camera>();
        camera.transform.position = new Vector3(0,0,-12);
        camera.orthographic = true;
        obstacles = new Transform[24];
        for (int i=0;i<obstacles.Length;i++)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.position = new Vector3(i%6-2.5f,i/6-1.5f,0);
            obstacles[i] = cube.transform;
        }
    }

    new void Update()
    {
        foreach (var obstacle in obstacles) obstacle.Rotate(0,Time.deltaTime*24,0);
        int before = RenderFrame;
        double initialBytes = Bench_AllocatedBytes();
        long tick = Stopwatch.GetTimestamp();
        base.Update();
        double elapsed = Ms(tick);
        Bench_Frame(elapsed,RenderFrame-before,Bench_AllocatedBytes()-initialBytes);
    }

    [Preserve] public void FrameRate(string fps)
    {
        const string displayPrefix = "display-";
        bool display = fps.StartsWith(displayPrefix, StringComparison.Ordinal);
        int target = int.Parse(display ? fps.Substring(displayPrefix.Length) : fps);
        // In display mode the benchmark schedules each Unity frame against rAF.
        // A second divisor here would halve a requested 30 FPS on a 60 Hz display.
        QualitySettings.vSyncCount = display ? 1 : 0;
        Application.targetFrameRate = display ? -1 : target;
        int status = display ? Bench_DisplayRate(target) : Bench_FrameRate(target);
        if (status != 0) throw new InvalidOperationException("Web main loop is unavailable.");
    }
    [Preserve] public void Snapshot()
    {
        GC.Collect();
        long managed = GC.GetTotalMemory(false);
        Bench_Memory(Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Length,managed,
            UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),ActiveVoices);
    }
    [Preserve] public void ProfileBlocks(string source)
    {
        var renderer = new ScoreRenderer(ScoreCompiler.Compile(source),48000,48000*54);
        var buffer = new float[4096];
        renderer.Render(buffer);
        double before = Bench_AllocatedBytes();
        var control = new byte[4096];
        Bench_AllocationControl(Bench_AllocatedBytes()-before);
        GC.KeepAlive(control);
        while (renderer.TotalFrames-renderer.Position >= 2048)
        {
            before = Bench_AllocatedBytes();
            long tick = Stopwatch.GetTimestamp();
            renderer.Render(buffer);
            double elapsed = Ms(tick);
            Bench_Block(elapsed,Bench_AllocatedBytes()-before);
        }
    }
}
