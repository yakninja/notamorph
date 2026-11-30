using System;
using System.Collections.Generic;
using UnityEngine;
using Notamorph.Samples;

namespace Notamorph.Unity
{
    [CreateAssetMenu(menuName="Notamorph/Sample bank")]
    public sealed class NotamorphSampleBank : ScriptableObject
    {
        [Serializable] public struct Entry { public string Sound; [Min(0)] public int Index; public TextAsset WaveBytes; }
        public string BankName;
        public Entry[] Entries = Array.Empty<Entry>();

        public void Preload(Dictionary<string,WaveSample> destination)
        {
            var decoded = new Dictionary<TextAsset,WaveSample>();
            var staged = new Dictionary<string,WaveSample>(StringComparer.Ordinal);
            foreach (var entry in Entries)
            {
                if (!entry.WaveBytes || string.IsNullOrWhiteSpace(entry.Sound) || entry.Index < 0)
                    throw new ArgumentException("Invalid sample bank entry.");
                if (!decoded.TryGetValue(entry.WaveBytes,out var sample))
                    decoded.Add(entry.WaveBytes,sample = WaveSample.Decode(entry.WaveBytes.bytes));
                string prefix = string.IsNullOrEmpty(BankName) ? "" : BankName + "/";
                staged.Add(prefix + entry.Sound + ":" + entry.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),sample);
            }
            foreach (var entry in staged) destination[entry.Key] = entry.Value;
        }
    }
}
