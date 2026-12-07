using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

// Tools > Deadheld > Build Elias (Medical)  /  Remove Elias
// Builds (or rebuilds) the scene-root "NPC_Elias" in the Zone 1 Medical room:
//   - the Exo Gray model with an idle-only Animator (Simon's idle clip, retargeted: both rigs are Humanoid)
//   - EliasNpc: his memory quest (dialogue.json EL1-EL4, the shared LabKeypad for his ID 84205)
//   - a body collider, a talk trigger, a soft light, and his own UI canvas (prompt + dialogue panel + DialoguePlayer)
// Only touches NPC_Elias and the Elias_Animator.controller asset. Needs Build ID Gate Puzzle run first (for the keypad).
public static class EliasSetup
{
    private const string ScenePath = "Assets/Scenes/Zone1_Greybox_Workspace.unity";
    private const string RootName = "NPC_Elias";
    private const string ModelPath = "Assets/Models/NPC/Exo Gray.fbx";
    private const string IdlePath = "Assets/Models/Player/Mixamo/simon_idle.fbx";
    private const string ControllerPath = "Assets/Models/NPC/Elias_Animator.controller";
    private const float TargetHeight = 1.75f;
    private const float TalkRadius = 1.8f;
    private const float WallClearance = 1.2f;

    [MenuItem("Tools/Deadheld/Build Elias (Medical)")]
    public static void Build()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("EliasSetup: open " + ScenePath + " first.");
            return;
        }
        var level = FindByName(scene, "Zone1_Updated");
        var rooms = level != null ? level.Find("Rooms") : null;
        Transform medical = null;
        if (rooms != null)
            foreach (Transform t in rooms)
                if (t.name.Contains("Room_") && t.name.Contains("Medical")) { medical = t; break; }
        if (medical == null)
        {
            Debug.LogError("EliasSetup: no Medical room under Zone1_Updated/Rooms.");
            return;
        }
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
        {
            Debug.LogError("EliasSetup: no model at " + ModelPath);
            return;
        }
        var controller = GetController();
        if (controller == null) return;
        var keypad = Object.FindObjectsByType<LabKeypad>(FindObjectsInactive.Include).FirstOrDefault(k => k.gameObject.scene == scene);
        if (keypad == null)
            Debug.LogWarning("EliasSetup: no LabKeypad in the scene - run Tools > Deadheld > Build ID Gate Puzzle, then this again.");

        Undo.SetCurrentGroupName("Build Elias");
        int group = Undo.GetCurrentGroup();

        var old = FindByName(scene, RootName);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

        // Where he stands and which way he faces
        var floor = FloorBounds(medical);
        var westDoor = FindInScene(scene, "Door_Medical_West");
        // Floor level: where the room's door stands (the NavMesh also covers the roof, so never trust the bounds' top)
        float groundY = westDoor != null ? westDoor.position.y : medical.position.y;
        if (!FindSpot(floor, groundY, out var spot))
            Debug.LogWarning("EliasSetup: no clear NavMesh spot in Medical - standing him in the middle of the floor.");
        Vector3 face = (westDoor != null ? westDoor.position : floor.center) - spot;
        face.y = 0f;
        if (face.sqrMagnitude < 0.01f) face = Vector3.left;

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build Elias");
        root.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(face));

        // Model
        var body = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
        body.name = "Model";
        body.transform.localPosition = Vector3.zero;
        body.transform.localRotation = Quaternion.identity;
        FitHeight(body);
        var anim = body.GetComponent<Animator>();
        if (anim == null) anim = body.AddComponent<Animator>();
        anim.runtimeAnimatorController = controller;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Solid body, plus the talk range
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.center = new Vector3(0f, 0.9f, 0f);
        capsule.height = 1.8f;
        capsule.radius = 0.35f;
        var trigger = root.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, 1f, 0f);
        trigger.radius = TalkRadius;

        var lightGO = new GameObject("EliasLight");
        lightGO.transform.SetParent(root.transform, false);
        lightGO.transform.localPosition = new Vector3(0f, 2.4f, 0.6f);
        var light = lightGO.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.92f, 0.82f);
        light.range = 3.5f;
        light.intensity = 1.5f;

        // UI
        BuildUI(root.transform, out var prompt, out var dialogue);

        var npc = root.AddComponent<EliasNpc>();
        var so = new SerializedObject(npc);
        so.FindProperty("prompt").objectReferenceValue = prompt;
        so.FindProperty("dialoguePlayer").objectReferenceValue = dialogue;
        so.FindProperty("keypad").objectReferenceValue = keypad;
        so.ApplyModifiedPropertiesWithoutUndo();

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
        Debug.Log($"EliasSetup: Elias built in {medical.name} at {spot} (floor level {groundY:0.00}), facing {Quaternion.LookRotation(face).eulerAngles.y:0} deg. Save the scene to keep him.", root);
    }

    [MenuItem("Tools/Deadheld/Remove Elias")]
    public static void Remove()
    {
        var old = FindByName(EditorSceneManager.GetActiveScene(), RootName);
        if (old == null) { Debug.Log("EliasSetup: no " + RootName + " in the scene."); return; }
        Undo.DestroyObjectImmediate(old.gameObject);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }

    // --- Animator: one looping Idle state with Simon's idle ---

    private static AnimatorController GetController()
    {
        var clip = AssetDatabase.LoadAllAssetsAtPath(IdlePath).OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        if (clip == null)
        {
            Debug.LogError("EliasSetup: no animation clip in " + IdlePath);
            return null;
        }
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null) ctrl = AnimatorController.CreateAnimatorControllerAtPathWithClip(ControllerPath, clip);
        var sm = ctrl.layers[0].stateMachine;
        var idle = sm.defaultState != null ? sm.defaultState : sm.AddState("Idle");
        idle.name = "Idle";
        idle.motion = clip;
        sm.defaultState = idle;
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        return ctrl;
    }

    // Some FBX exports come in at centimetre scale; size him like Simon.
    private static void FitHeight(GameObject body)
    {
        var rs = body.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return;
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        if (b.size.y < 0.01f) return;
        if (b.size.y < 1.4f || b.size.y > 2.2f)
            body.transform.localScale *= TargetHeight / b.size.y;
    }

    // --- Placement ---

    private static Bounds FloorBounds(Transform room)
    {
        bool any = false;
        var b = new Bounds(room.position, Vector3.zero);
        foreach (var r in room.GetComponentsInChildren<MeshRenderer>())
        {
            bool isFloor = false;
            for (var t = r.transform; t != null && t != room.parent; t = t.parent)
                if (t.name.StartsWith("Floor")) { isFloor = true; break; }
            if (!isFloor) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        if (!any) Debug.LogWarning("EliasSetup: no floor found under " + room.name + " - using its pivot.");
        return b;
    }

    // Closest clear spot to the middle of the floor: on the NavMesh, away from the walls, nothing in his way.
    private static bool FindSpot(Bounds floor, float groundY, out Vector3 spot)
    {
        Vector3 c = floor.center;
        c.y = groundY;
        var candidates = new List<Vector3>();
        for (float x = floor.min.x + WallClearance; x <= floor.max.x - WallClearance; x += 0.5f)
            for (float z = floor.min.z + WallClearance; z <= floor.max.z - WallClearance; z += 0.5f)
                candidates.Add(new Vector3(x, c.y, z));
        candidates.Sort((a, b) => (a - c).sqrMagnitude.CompareTo((b - c).sqrMagnitude));
        foreach (var p in candidates)
        {
            if (!NavMesh.SamplePosition(p, out var hit, 0.4f, NavMesh.AllAreas)) continue;
            Vector3 g = hit.position;
            if (Mathf.Abs(g.y - groundY) > 0.3f) continue;   // a roof or a shelf, not the floor
            // Body-sized space, clear of beds, desks and walls (doors' trigger volumes don't count)
            if (Physics.CheckCapsule(g + Vector3.up * 0.55f, g + Vector3.up * 1.6f, 0.45f, ~0, QueryTriggerInteraction.Ignore)) continue;
            spot = g;
            return true;
        }
        spot = c;
        return false;
    }

    private static Transform FindInScene(UnityEngine.SceneManagement.Scene scene, string name)
    {
        foreach (var go in scene.GetRootGameObjects())
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
        return null;
    }

    // --- UI: prompt and dialogue box, styled like Minerva's (the prompt boxed for contrast) ---

    private static void BuildUI(Transform parent, out GameObject prompt, out DialoguePlayer dialogue)
    {
        var canvasGO = new GameObject("Elias_UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(parent, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var root = canvasGO.transform;

        var box = Panel("TalkPrompt", root, new Color(0f, 0f, 0f, 0.85f));
        box.rectTransform.sizeDelta = new Vector2(260f, 60f);
        var edge = box.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(1f, 0.78f, 0.35f, 0.8f);
        edge.effectDistance = new Vector2(2f, -2f);
        var pt = Text("Text", box.transform, "E - TALK", 30f, TextAlignmentOptions.Center, new Color(1f, 0.8f, 0.4f));
        pt.fontStyle = FontStyles.Bold;
        Anchor(pt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        prompt = box.gameObject;
        prompt.SetActive(false);

        var panel = Panel("DialoguePanel", root, new Color(0f, 0f, 0f, 0.82f));
        Anchor(panel.rectTransform, new Vector2(0.15f, 0.04f), new Vector2(0.85f, 0.26f), Vector2.zero, Vector2.zero);
        var text = Text("DialogueText", panel.transform, "", 34f, TextAlignmentOptions.TopLeft, Color.white);
        Anchor(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(36f, 50f), new Vector2(-36f, -28f));
        var cont = Text("ContinueHint", panel.transform, "[E] CONTINUE", 22f, TextAlignmentOptions.BottomRight, new Color(0.7f, 0.7f, 0.7f));
        Anchor(cont.rectTransform, Vector2.zero, Vector2.one, new Vector2(36f, 14f), new Vector2(-24f, -14f));
        panel.gameObject.SetActive(false);

        dialogue = canvasGO.AddComponent<DialoguePlayer>();
        var so = new SerializedObject(dialogue);
        so.FindProperty("dialogueText").objectReferenceValue = text;
        so.FindProperty("panel").objectReferenceValue = panel.gameObject;
        so.FindProperty("section").stringValue = "EL1";
        so.FindProperty("playOnStart").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string text, float size, TextAlignmentOptions align, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.text = text;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    private static Image Panel(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static void Anchor(RectTransform rt, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
    }

    private static Transform FindByName(UnityEngine.SceneManagement.Scene scene, string name)
    {
        foreach (var go in scene.GetRootGameObjects())
            if (go.name == name) return go.transform;
        return null;
    }
}
