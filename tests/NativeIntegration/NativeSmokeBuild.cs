using System;
using System.Linq;
using System.Reflection;
using Notamorph.Unity;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;

public static class NativeSmokeBuild
{
    const string Scene = "Assets/Smoke.unity";

    [InitializeOnLoadMethod]
    static void StartWindowCheck()
    {
        const string flag = "-notamorphScoreWindow";
        if (!Environment.GetCommandLineArgs().Contains(flag) || SessionState.GetBool(flag,false)) return;
        double ready = EditorApplication.timeSinceStartup + 2;
        void Start()
        {
            if (EditorApplication.timeSinceStartup < ready || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            SessionState.SetBool(flag,true);
            EditorApplication.update -= Start;
            try { PlayEditor(); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }
        EditorApplication.update += Start;
    }

    public static void PlayEditor()
    {
        Debug.Log("Starting the native smoke scene.");
        // Unity does not expose an AudioMixer asset constructor in its public Editor API.
        var type = TypeCache.GetTypesDerivedFrom<AudioMixer>().Single(t => t.FullName == "UnityEditor.Audio.AudioMixerController");
        const string path = "Assets/Smoke.mixer";
        var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(path);
        if (!mixer)
        {
            type.GetMethod("CreateMixerControllerAtPath",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,
                null,new[]{typeof(string)},null).Invoke(null,new object[]{path});
            mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(path);
        }
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var game = new GameObject("Native smoke",typeof(AudioListener));
        var smoke = game.AddComponent<NativeSmoke>();
        smoke.Mixer = mixer.FindMatchingGroups("Master")[0];
        var player = game.AddComponent<NotamorphPlayer>();
        player.Composition = Asset<NotamorphComposition>("Score");
        player.Composition.Source = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/the-unseen.txt").text;
        player.Settings = Asset<NotamorphAudioSettings>("Settings");
        player.Settings.OutputGroup = smoke.Mixer;
        player.SampleBank = Asset<NotamorphSampleBank>("Bank");
        var wave = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/tap.bytes");
        player.SampleBank.BankName = "kit";
        player.SampleBank.Entries = new[]{
            new NotamorphSampleBank.Entry {Sound="tap",Index=0,WaveBytes=wave},
            new NotamorphSampleBank.Entry {Sound="tap",Index=1,WaveBytes=wave}
        };
        EditorUtility.SetDirty(player.Composition);
        EditorUtility.SetDirty(player.Settings);
        EditorUtility.SetDirty(player.SampleBank);
        AssetDatabase.SaveAssets();
        if (!EditorSceneManager.SaveScene(scene,Scene)) throw new Exception("Could not save native smoke scene.");
        Notamorph.Editor.NotamorphEditorWindow.Open();
        EditorApplication.delayCall += () =>
        {
            try { CheckScoreWindow(); EditorApplication.EnterPlaymode(); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        };
    }

    static void CheckScoreWindow()
    {
        var window = EditorWindow.GetWindow<Notamorph.Editor.NotamorphEditorWindow>();
        if (Application.isBatchMode) return;
        window.Focus();
        Debug.Log("Checking the score window shortcuts.");
        var composition = Asset<NotamorphComposition>("WindowDraft");
        composition.Source = "silence";
        var serialized = new SerializedObject(window);
        serialized.FindProperty("asset").objectReferenceValue = composition;
        serialized.FindProperty("draft").stringValue = "preview: note('d4')._pianoroll()";
        serialized.ApplyModifiedPropertiesWithoutUndo();
        void Shortcut(KeyCode key) => window.SendEvent(new Event {
            type=EventType.KeyDown,keyCode=key,
            modifiers=Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control
        });
        Shortcut(KeyCode.S);
        if (composition.Source != "preview: note('d4')._pianoroll()") throw new Exception("Score window save shortcut failed.");
        var diagnostic = window.GetType().GetField("diagnostic",BindingFlags.NonPublic|BindingFlags.Instance);
        serialized.Update();
        serialized.FindProperty("draft").stringValue = "note('d4').unknown()";
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Shortcut(KeyCode.Return);
        if (!((string)diagnostic.GetValue(window)).Contains("unknown")) throw new Exception("Missing score window diagnostic.");
        serialized.Update();
        serialized.FindProperty("draft").stringValue = composition.Source;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Shortcut(KeyCode.Return);
        if ((string)diagnostic.GetValue(window) != "") throw new Exception("Corrected draft failed to evaluate.");
        Debug.Log("NOTAMORPH_SCORE_WINDOW_OK");
    }

    static T Asset<T>(string name) where T : ScriptableObject
    {
        string path = "Assets/"+name+".asset";
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!asset)
        {
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset,path);
        }
        return asset;
    }

    public static void Mono() => Build(ScriptingImplementation.Mono2x);
    public static void Il2cpp() => Build(ScriptingImplementation.IL2CPP);

    public static void Windows() => Build(ScriptingImplementation.Mono2x,BuildTarget.StandaloneWindows64,"Builds/Windows/NativeSmoke.exe");
    public static void Linux() => Build(ScriptingImplementation.Mono2x,BuildTarget.StandaloneLinux64,"Builds/Linux/NativeSmoke.x86_64");
    static void Build(ScriptingImplementation backend) => Build(backend,BuildTarget.StandaloneOSX,"Builds/"+backend+"/NativeSmoke.app");

    static void Build(ScriptingImplementation backend,BuildTarget target,string output)
    {
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone,backend);
        var report = BuildPipeline.BuildPlayer(new[]{Scene},output,target,BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("Native build failed.");
    }
}
