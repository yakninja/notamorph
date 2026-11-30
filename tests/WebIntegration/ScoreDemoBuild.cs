using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ScoreDemoBuild
{
    public static void Build()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var demo = new GameObject("ScoreDemo").AddComponent<ScoreDemo>();
        demo.AstralTemple = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/astral-temple.txt");
        demo.NightDrive = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/night-drive.txt");
        demo.TheUnseen = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/the-unseen.txt");
        demo.Undertow = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/undertow.txt");
        const string path = "Assets/Scenes/ScoreDemo.unity";
        if (!demo.Undertow || !demo.TheUnseen || !EditorSceneManager.SaveScene(scene, path)) throw new InvalidOperationException("Missing demo score or scene.");
        PlayerSettings.productName = "Notamorph";
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
        PlayerSettings.WebGL.template = "APPLICATION:Minimal";
        var report = BuildPipeline.BuildPlayer(new[] { path }, "Builds/Web", BuildTarget.WebGL, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Web build failed.");
    }
}
