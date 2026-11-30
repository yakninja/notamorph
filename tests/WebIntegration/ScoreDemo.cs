using Notamorph.Unity;
using UnityEngine;
using UnityEngine.Scripting;

public sealed class ScoreDemo : MonoBehaviour
{
    WebScorePlayer player;
    public TextAsset Undertow, TheUnseen, NightDrive, AstralTemple;
    void Awake()
    {
        player = gameObject.AddComponent<WebScorePlayer>();
        Application.targetFrameRate = 60;
    }

    [Preserve]
    public void PlayDemo(string sampleRate)
    {
        int rate = int.Parse(sampleRate);
        player.Play(Undertow.text, rate, 8 * rate);
    }

    [Preserve]
    public void PlayTheUnseen(string sampleRate)
    {
        int rate = int.Parse(sampleRate);
        // Sixteen cycles of four beats at 72 BPM.
        player.Play(TheUnseen.text, rate, rate * 160 / 3);
    }

    [Preserve]
    public void PlayNightDrive(string sampleRate)
    {
        int rate = int.Parse(sampleRate);
        player.Play(NightDrive.text,rate,8*rate);
    }

    [Preserve]
    public void PlayAstralTemple(string sampleRate)
    {
        int rate = int.Parse(sampleRate);
        player.Play(AstralTemple.text, rate, 32 * rate);
    }

    [Preserve]
    public void StopDemo() { player.Stop(); }
}
