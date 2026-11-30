using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Notamorph.Core;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Unity;
using UnityEditor;
using UnityEngine;

namespace Notamorph.Editor
{
    public sealed class NotamorphEditorWindow : EditorWindow
    {
        [SerializeField] string draft = "drone: note('d2').s('sine').gain(0.2)._pianoroll()";
        [SerializeField] NotamorphComposition asset;
        NotamorphPlayer player;
        string diagnostic = "", highlighted, highlightedSource, solo;
        int bpm = 72;
        float volume = 1;
        Vector2 scroll, page;
        readonly HashSet<string> muted = new HashSet<string>();
        readonly Dictionary<string,float> values = new Dictionary<string,float>();
        double nextRefresh;
        static readonly Regex Tokens = new Regex(@"//[^\n]*|/\*[\s\S]*?\*/|'(?:\\.|[^'\\])*'|""(?:\\.|[^""\\])*""|\b(?:let|true|false)\b|\b\d+(?:\.\d+)?\b");
        [MenuItem("Window/Audio/Notamorph")]
        public static void Open() => GetWindow<NotamorphEditorWindow>("Notamorph");
        void OnInspectorUpdate() { if (EditorApplication.isPlaying) Repaint(); }

        void Action(System.Action action)
        {
            try { action(); diagnostic = ""; }
            catch (Exception e) { diagnostic = e.Message; }
        }
        void Evaluate()
        {
            if (!EditorApplication.isPlaying) { ScoreCompiler.Compile(draft); return; }
            if (!player || player.PlayingScore == null) StartDraft();
            else player.Evaluate(draft,ApplyMode.NextCycle);
        }
        void StartDraft()
        {
            if (!player) player = new GameObject("Notamorph player").AddComponent<NotamorphPlayer>();
            player.PlayLive(draft);
            player.SetMasterGain(volume);
            muted.Clear();
            solo = null;
        }
        void Save()
        {
            if (!asset)
            {
                string path = EditorUtility.SaveFilePanelInProject("Save composition","Score","asset","Choose the composition asset.");
                if (string.IsNullOrEmpty(path)) return;
                asset = CreateInstance<NotamorphComposition>();
                AssetDatabase.CreateAsset(asset,path);
            }
            Undo.RecordObject(asset,"Save Notamorph score"); asset.Source = draft;
            EditorUtility.SetDirty(asset); AssetDatabase.SaveAssets();
        }
        void ToggleComments()
        {
            var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor),GUIUtility.keyboardControl);
            int from = Mathf.Clamp(Math.Min(editor.cursorIndex,editor.selectIndex),0,draft.Length);
            int to = Mathf.Clamp(Math.Max(editor.cursorIndex,editor.selectIndex),0,draft.Length);
            int start = from == 0 ? 0 : draft.LastIndexOf('\n',from-1)+1;
            int end = draft.IndexOf('\n',Math.Max(from,to-1));
            if (end < 0) end = draft.Length;
            var lines = draft.Substring(start,end-start).Split('\n');
            bool remove = lines.All(l => l.TrimStart().StartsWith("//",StringComparison.Ordinal));
            for (int i=0;i<lines.Length;i++) lines[i] = remove ? lines[i].Remove(lines[i].IndexOf("//",StringComparison.Ordinal),2) : "//"+lines[i];
            Undo.RecordObject(this,"Toggle comments");
            string changed = string.Join("\n",lines);
            draft = draft.Substring(0,start)+changed+draft.Substring(end);
            editor.text = draft; editor.selectIndex = start; editor.cursorIndex = start+changed.Length;
        }
        void Shortcuts()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || !(Application.platform == RuntimePlatform.OSXEditor ? e.command : e.control)) return;
            switch (e.keyCode)
            {
                case KeyCode.Return: case KeyCode.KeypadEnter: Action(Evaluate); break;
                case KeyCode.Period: if (player) player.Stop(); break;
                case KeyCode.S: Action(Save); break;
                case KeyCode.Slash: if (GUI.GetNameOfFocusedControl() != "score") return; ToggleComments(); break;
                case KeyCode.Z:
                    if (GUI.GetNameOfFocusedControl() != "score") return;
                    if (e.shift) Undo.PerformRedo(); else Undo.PerformUndo();
                    GUI.FocusControl(null); break;
                default: return;
            }
            e.Use();
        }

        void OnGUI()
        {
            Shortcuts();
            page = EditorGUILayout.BeginScrollView(page);
            var nextAsset = (NotamorphComposition)EditorGUILayout.ObjectField("Composition",asset,typeof(NotamorphComposition),false);
            if (nextAsset != asset) { asset = nextAsset; if (asset) draft = asset.Source; }
            if (!player && Application.isPlaying) player = UnityEngine.Object.FindFirstObjectByType<NotamorphPlayer>();
            player = (NotamorphPlayer)EditorGUILayout.ObjectField("Player",player,typeof(NotamorphPlayer),true);
            SourceEditor();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!Application.isPlaying))
                {
                    if (GUILayout.Button("Play")) Action(StartDraft);
                    if (GUILayout.Button("Stop") && player) player.Stop();
                }
                if (GUILayout.Button("Evaluate")) Action(Evaluate);
                if (GUILayout.Button("Save")) Action(Save);
            }
            if (diagnostic.Length > 0) EditorGUILayout.HelpBox(diagnostic,MessageType.Error);
            if (player && Application.isPlaying)
            {
                EditorGUILayout.LabelField(player.Status,$"Cycle {(double)player.CurrentCycle.Numerator/player.CurrentCycle.Denominator:F3}   {player.CurrentBpm:F1} BPM");
                EditorGUILayout.LabelField("Voices",$"{player.ActiveVoices} active   {player.StolenVoices} stolen");
                EditorGUILayout.LabelField("PCM queue",$"{player.RenderFrame} rendered   {player.RenderFrame-player.AudibleFrame} queued   {player.Underruns} underruns");
                var score = player.PlayingScore;
                if (score != null) Controls(score);
            }
            EditorGUILayout.EndScrollView();
        }

        static string Escape(string s) => s.Replace("<","<\u200b");
        void SourceEditor()
        {
            if (highlightedSource != draft)
            {
                highlightedSource = draft;
                highlighted = Tokens.Replace(Escape(draft), m =>
                {
                    string color = m.Value[0]=='/' ? "#83a895" : char.IsDigit(m.Value[0]) ? "#dfac74" : "#7cadd7";
                    return "<color="+color+">"+m.Value+"</color>";
                });
            }
            var textStyle = new GUIStyle(EditorStyles.textArea) { wordWrap=false, richText=false };
            var clear = new GUIStyle(textStyle);
            clear.normal.textColor = clear.focused.textColor = clear.hover.textColor = clear.active.textColor = Color.clear;
            var ink = new GUIStyle(textStyle) { richText=true };
            ink.normal.background = ink.focused.background = ink.hover.background = ink.active.background = null;
            int count = 1 + draft.Count(c => c=='\n');
            scroll = EditorGUILayout.BeginScrollView(scroll,GUILayout.Height(220));
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(string.Join("\n",Enumerable.Range(1,count)),textStyle,GUILayout.Width(42));
                Rect r = GUILayoutUtility.GetRect(new GUIContent(draft+" "),textStyle,GUILayout.ExpandWidth(true),
                    GUILayout.MinHeight(Math.Max(195,count*textStyle.lineHeight+8)));
                GUI.SetNextControlName("score");
                string edit = GUI.TextArea(r,draft,clear);
                if (edit != draft) { Undo.RecordObject(this,"Edit Notamorph score"); draft = edit; }
                GUI.Label(r,highlighted,ink);
            }
            EditorGUILayout.EndScrollView();
        }

        IReadOnlyList<MusicalEvent> events = Array.Empty<MusicalEvent>();
        void Controls(Composition score)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                bpm = EditorGUILayout.IntField("Tempo",bpm);
                if (GUILayout.Button("Set BPM")) Action(() => player.SetBpm(bpm));
            }
            EditorGUI.BeginChangeCheck(); volume = EditorGUILayout.Slider("Master gain",volume,0,2);
            if (EditorGUI.EndChangeCheck()) player.SetMasterGain(volume);
            foreach (var track in score.Tracks)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(track.Id);
                    bool mute = GUILayout.Toggle(muted.Contains(track.Id),"Mute","Button");
                    if (mute != muted.Contains(track.Id)) { player.Mute(track.Id,mute); if (mute) muted.Add(track.Id); else muted.Remove(track.Id); }
                    bool selected = GUILayout.Toggle(solo == track.Id,"Solo","Button");
                    if (selected != (solo == track.Id)) { solo = selected ? track.Id : null; player.Solo(solo); }
                }
            }
            var cycle = player.CurrentCycle;
            long first = cycle.Floor();
            if (EditorApplication.timeSinceStartup >= nextRefresh)
            {
                nextRefresh = EditorApplication.timeSinceStartup+0.12;
                ActionQuery(score, first);
            }
            var parameters = new Dictionary<string,(float min,float max,float initial)>();
            foreach (var item in player.Parameters) if (item) parameters[item.ParameterName] = (item.Minimum,item.Maximum,item.Initial);
            foreach (var e in events)
                foreach (var expr in e.Controls.LiveControls.Values.Concat(e.Controls.Conditions))
                {
                    var root = expr;
                    while (root.Input != null) root = root.Input;
                    if (!parameters.ContainsKey(root.Name)) parameters.Add(root.Name,(0,1,(float)root.Default));
                }
            foreach (var p in parameters)
            {
                if (!values.TryGetValue(p.Key,out float v)) v = p.Value.initial;
                EditorGUI.BeginChangeCheck();
                v = EditorGUILayout.Slider(p.Key,v,p.Value.min,p.Value.max);
                if (EditorGUI.EndChangeCheck()) { values[p.Key]=v; player.SetParameter(p.Key,v); }
            }
            Rect roll = GUILayoutUtility.GetRect(100,140,GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(roll,new Color(0.08f,0.1f,0.13f));
            bool marked = events.Any(e => e.Controls.ShowInPianoRoll);
            foreach (var e in events)
            {
                if (e.Controls.Note == null || (marked && !e.Controls.ShowInPianoRoll)) continue;
                double start = Math.Max(0,Real(e.Whole.Start)-first), end = Math.Min(2,Real(e.Whole.End)-first);
                if (end <= start) continue;
                float y = roll.yMax - (1+Pitch.ToMidi(e.Controls.Note))*roll.height/128;
                bool active = e.Whole.Start <= cycle && cycle < e.Whole.End;
                EditorGUI.DrawRect(new Rect(roll.x+(float)start*roll.width/2,y,(float)(end-start)*roll.width/2,3),
                    active ? Color.white : new Color(.31f,.76f,.66f));
            }
            EditorGUI.DrawRect(new Rect(roll.x+(float)(Real(cycle)-first)*roll.width/2,roll.y,1,roll.height),Color.yellow);
        }
        void ActionQuery(Composition score,long first)
        {
            try { events = score.QueryCandidates(new TimeRange(first,first+2)); }
            catch (Exception e) { diagnostic = e.Message; events = Array.Empty<MusicalEvent>(); }
        }
        static double Real(MusicalTime t) => (double)t.Numerator/t.Denominator;
    }
}
