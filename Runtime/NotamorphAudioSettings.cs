using UnityEngine;
using UnityEngine.Audio;

namespace Notamorph.Unity
{
    [CreateAssetMenu(menuName="Notamorph/Audio settings")]
    public sealed class NotamorphAudioSettings : ScriptableObject
    {
        [Range(2,16384)] public int NativeReserveFrames = 4096;
        [Min(1)] public int Voices = 64;
        [Min(1)] public int Tracks = 16;
        public AudioMixerGroup OutputGroup;
    }
}
