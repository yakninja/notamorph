using UnityEditor;
using UnityEditor.Build;

namespace Notamorph.Editor
{
    internal sealed class WebScoreAssets : BuildPlayerProcessor
    {
        public override void PrepareForBuild(BuildPlayerContext context)
        {
            if (context.BuildPlayerOptions.target == BuildTarget.WebGL)
                context.AddAdditionalPathToStreamingAssets(
                    "Packages/com.notamorph.audio/Runtime/Plugins/notamorph-pcm.txt", "notamorph-pcm.js");
        }
    }
}
