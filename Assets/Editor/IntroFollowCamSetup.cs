using System.Collections.Generic;
using TMPro;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// One-click setup for the hybrid camera in Zone 1: first-person intro, then the third-person Cinemachine follow cam.
// Build first deletes every intro/camera object a previous Build (or an older version of this tool) left in the scene,
// then creates exactly one fresh, wired set:
//   Main Camera      + CinemachineBrain (hard cuts)
//   Player/IntroCam  CinemachineCamera + FirstPersonLook, head height
//   Player/FollowCamTarget
//   FollowCam        CinemachineCamera + ThirdPersonFollow with wall avoidance
//   IntroOverlay     canvas: Fade, TopLid, BottomLid, DialogueText + DialoguePlayer (section S1)
//   IntroSequence    wired to all of the above
// Children under the Player are instance overrides; Player.prefab is untouched. Save the scene afterwards.
public static class IntroFollowCamSetup
{
    private const string ScenePath = "Assets/Scenes/Zone1_Greybox_Workspace.unity";
    private const string IntroCamName = "IntroCam";
    private const string FollowCamName = "FollowCam";
    private const string TargetName = "FollowCamTarget";
    private const string OverlayName = "IntroOverlay";
    private const string SequenceName = "IntroSequence";
    private const float EyeHeight = 1.6f;      // player capsule is 1.7 m tall, pivot at the feet
    private const float TargetHeight = 1.5f;   // follow cam looks over the shoulder from about here
    private const float TargetTilt = 12f;      // degrees the follow view tips down

    [MenuItem("Tools/Deadheld/Build Intro + Follow Cam")]
    public static void Build()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("IntroFollowCamSetup: open " + ScenePath + " first.");
            return;
        }
        var player = Object.FindAnyObjectByType<TankController>();
        if (player == null)
        {
            Debug.LogError("IntroFollowCamSetup: no TankController (Player) in the scene.");
            return;
        }
        var mainGO = GameObject.Find("Main Camera");
        var mainCam = mainGO != null ? mainGO.GetComponent<Camera>() : Camera.main;
        if (mainCam == null)
        {
            Debug.LogError("IntroFollowCamSetup: no Main Camera in the scene.");
            return;
        }

        Undo.SetCurrentGroupName("Build Intro + Follow Cam");
        int group = Undo.GetCurrentGroup();

        int removed = DeleteExisting(scene);

        // --- Brain on the Main Camera: it renders whichever CinemachineCamera has the highest priority ---
        var brain = mainCam.GetComponent<CinemachineBrain>();
        if (brain == null) brain = Undo.AddComponent<CinemachineBrain>(mainCam.gameObject);
        Undo.RecordObject(brain, "Brain blend");
        brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);   // hard cuts only

        // --- What the follow cam tracks: a point at shoulder height, tilted down a little. Turns with the player ---
        var target = new GameObject(TargetName);
        Undo.RegisterCreatedObjectUndo(target, "Build Intro + Follow Cam");
        Undo.SetTransformParent(target.transform, player.transform, "Parent target");
        target.transform.localPosition = new Vector3(0f, TargetHeight, 0f);
        target.transform.localRotation = Quaternion.Euler(TargetTilt, 0f, 0f);

        // --- Third-person follow cam, with Cinemachine's own wall avoidance for the tight corridors ---
        var followGO = new GameObject(FollowCamName);
        Undo.RegisterCreatedObjectUndo(followGO, "Build Intro + Follow Cam");
        followGO.transform.position = player.transform.position - player.transform.forward * 2.5f + Vector3.up * 2f;
        var followCam = followGO.AddComponent<CinemachineCamera>();
        followCam.Priority = 10;
        followCam.Target.TrackingTarget = target.transform;
        followCam.Lens = LensSettings.Default;
        followCam.Lens.FieldOfView = 60f;
        followCam.Lens.NearClipPlane = 0.1f;
        var tpf = followGO.AddComponent<CinemachineThirdPersonFollow>();
        tpf.ShoulderOffset = new Vector3(0.35f, 0.15f, 0f);
        tpf.VerticalArmLength = 0.2f;
        tpf.CameraSide = 1f;
        tpf.CameraDistance = 2.2f;
        tpf.Damping = new Vector3(0.1f, 0.3f, 0.3f);
        var avoid = tpf.AvoidObstacles;
        avoid.Enabled = true;
        avoid.CollisionFilter = LayerMask.GetMask("Default", "Obstacle", "MovingDoors");
        avoid.IgnoreTag = "Player";          // the player is on Default too; don't treat him as a wall
        avoid.CameraRadius = 0.2f;
        avoid.DampingIntoCollision = 0f;     // snap in front of a wall right away
        avoid.DampingFromCollision = 0.4f;   // ease back out
        tpf.AvoidObstacles = avoid;

        // --- First-person intro cam at head height, with the mouse look ---
        var introGO = new GameObject(IntroCamName);
        Undo.RegisterCreatedObjectUndo(introGO, "Build Intro + Follow Cam");
        Undo.SetTransformParent(introGO.transform, player.transform, "Parent intro cam");
        introGO.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
        introGO.transform.localRotation = Quaternion.identity;
        var introCam = introGO.AddComponent<CinemachineCamera>();
        introCam.Priority = 20;              // on screen from the first frame, so the follow cam never flashes up
        introCam.Lens = LensSettings.Default;
        introCam.Lens.FieldOfView = 70f;
        introCam.Lens.NearClipPlane = 0.05f; // walls right in front of your face shouldn't clip
        var look = introGO.AddComponent<FirstPersonLook>();
        look.enabled = false;                // IntroSequence turns it on once the eyes are open

        // --- Overlay: black fade, eyelids, dialogue text. Under the parasite death screen (1000), over the HUD ---
        var overlay = new GameObject(OverlayName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Undo.RegisterCreatedObjectUndo(overlay, "Build Intro + Follow Cam");
        var canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;
        var scaler = overlay.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        // Fade is left clear so it doesn't black out the Game view while editing; IntroSequence blacks it on Awake.
        var fade = Stretch(overlay.transform, "Fade").GetComponent<Image>();
        fade.color = new Color(0f, 0f, 0f, 0f);
        fade.enabled = false;
        // Lids start collapsed to nothing at their screen edges; IntroSequence gives them their soft sprite at runtime.
        var topLid = Stretch(overlay.transform, "TopLid");
        topLid.anchorMin = new Vector2(0f, 1f);
        var bottomLid = Stretch(overlay.transform, "BottomLid");
        bottomLid.anchorMax = new Vector2(1f, 0f);

        var textGO = new GameObject("DialogueText", typeof(RectTransform));
        textGO.transform.SetParent(overlay.transform, false);
        var textRT = (RectTransform)textGO.transform;
        textRT.anchorMin = textRT.anchorMax = new Vector2(0.5f, 0f);
        textRT.sizeDelta = new Vector2(1400f, 100f);
        textRT.anchoredPosition = new Vector2(0f, 140f);
        var text = textGO.AddComponent<TextMeshProUGUI>();
        text.fontSize = 34f;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.text = "";
        textGO.SetActive(false);             // DialoguePlayer shows it when the lines start

        var dialogue = overlay.AddComponent<DialoguePlayer>();
        var dso = new SerializedObject(dialogue);
        dso.FindProperty("dialogueText").objectReferenceValue = text;
        dso.FindProperty("section").stringValue = "S1";
        dso.FindProperty("playOnStart").boolValue = false;   // IntroSequence starts it after the blink
        dso.ApplyModifiedPropertiesWithoutUndo();

        // --- The sequence itself, wired to all of the above ---
        var seqGO = new GameObject(SequenceName);
        Undo.RegisterCreatedObjectUndo(seqGO, "Build Intro + Follow Cam");
        var seq = seqGO.AddComponent<IntroSequence>();
        var so = new SerializedObject(seq);
        so.FindProperty("brain").objectReferenceValue = brain;
        so.FindProperty("introCamera").objectReferenceValue = introCam;
        so.FindProperty("followCamera").objectReferenceValue = followCam;
        so.FindProperty("firstPersonLook").objectReferenceValue = look;
        so.FindProperty("player").objectReferenceValue = player;
        so.FindProperty("dialogue").objectReferenceValue = dialogue;
        so.FindProperty("fade").objectReferenceValue = fade;
        so.FindProperty("topLid").objectReferenceValue = topLid;
        so.FindProperty("bottomLid").objectReferenceValue = bottomLid;
        so.FindProperty("section").stringValue = "S1";
        so.ApplyModifiedPropertiesWithoutUndo();

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = seqGO;
        Debug.Log("IntroFollowCamSetup: removed " + removed + " old object(s), built one fresh intro + follow cam set. Save the scene to keep it.");
    }

    [MenuItem("Tools/Deadheld/Remove Intro + Follow Cam")]
    public static void Remove()
    {
        var scene = EditorSceneManager.GetActiveScene();
        Undo.SetCurrentGroupName("Remove Intro + Follow Cam");
        int removed = DeleteExisting(scene);
        // The brain does nothing without CinemachineCameras, but take it off so the Main Camera is as it was.
        var mainGO = GameObject.Find("Main Camera");
        if (mainGO != null && mainGO.TryGetComponent<CinemachineBrain>(out var brain))
        {
            Undo.DestroyObjectImmediate(brain);
            removed++;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("IntroFollowCamSetup: removed " + removed + " object(s). Save the scene to keep it.");
    }

    // Every intro/camera object in the scene, wherever it sits (top level or under the Player), active or not:
    // anything with one of our names, plus anything holding an IntroSequence or FirstPersonLook under another name.
    // A user-placed IntroLookAt marker is left alone.
    private static int DeleteExisting(UnityEngine.SceneManagement.Scene scene)
    {
        var names = new HashSet<string> { SequenceName, OverlayName, IntroCamName, FollowCamName, TargetName };
        var doomed = new HashSet<GameObject>();
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
            if (t.gameObject.scene == scene && names.Contains(t.name)) doomed.Add(t.gameObject);
        foreach (var s in Object.FindObjectsByType<IntroSequence>(FindObjectsInactive.Include))
            if (s.gameObject.scene == scene) doomed.Add(s.gameObject);
        foreach (var l in Object.FindObjectsByType<FirstPersonLook>(FindObjectsInactive.Include))
            if (l.gameObject.scene == scene) doomed.Add(l.gameObject);

        int removed = 0;
        foreach (var go in doomed)
        {
            if (go == null) continue;   // already gone with a parent in this list
            Undo.DestroyObjectImmediate(go);
            removed++;
        }
        return removed;
    }

    // A full-screen black Image, stretched to every edge.
    private static RectTransform Stretch(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.color = Color.black;
        img.raycastTarget = false;
        return rt;
    }
}
