using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Opening of the exploration scene: Simon wakes up in first person (eyes blink open, mouse look only, no walking),
// a few lines of inner monologue play, then a quick fade to black hides a hard cut to the third-person
// Cinemachine follow cam and full movement is handed back.
// Nothing to set up: it spawns itself when Zone 1 loads and builds its cameras and overlay at runtime.
// To tune it, drop this component on an object in the scene; the auto-spawn then leaves yours alone.
// Plays once per session, so coming back from a battle goes straight to the follow cam.
public class IntroSequence : MonoBehaviour
{
    private const string ExplorationScene = "Zone1_Greybox_Workspace";

    [System.Serializable]
    public class Line
    {
        [TextArea] public string text;
        public float hold = 2.5f;     // seconds fully visible

        public Line(string text, float hold) { this.text = text; this.hold = hold; }
    }

    [Header("Intro camera (first person)")]
    [SerializeField] private float eyeHeight = 1.6f;            // player capsule is 1.7 m tall, pivot at the feet
    [SerializeField] private float introFov = 70f;
    [Tooltip("Opening shot tilt in degrees: 0 = level, negative looks up, positive looks down.")]
    [SerializeField] private float introPitch = 0f;
    [Tooltip("Optional: put an empty GameObject with this name in the scene and the opening shot aims straight at it.")]
    [SerializeField] private string lookAtMarker = "IntroLookAt";

    [Header("Follow camera (third person)")]
    [SerializeField] private float followFov = 60f;
    [SerializeField] private float targetHeight = 1.5f;         // looks over the shoulder from about here
    [SerializeField] private float targetTilt = 12f;            // degrees the view tips down
    [SerializeField] private Vector3 shoulderOffset = new Vector3(0.35f, 0.15f, 0f);
    [SerializeField] private float cameraDistance = 2.2f;
    [SerializeField] private float cameraRadius = 0.2f;         // how close it may get to a wall
    [SerializeField] private string[] wallLayers = { "Default", "Obstacle", "MovingDoors" };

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

    [Header("Monologue (E / Space for the next line)")]
    [SerializeField] private List<Line> lines = new List<Line>
    {
        new Line("...Cold. So cold.", 2.5f),
        new Line("Where am I?", 2f),
        new Line("How did I get here?", 2.5f),
        new Line("I can't remember anything.", 2.5f),
        new Line("Hello? ...Is anyone there?", 3f),
        new Line("Why is it so quiet.", 3f),
    };
    [SerializeField] private float lineFadeIn = 0.8f;
    [SerializeField] private float lineFadeOut = 0.8f;
    [SerializeField] private float lineGap = 0.4f;
    [SerializeField] private float textSize = 34f;
    [SerializeField] private Color textColor = new Color(0.78f, 0.8f, 0.82f, 1f);

    [Header("Cut to gameplay")]
    [SerializeField] private float fadeTime = 0.4f;             // fade to black before the cut (and back in after)

    [Header("Testing")]
    [Tooltip("Editor only: skip straight to the follow cam when entering Play mode.")]
    [SerializeField] private bool skipInEditor;

    // Static, so reloading the scene after a battle doesn't replay it. Reset each time Play mode starts.
    private static bool played;

    private TankController player;
    private Camera mainCam;
    private CinemachineCamera introCam, followCam;
    private FirstPersonLook look;
    private Image fade;
    private RectTransform topLid, bottomLid;
    private TMP_Text subtitle;
    private bool advance, skipAll;

    // ---- auto-spawn in the exploration scene ----

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        played = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => SpawnIn(scene);

    // Pressing Play with the scene already open: with "Reload Scene" off in Enter Play Mode Options,
    // sceneLoaded never fires for it, so check the open scene here too.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void SpawnInOpenScene() => SpawnIn(SceneManager.GetActiveScene());

    private static void SpawnIn(Scene scene)
    {
        if (scene.name != ExplorationScene) return;
        if (FindAnyObjectByType<IntroSequence>() != null) return;   // one placed by hand (or already spawned) wins
        new GameObject("IntroSequence").AddComponent<IntroSequence>();
    }

    // ---- flow ----

    private void Start()
    {
        RemoveLeftovers();
        player = FindAnyObjectByType<TankController>();
        var mainGO = GameObject.Find("Main Camera");
        mainCam = mainGO != null ? mainGO.GetComponent<Camera>() : Camera.main;
        if (player == null || mainCam == null)
        {
            Debug.LogError("IntroSequence: needs a TankController (Player) and a Main Camera in the scene.");
            enabled = false;
            return;
        }

        BuildCameras();
        BuildOverlay();

        bool skip = played;
#if UNITY_EDITOR
        if (skipInEditor) skip = true;
#endif
        if (skip) { SwitchToFollowCam(); SetFade(0f); return; }

        // Marked at the start, so a battle that starts mid-intro doesn't bring it back.
        played = true;
        Debug.Log("IntroSequence: intro started (Escape skips it)");
        StartCoroutine(Run());
    }

    // The first version of this feature built these objects into the scene from an editor menu. That menu is gone and
    // everything is built at runtime now, but a scene that still holds the old ones would show a black screen
    // (its Fade image) and a second set of cameras. Clear them out and say so.
    private void RemoveLeftovers()
    {
        string[] oldNames = { "IntroOverlay", "IntroCam", "FollowCam", "FollowCamTarget" };
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
        {
            if (t == null || t.IsChildOf(transform) || System.Array.IndexOf(oldNames, t.name) < 0) continue;
            Debug.LogWarning("IntroSequence: removed leftover '" + t.name + "' from the old setup menu - delete it from the scene and save.");
            Destroy(t.gameObject);
        }
    }

    private void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.eKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) advance = true;
        if (kb.escapeKey.wasPressedThisFrame) skipAll = true;   // skip the whole intro
    }

    private IEnumerator Run()
    {
        // 1. First person, no walking, framed on the opening shot. The view holds still while the eyes open.
        FreezePlayer();
        introCam.Priority = 20;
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
        look.StartPitch = pitch;
        look.enabled = true;

        // 3. Inner monologue.
        advance = false;
        foreach (var line in lines)
        {
            if (skipAll) break;
            yield return ShowLine(line);
        }
        subtitle.alpha = 0f;

        // 4. Fade to black, hard cut to the follow cam behind it, fade back in.
        yield return FadeTo(1f, fadeTime);
        SwitchToFollowCam();
        yield return null;   // let the brain make the cut while the screen is still black
        yield return FadeTo(0f, fadeTime);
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
            Vector3 to = marker.transform.position - introCam.transform.position;
            Vector3 flat = Vector3.ProjectOnPlane(to, Vector3.up);
            if (flat.sqrMagnitude > 0.0001f)
            {
                var facing = Quaternion.LookRotation(flat);
                player.transform.rotation = facing;
                var rb = player.GetComponent<Rigidbody>();
                if (rb != null) rb.rotation = facing;   // keep physics in step so it doesn't snap back
                to = marker.transform.position - introCam.transform.position;   // head moved with the turn
                flat = Vector3.ProjectOnPlane(to, Vector3.up);
            }
            pitch = -Mathf.Atan2(to.y, flat.magnitude) * Mathf.Rad2Deg;
        }
        introCam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        return pitch;
    }

    // The gameplay state: follow cam on screen, intro cam and mouse look off, player can move.
    private void SwitchToFollowCam()
    {
        introCam.Priority = 0;
        followCam.Priority = 10;
        followCam.PreviousStateIsValid = false;   // snap into place instead of damping in
        look.enabled = false;
        introCam.gameObject.SetActive(false);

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

    // ---- cameras ----

    private void BuildCameras()
    {
        // The Main Camera becomes the only rendering camera: the brain points it at the highest-priority CinemachineCamera.
        // Fixed zone cameras sit above it by depth, so switch them off and stop zones switching back.
        CameraZone.SuspendAll(mainCam);
        // These also move the Main Camera and would fight the brain.
        var testing = mainCam.GetComponent<TestingCamera>();
        if (testing != null) testing.enabled = false;
        var oldFollow = mainCam.GetComponent<CameraFollow>();
        if (oldFollow != null) oldFollow.enabled = false;

        var brain = mainCam.GetComponent<CinemachineBrain>();
        if (brain == null) brain = mainCam.gameObject.AddComponent<CinemachineBrain>();
        // Hard cut, never a smooth blend: the switch happens behind the black fade.
        brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);

        // First-person intro cam at head height, with the mouse look. Starts on top so the follow cam never flashes up.
        var introGO = new GameObject("IntroCam");
        introGO.transform.SetParent(player.transform, false);
        introGO.transform.localPosition = new Vector3(0f, eyeHeight, 0f);
        introCam = introGO.AddComponent<CinemachineCamera>();
        introCam.Lens = LensSettings.Default;
        introCam.Lens.FieldOfView = introFov;
        introCam.Lens.NearClipPlane = 0.05f;   // walls right in front of your face shouldn't clip
        introCam.Priority = 20;
        look = introGO.AddComponent<FirstPersonLook>();
        look.enabled = false;

        // What the follow cam tracks: a point at shoulder height, tilted down a little. Turns with the player.
        var target = new GameObject("FollowCamTarget").transform;
        target.SetParent(player.transform, false);
        target.localPosition = new Vector3(0f, targetHeight, 0f);
        target.localRotation = Quaternion.Euler(targetTilt, 0f, 0f);

        // Third-person follow cam, with Cinemachine's own wall avoidance for the tight corridors.
        var followGO = new GameObject("FollowCam");
        followGO.transform.SetParent(transform, false);
        followCam = followGO.AddComponent<CinemachineCamera>();
        followCam.Lens = LensSettings.Default;
        followCam.Lens.FieldOfView = followFov;
        followCam.Lens.NearClipPlane = 0.1f;
        followCam.Target.TrackingTarget = target;
        followCam.Priority = 10;

        var tpf = followGO.AddComponent<CinemachineThirdPersonFollow>();
        tpf.ShoulderOffset = shoulderOffset;
        tpf.VerticalArmLength = 0.2f;
        tpf.CameraSide = 1f;
        tpf.CameraDistance = cameraDistance;
        tpf.Damping = new Vector3(0.1f, 0.3f, 0.3f);
        var avoid = tpf.AvoidObstacles;
        avoid.Enabled = true;
        avoid.CollisionFilter = LayerMask.GetMask(wallLayers);
        avoid.IgnoreTag = "Player";          // the player is on Default too; don't treat him as a wall
        avoid.CameraRadius = cameraRadius;
        avoid.DampingIntoCollision = 0f;     // snap in front of a wall right away
        avoid.DampingFromCollision = 0.4f;   // ease back out
        tpf.AvoidObstacles = avoid;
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

    // ---- monologue (from CryoIntro) ----

    private IEnumerator ShowLine(Line line)
    {
        subtitle.text = line.text;
        advance = false;
        // E / Space during fade-in or hold jumps straight to a quick fade-out
        yield return FadeText(0f, 1f, lineFadeIn, true);
        if (!advance && !skipAll) yield return Hold(line.hold);
        float fadeOut = skipAll ? 0f : advance ? Mathf.Min(lineFadeOut, 0.25f) : lineFadeOut;
        advance = false;
        yield return FadeText(subtitle.alpha, 0f, fadeOut, false);
        if (!skipAll) yield return Hold(lineGap);
        advance = false;
    }

    private IEnumerator FadeText(float from, float to, float seconds, bool skippable)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            if (skipAll || (skippable && advance)) break;
            subtitle.alpha = Mathf.Lerp(from, to, t / seconds);
            yield return null;
        }
        if (!skippable || !advance) subtitle.alpha = to;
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

    // ---- overlay: black fade, eyelids, subtitle. Under the parasite death screen (1000), over the HUD ----

    private void BuildOverlay()
    {
        var canvasGO = new GameObject("IntroOverlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        fade = Stretch(canvasGO.transform, "Fade", null).GetComponent<Image>();
        SetFade(1f);   // black from the first frame

        // Lids are a soft-edged black gradient: solid at the screen edge, fading out toward the middle.
        var tex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 64; y++) tex.SetPixel(0, y, new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, y / 63f / 0.35f)));
        tex.Apply();
        var lidSprite = Sprite.Create(tex, new Rect(0, 0, 1, 64), new Vector2(0.5f, 0.5f));
        topLid = Stretch(canvasGO.transform, "TopLid", lidSprite);
        bottomLid = Stretch(canvasGO.transform, "BottomLid", lidSprite);
        bottomLid.localScale = new Vector3(1f, -1f, 1f);   // flipped so its solid side faces the bottom edge

        var textGO = new GameObject("Subtitle", typeof(RectTransform));
        textGO.transform.SetParent(canvasGO.transform, false);
        var rt = (RectTransform)textGO.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.sizeDelta = new Vector2(1400f, 100f);
        rt.anchoredPosition = new Vector2(0f, 140f);
        subtitle = textGO.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) subtitle.font = TMP_Settings.defaultFontAsset;
        subtitle.fontSize = textSize;
        subtitle.fontStyle = FontStyles.Italic;
        subtitle.color = textColor;
        subtitle.alignment = TextAlignmentOptions.Center;
        subtitle.characterSpacing = 4f;
        subtitle.raycastTarget = false;
        subtitle.alpha = 0f;
    }

    private static RectTransform Stretch(Transform parent, string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = Color.black;
        img.raycastTarget = false;
        return rt;
    }
}
