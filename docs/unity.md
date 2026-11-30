# Play a score in Unity

In Play Mode, open **Window → Audio → Notamorph** and press **Play** to audition the text in the editor. **Evaluate** applies the draft at the next cycle while music is playing. A syntax error shows a diagnostic and the current score keeps playing. **Save** writes a composition asset. You can also create one through **Assets → Create → Notamorph → Composition**.

## Connect the score to a scene

Add a **NotamorphPlayer** to an enabled GameObject and drag the composition into its **Composition** field. Keep an **Audio Listener** in the scene for Editor and native playback. Expose music controls on a component to connect the player to your UI or game logic.

```csharp
using Notamorph.Unity;
using UnityEngine;

public class Soundtrack : MonoBehaviour
{
    [SerializeField] NotamorphPlayer music;

    public void StartMusic() => music.Play();
    public void SetDanger(float value) => music.SetParameter("danger", value);
    public void StopMusic() => music.Stop();
}
```

Assign the player in the Inspector. Connect a button's **On Click** event to **StartMusic** and a slider with a range of 0 to 1 to **SetDanger**. Use the adaptive score to hear the slider change the music. [Adaptive score](../examples/suspense/adaptive-the-unseen.nota)

## Choose an output and instruments

- **Editor and standalone.** Create an **Audio settings** asset through **Assets → Create → Notamorph**, assign it to the player, and select an **Output Group** to route music through a Unity Audio Mixer. The asset also controls the voice limit, track limit and native audio reserve. If voices cut off in a dense passage, check **Stolen voices** in the score window.
- **Web.** Start playback from a click or tap. Serve the build over HTTPS or use a local development server on loopback so the browser can load the AudioWorklet. The Web player outputs stereo directly to the browser. Use the player's gain controls to mix it. When the tab is hidden, queued sound drains before playback pauses.
- **Samples.** Create a **Sample bank** asset, give it a bank name and add entries with a sound name, index and WAV data. Import the WAV data with a `.bytes` extension so Unity supplies a TextAsset. Assign the bank before starting the player. For example, `s("tap:2").bank("kit")` selects index 2 of the sound named `tap` in bank `kit`.
- **Game parameters.** A **Game parameter** asset supplies an input name, initial value and slider range. Assign it in the player's **Parameters** list or set the value directly with `SetParameter`. The score reads it with `param`. [Live playback](live-playback.md)

## Editor shortcuts

Use Cmd on macOS or Ctrl on Windows and Linux.

| Shortcut | Action |
|---|---|
| Cmd/Ctrl + Enter | Evaluate the draft |
| Cmd/Ctrl + period | Stop playback |
| Cmd/Ctrl + S | Save the composition |
| Cmd/Ctrl + slash | Toggle line comments in the score |
| Cmd/Ctrl + Z / Shift + Cmd/Ctrl + Z | Undo / redo |
