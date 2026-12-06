using System.Collections;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Opening of the exploration scene: Simon wakes up in first person (eyes blink open, mouse look only, no walking),
// dialogue.json section S1 plays through the DialoguePlayer (E / Space to advance), then a quick fade to black
// hides a hard cut to the third-person Cinemachine follow cam and full movement is handed back.
// Plays once per session, so coming back from a battle goes straight to the follow cam.
// Tools > Deadheld > Build Intro + Follow Cam creates this and every object it points at, already wired.
public class IntroSequence : MonoBehaviour
{
    [Header("Scene references (filled in by the Build menu)")]
    [SerializeField] private CinemachineBrain brain;            // on the Main Camera
    [SerializeField] private CinemachineCamera introCamera;     // first person, under the player at head height
    [SerializeField] private CinemachineCamera followCamera;    // third person, ThirdPersonFollow on the player
    [SerializeField] private FirstPersonLook firstPersonLook;   // on the intro camera
    [SerializeField] private TankController player;
    [SerializeField] private DialoguePlayer dialogue;           // on IntroOverlay
    [SerializeField] private Image fade;                        // full-screen black Image
    [SerializeField] private RectTransform topLid, bottomLid;   // eyelids for the blink

    [Header("Dialogue")]
    [SerializeField] private string section = "S1";             // dialogue.json section for the wake-up lines

    [Header("Opening shot")]
    [Tooltip("Tilt in degrees: 0 = level, negative looks up, positive looks down.")]
    [SerializeField] private float introPitch = 0f;
    [Tooltip("Optional: put an empty GameObject with this name in the scene and the opening shot aims straight at it.")]
    [SerializeField] private string lookAtMarker = "IntroLookAt";

    [Header("Blink")]
    [Tooltip("Multiplies every blink timing: 2 = twice as fast, 0.5 = twice as slow.")]
    [SerializeField] private float blinkSpeed = 1f;
    [SerializeField] private float startBlack = 1f;             // eyes shut before anything happens
    [Tooltip("How far the eyes get on each attempt before drooping shut again (0 shut, 1 open). One entry per blink.")]
    [SerializeField] private float[] blinkPeaks = { 0.3f, 0.6f };
    [SerializeField] private float blinkOpenTime = 0.9f;        // slow lift
    [SerializeField] private float blinkPeekTime = 0.3f;        // hold at the peak
    [SerializeField] private float blinkCloseTime = 0.3f;       // quicker droop
    [SerializeField, Range(0f, 1f)] private float blinkCloseTo = 0.08f;   // how shut each droop gets
    [SerializeField] private float finalOpenTime = 2f;

    [Header("Cut to gameplay")]
    [SerializeField] private float fadeTime = 0.4f;             // fade to black before the cut (and back in after)

    [Header("Testing")]
    [Tooltip("Editor only: skip straight to the follow cam when entering Play mode.")]
    [SerializeField] private bool skipInEditor;

    // Static, so reloading the scene after a battle doesn't replay it. Reset each time Play mode starts.
    private static bool played;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetPlayed() => played = false;

    private bool advance, skipAll, dialogueDone;

    private void Awake()
    {
        if (!Wired()) return;
        BuildLidSprite();
        SetFade(1f);   // black from the very first frame; the Fade Image is left clear in the scene so it doesn't cover the editor
    }

    private void Start()
    {
        if (!Wired())
        {
            Debug.LogError("IntroSequence: missing scene references - run Tools > Deadheld > Build Intro + Follow Cam.");
            enabled = false;
            return;
        }
        TakeOverView();

        bool skip = played;
#if UNITY_EDITOR
        if (skipInEditor) skip = true;
#endif
        if (skip) { SwitchToFollowCam(); SetFade(0f); return; }

        // Marked at the start, so a battle that starts mid-intro doesn't bring it back.
        played = true;
        StartCoroutine(Run());
    }

    private bool Wired() =>
        brain != null && introCamera != null && followCamera != null && firstPersonLook != null &&
        player != null && dialogue != null && fade != null && topLid != null && bottomLid != null;

    private void Update()
    {
        // E / Space skips the blink (the DialoguePlayer reads its own presses). Escape skips the whole intro.
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.eKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) advance = true;
        if (kb.escapeKey.wasPressedThisFrame) skipAll = true;
    }

    private IEnumerator Run()
    {
        // 1. First person, no walking, framed on the opening shot. The view holds still while the eyes open.
        FreezePlayer();
        introCamera.gameObject.SetActive(true);
        introCamera.Priority = 20;
        followCamera.Priority = 10;
        float pitch = FrameOpeningShot();
        // Hide the cursor now, though the mouse only starts looking once the eyes are open.
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // 2. Eyes open.
        advance = false;
        yield return Blink();
        SetOpen(1f);
        topLid.gameObject.SetActive(false);
        bottomLid.gameObject.SetActive(false);

        // Awake now: hand the mouse over, starting from the same framed shot.
        firstPersonLook.StartPitch = pitch;
        firstPersonLook.enabled = true;

        // 3. The wake-up lines from dialogue.json, E / Space to advance.
        //    Subscribe before Play: a section with nothing playable finishes immediately.
        if (!skipAll)
        {
            if (DialogueDatabase.GetSection(section).Count == 0)
                Debug.LogWarning("IntroSequence: dialogue.json has no lines in section '" + section + "'.");
            dialogueDone = false;
            dialogue.Finished += OnDialogueFinished;
            dialogue.Play(section);
            while (!dialogueDone && !skipAll) yield return null;
            dialogue.Finished -= OnDialogueFinished;
            // Finished or skipped with Escape: Stop hides the subtitle so the last line never stays up during play
            // (and ends the talk early on Escape). Stop releases the player; stay frozen until SwitchToFollowCam.
            dialogue.Stop();
            FreezePlayer();
        }

        // 4. Fade to black, hard cut to the follow cam behind it, fade back in.
        yield return FadeTo(1f, fadeTime);
        SwitchToFollowCam();
        yield return null;   // let the brain make the cut while the screen is still black
        yield return FadeTo(0f, fadeTime);
    }

    // DialoguePlayer releases the player just before raising Finished; re-freeze straight away so the
    // player stays still through the fade until SwitchToFollowCam hands control back.
    private void OnDialogueFinished()
    {
        dialogueDone = true;
        FreezePlayer();
    }

    // The Main Camera becomes the only rendering camera: the brain points it at the highest-priority CinemachineCamera.
    private void TakeOverView()
    {
        var mainCam = brain.GetComponent<Camera>();
        // Fixed zone cameras sit above it by depth, so switch them off and stop zones switching back.
        CameraZone.SuspendAll(mainCam);
        // These also move the Main Camera and would fight the brain.
        var testing = mainCam.GetComponent<TestingCamera>();
        if (testing != null) testing.enabled = false;
        var oldFollow = mainCam.GetComponent<CameraFollow>();
        if (oldFollow != null) oldFollow.enabled = false;
        // Hard cut, never a smooth blend: the switch happens behind the black fade.
        brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);
    }

    // Points the head camera at the opening shot and returns its tilt. With an IntroLookAt marker in the scene,
    // the player turns to face it and the camera tilts onto it; otherwise the player keeps their spawn facing
    // (into the cryo room) and the camera uses introPitch.
    private float FrameOpeningShot()
    {
        float pitch = introPitch;
        var marker = string.IsNullOrEmpty(lookAtMarker) ? null : GameObject.Find(lookAtMarker);
        if (marker != null)
        {
            Vector3 to = marker.transform.position - introCamera.transform.position;
            Vector3 flat = Vector3.ProjectOnPlane(to, Vector3.up);
            if (flat.sqrMagnitude > 0.0001f)
            {
                var facing = Quaternion.LookRotation(flat);
                player.transform.rotation = facing;
                var rb = player.GetComponent<Rigidbody>();
                if (rb != null) rb.rotation = facing;   // keep physics in step so it doesn't snap back
                to = marker.transform.position - introCamera.transform.position;   // head moved with the turn
                flat = Vector3.ProjectOnPlane(to, Vector3.up);
            }
            pitch = -Mathf.Atan2(to.y, flat.magnitude) * Mathf.Rad2Deg;
        }
        introCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        return pitch;
    }

    // The gameplay state: follow cam on screen, intro cam and mouse look off, player can move.
    private void SwitchToFollowCam()
    {
        introCamera.Priority = 0;
        followCamera.Priority = 10;
        followCamera.PreviousStateIsValid = false;   // snap into place instead of damping in
        firstPersonLook.enabled = false;
        introCamera.gameObject.SetActive(false);

        topLid.gameObject.SetActive(false);
        bottomLid.gameObject.SetActive(false);
        player.enabled = true;
    }

    // Same lock the keypad and NPC use: TankController off, and stop any leftover motion.
    private void FreezePlayer()
    {
        player.enabled = false;
        var rb = player.GetComponent<Rigidbody>();
        if (rb != null) rb.linearVelocity = Vector3.zero;
        var anim = player.GetComponentInChildren<Animator>();
        if (anim != null) anim.SetFloat("Speed", 0f);
    }

    // ---- blink (ported from CryoIntro on nahin-first-person-cam) ----

    private IEnumerator Blink()
    {
        float speed = Mathf.Max(0.01f, blinkSpeed);
        SetOpen(0f);
        yield return Hold(startBlack / speed);

        float open = 0f;
        foreach (float peak in blinkPeaks)
        {
            yield return Ease(open, peak, blinkOpenTime / speed);
            yield return Hold(blinkPeekTime / speed);
            yield return Ease(peak, blinkCloseTo, blinkCloseTime / speed);
            open = blinkCloseTo;
        }
        yield return Ease(open, 1f, finalOpenTime / speed);
    }

    private IEnumerator Ease(float from, float to, float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            if (advance || skipAll) yield break;
            SetOpen(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / seconds)));
            yield return null;
        }
        SetOpen(to);
    }

    private IEnumerator Hold(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            if (advance || skipAll) yield break;
            yield return null;
        }
    }

    // 0 = eyes shut (black, lids meeting), 1 = wide open (nothing on screen).
    private void SetOpen(float open)
    {
        open = Mathf.Clamp01(open);
        SetFade(Mathf.Pow(1f - open, 1.5f));
        float lid = (1f - open) * 0.62f;   // over half each, so the soft edges overlap when shut
        topLid.anchorMin = new Vector2(0f, 1f - lid);
        topLid.anchorMax = Vector2.one;
        bottomLid.anchorMin = Vector2.zero;
        bottomLid.anchorMax = new Vector2(1f, lid);
    }

    // Lids are a soft-edged black gradient: solid at the screen edge, fading out toward the middle.
    private void BuildLidSprite()
    {
        var tex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 64; y++) tex.SetPixel(0, y, new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, y / 63f / 0.35f)));
        tex.Apply();
        var sprite = Sprite.Create(tex, new Rect(0, 0, 1, 64), new Vector2(0.5f, 0.5f));
        topLid.GetComponent<Image>().sprite = sprite;
        bottomLid.GetComponent<Image>().sprite = sprite;
        bottomLid.localScale = new Vector3(1f, -1f, 1f);   // flipped so its solid side faces the bottom edge
    }

    // ---- fade ----

    private IEnumerator FadeTo(float target, float seconds)
    {
        float from = fade.color.a;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            SetFade(Mathf.Lerp(from, target, t / seconds));
            yield return null;
        }
        SetFade(target);
    }

    private void SetFade(float alpha)
    {
        fade.color = new Color(0f, 0f, 0f, alpha);
        fade.enabled = alpha > 0f;   // off when clear, so it never sits over the HUD
    }
}
