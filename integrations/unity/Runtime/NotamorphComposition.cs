using UnityEngine;

namespace Notamorph.Unity
{
    [CreateAssetMenu(menuName="Notamorph/Composition")]
    public sealed class NotamorphComposition : ScriptableObject
    {
        [TextArea(6,32)] public string Source = "drone: note('d2').s('sine').gain(0.2)";
    }
}
