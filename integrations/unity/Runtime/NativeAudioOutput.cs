#if !UNITY_WEBGL || UNITY_EDITOR
using System;
using System.Threading;
using Notamorph.Runtime;
using UnityEngine;
using UnityEngine.Audio;

namespace Notamorph.Unity
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class NativeAudioOutput : MonoBehaviour
    {
        // One-slot coalescing command queue. Each command fully specifies the desired stream and device rate.
        sealed class OutputCommand
        {
            public readonly NativePcmStream Stream;
            public readonly int Rate;
            public OutputCommand(NativePcmStream stream,int rate) { Stream=stream; Rate=rate; }
        }
        OutputCommand pending, current;
        NativePcmStream desired;
        AudioSource source;
        AudioClip carrier;
        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false; source.loop = true; source.spatialBlend = 0;
        }
        void OnEnable() => AudioSettings.OnAudioConfigurationChanged += DeviceChanged;
        void OnDisable() => AudioSettings.OnAudioConfigurationChanged -= DeviceChanged;
        void OnDestroy() { if (carrier != null) Destroy(carrier); }

        public void SetStream(NativePcmStream stream, AudioMixerGroup group)
        {
            desired = stream;
            source.outputAudioMixerGroup = group;
            Reconfigure(false);
        }
        void DeviceChanged(bool changed) => Reconfigure(true);
        void Reconfigure(bool rebuildClip)
        {
            int rate = AudioSettings.outputSampleRate;
            Interlocked.Exchange(ref pending,new OutputCommand(desired,rate));
            if (desired == null || rate <= 0) { source.Stop(); return; }
            if (carrier == null || rebuildClip || carrier.frequency != rate)
            {
                source.Stop();
                if (carrier != null) Destroy(carrier);
                carrier = AudioClip.Create("Notamorph output",1024,2,rate,false);
                source.clip = carrier;
            }
            if (!source.isPlaying) source.Play();
        }
        void OnAudioFilterRead(float[] data,int channels)
        {
            var command = Interlocked.Exchange(ref pending,null);
            if (command != null) current = command;
            if (current?.Stream == null) Array.Clear(data,0,data.Length);
            else current.Stream.Read(data,channels,current.Rate);
        }
    }
}
#endif
