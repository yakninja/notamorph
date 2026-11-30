using UnityEngine;

namespace Notamorph.Unity
{
    [CreateAssetMenu(menuName="Notamorph/Game parameter")]
    public sealed class NotamorphParameter : ScriptableObject
    {
        public string ParameterName = "danger";
        public float Minimum, Maximum = 1, Initial;
    }
}
