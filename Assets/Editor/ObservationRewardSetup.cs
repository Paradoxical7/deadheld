using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

// Tools > Deadheld > Build Observation Reward  /  Remove Observation Reward
// Builds (or rebuilds) the scene-root "ObservationReward" in the Observation dome (Z1_Hallway_Observation):
//   a supply crate against a side wall, on the floor's NavMesh, clear of the dome's enemy spawns and doorways,
//   with two kits on top - a Medkit (Medicine x3) and a Stat Boost Kit (+15% crit) - each a RewardChoice with its
//   own boxed "E" prompt, plus one shared confirmation line. Taking either sets observation_reward_taken; both vanish.
// It also takes Medicine out of the Zone 1 inventory's testing list (debugItems), so the medkit choice matters.
// Only touches ObservationReward, its Reward_*.mat materials, and InventoryUI.debugItems.
public static class ObservationRewardSetup
{
    private const string ScenePath = "Assets/Scenes/Zone1_Greybox_Workspace.unity";
    private const string RootName = "ObservationReward";
    private const string AreaName = "Hallway_Observation";
    private const string MedicinePath = "Assets/Items/Medicine.asset";
    private const string TakenFlag = "observation_reward_taken";
    private const float CritBonus = 15f;
    private const int MedicineCount = 3;

    private static readonly Vector3 CrateSize = new Vector3(1.4f, 0.8f, 0.7f);
    private const float SpawnClearance = 3.5f;   // metres from an EnemySpawn
    private const float DoorClearance = 2.5f;    // metres from a doorway (Connector_n)
    private const float WallGap = 0.25f;         // crate back to the wall

    [MenuItem("Tools/Deadheld/Build Observation Reward")]
    public static void Build()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("ObservationRewardSetup: open " + ScenePath + " first.");
            return;
        }
        // Exact name first; otherwise any object (active or not) whose name contains "Observation",
        // skipping this tool's own ObservationReward / ObservationReward_UI objects.
        var area = FindInScene(scene, t => t.name == AreaName)
                ?? FindInScene(scene, t => t.name.Contains("Observation") && !t.name.StartsWith(RootName)
                                           && t.GetComponentsInChildren<Transform>(true).Any(c => c.name == "Floor"));
        if (area == null)
        {
            Debug.LogError("ObservationRewardSetup: no " + AreaName + " in the scene.");
            return;
        }
        var floorT = area.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Floor");
        var floorR = floorT != null ? floorT.GetComponentInChildren<Renderer>() : null;
        if (floorR == null)
        {
            Debug.LogError("ObservationRewardSetup: no Floor renderer under " + area.name + ".");
            return;
        }
        var medicine = AssetDatabase.LoadAssetAtPath<ItemData>(MedicinePath);
        if (medicine == null)
        {
            Debug.LogError("ObservationRewardSetup: no ItemData at " + MedicinePath);
            return;
        }

        Undo.SetCurrentGroupName("Build Observation Reward");
        int group = Undo.GetCurrentGroup();

        var old = FindByName(scene, RootName);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

        var avoid = area.GetComponentsInChildren<Transform>(true)
            .Where(t => t.name.StartsWith("EnemySpawn_")).Select(t => (t.position, SpawnClearance))
            .Concat(area.GetComponentsInChildren<Transform>(true)
            .Where(t => t.name.StartsWith("Connector_")).Select(t => (t.position, DoorClearance))).ToList();

        if (!FindSpot(floorR.bounds, avoid, out var spot, out var rot))
        {
            Debug.LogError("ObservationRewardSetup: no clear spot for the crate in " + area.name +
                           " (needs NavMesh, a wall nearby, and room clear of the enemy spawns/doorways). Nothing built.");
            Undo.CollapseUndoOperations(group);
            return;
        }

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build Observation Reward");
        root.transform.SetPositionAndRotation(spot, rot);

        // Crate (local +z faces into the room)
        var crate = Cube("Crate", root.transform, new Vector3(0f, CrateSize.y * 0.5f, 0f), CrateSize,
                         GetMaterial("Assets/Materials/Reward_Crate.mat", new Color(0.22f, 0.26f, 0.24f), Color.black), true);
        var obstacle = crate.AddComponent<NavMeshObstacle>();
        obstacle.carving = true;
        obstacle.size = Vector3.one;   // the cube's own unit size, scaled with it

        var light = new GameObject("RewardLight").AddComponent<Light>();
        light.transform.SetParent(root.transform, false);
        light.transform.localPosition = new Vector3(0f, 2f, 0.6f);
        light.type = LightType.Point;
        light.color = new Color(1f, 0.95f, 0.85f);
        light.range = 3.5f;
        light.intensity = 1.6f;

        BuildUI(root.transform, out var medPrompt, out var boostPrompt, out var toast, out var toastRoot);

        float top = CrateSize.y;
        var med = BuildMedkit(root.transform, new Vector3(-0.38f, top, 0.02f));
        var boost = BuildBoostKit(root.transform, new Vector3(0.38f, top, 0.02f));
        Wire(med, RewardChoice.Reward.Medkit, medicine, medPrompt, toast, toastRoot, "MEDKIT ACQUIRED - MEDICINE x" + MedicineCount);
        Wire(boost, RewardChoice.Reward.CritBoost, null, boostPrompt, toast, toastRoot, "+" + CritBonus + "% CRIT CHANCE (PERMANENT)");

        int removed = ClearDebugMedicine(scene, medicine);

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
        Debug.Log($"ObservationRewardSetup: crate built in {area.name} at {spot} facing {rot.eulerAngles.y:0} deg" +
                  (removed > 0 ? $"; removed Medicine from {removed} InventoryUI testing list(s)" : "") +
                  ". Save the scene to keep it.", root);
    }

    [MenuItem("Tools/Deadheld/Remove Observation Reward")]
    public static void Remove()
    {
        var scene = EditorSceneManager.GetActiveScene();
        var old = FindByName(scene, RootName);
        if (old == null) { Debug.Log("ObservationRewardSetup: no " + RootName + " in the scene."); return; }
        Undo.DestroyObjectImmediate(old.gameObject);
        EditorSceneManager.MarkSceneDirty(scene);
    }

    // --- Placement: back against a side wall, kits facing the room ---

    private static bool FindSpot(Bounds floor, List<(Vector3 pos, float r)> avoid, out Vector3 spot, out Quaternion rot)
    {
        float y = floor.max.y;
        Vector3 c = new Vector3(floor.center.x, y, floor.center.z);
        var candidates = new List<Vector3>();
        for (float x = floor.min.x + 0.6f; x <= floor.max.x - 0.6f; x += 0.4f)
            for (float z = floor.min.z + 0.6f; z <= floor.max.z - 0.6f; z += 0.4f)
                candidates.Add(new Vector3(x, y, z));
        // Middle of the room first, so it ends up on a long wall near the centre rather than in a corner
        candidates.Sort((a, b) => (a - c).sqrMagnitude.CompareTo((b - c).sqrMagnitude));

        var dirs = new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
        foreach (var p in candidates)
        {
            if (!NavMesh.SamplePosition(p, out var hit, 0.3f, NavMesh.AllAreas)) continue;
            Vector3 g = hit.position;
            if (Mathf.Abs(g.y - y) > 0.3f) continue;   // the floor, not a ledge or the dome
            if (avoid.Any(a => Flat(a.pos - g) < a.r)) continue;

            foreach (var d in dirs)
            {
                // A wall right behind the crate...
                Vector3 chest = g + Vector3.up * 0.5f;
                float back = CrateSize.z * 0.5f + WallGap + 0.15f;
                if (!Physics.Raycast(chest, -d, out var wall, back + 0.3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Vector3.Dot(wall.normal, d) < 0.8f) continue;   // facing us, a real wall
                // ...pushed up to it
                Vector3 at = g - d * (wall.distance - CrateSize.z * 0.5f - WallGap);
                var r = Quaternion.LookRotation(d);
                // Room for the crate itself
                Vector3 half = CrateSize * 0.5f - new Vector3(0.02f, 0.03f, 0.02f);
                if (Physics.CheckBox(at + Vector3.up * (CrateSize.y * 0.5f + 0.03f), half, r, ~0, QueryTriggerInteraction.Ignore)) continue;
                // Room in front for Simon to stand
                Vector3 front = at + d * 1.2f;
                if (!NavMesh.SamplePosition(front, out var fh, 0.3f, NavMesh.AllAreas) || Mathf.Abs(fh.position.y - y) > 0.3f) continue;
                if (Physics.Linecast(at + Vector3.up, front + Vector3.up, ~0, QueryTriggerInteraction.Ignore)) continue;
                spot = new Vector3(at.x, g.y, at.z);
                rot = r;
                return true;
            }
        }
        spot = Vector3.zero;
        rot = Quaternion.identity;
        return false;
    }

    private static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // --- Kits ---

    private static GameObject BuildMedkit(Transform parent, Vector3 at)
    {
        var kit = new GameObject("Kit_Medkit");
        kit.transform.SetParent(parent, false);
        kit.transform.localPosition = at;
        var white = GetMaterial("Assets/Materials/Reward_Medkit.mat", new Color(0.92f, 0.92f, 0.9f), Color.black);
        var red = GetMaterial("Assets/Materials/Reward_MedCross.mat", new Color(0.85f, 0.1f, 0.1f), new Color(0.6f, 0.05f, 0.05f));
        Cube("Case", kit.transform, new Vector3(0f, 0.11f, 0f), new Vector3(0.5f, 0.22f, 0.36f), white, false);
        Cube("Handle", kit.transform, new Vector3(0f, 0.25f, 0f), new Vector3(0.18f, 0.05f, 0.04f), white, false);
        // Red cross on the lid and on the front
        Cube("CrossLidA", kit.transform, new Vector3(0f, 0.222f, 0f), new Vector3(0.22f, 0.006f, 0.07f), red, false);
        Cube("CrossLidB", kit.transform, new Vector3(0f, 0.222f, 0f), new Vector3(0.07f, 0.006f, 0.22f), red, false);
        Cube("CrossFrontA", kit.transform, new Vector3(0f, 0.11f, 0.181f), new Vector3(0.14f, 0.045f, 0.006f), red, false);
        Cube("CrossFrontB", kit.transform, new Vector3(0f, 0.11f, 0.181f), new Vector3(0.045f, 0.14f, 0.006f), red, false);
        return kit;
    }

    private static GameObject BuildBoostKit(Transform parent, Vector3 at)
    {
        var kit = new GameObject("Kit_StatBoost");
        kit.transform.SetParent(parent, false);
        kit.transform.localPosition = at;
        var shell = GetMaterial("Assets/Materials/Reward_BoostKit.mat", new Color(0.12f, 0.14f, 0.18f), Color.black);
        var glow = GetMaterial("Assets/Materials/Reward_BoostGlow.mat", new Color(0.3f, 0.85f, 1f), new Color(0.3f, 0.85f, 1f) * 2.5f);
        Cube("Case", kit.transform, new Vector3(0f, 0.12f, 0f), new Vector3(0.44f, 0.24f, 0.34f), shell, false);
        Cube("GlowStrip", kit.transform, new Vector3(0f, 0.12f, 0.171f), new Vector3(0.36f, 0.04f, 0.006f), glow, false);
        Cube("Vial", kit.transform, new Vector3(0f, 0.3f, 0f), new Vector3(0.07f, 0.13f, 0.07f), glow, false);
        var l = new GameObject("KitGlow").AddComponent<Light>();
        l.transform.SetParent(kit.transform, false);
        l.transform.localPosition = new Vector3(0f, 0.35f, 0.2f);
        l.type = LightType.Point;
        l.color = new Color(0.3f, 0.85f, 1f);
        l.range = 1.2f;
        l.intensity = 1.2f;
        return kit;
    }

    private static void Wire(GameObject kit, RewardChoice.Reward kind, ItemData item, GameObject prompt, TMP_Text toast, GameObject toastRoot, string confirm)
    {
        var trigger = kit.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, 0.2f, 0.6f);   // reach from in front of the crate
        trigger.radius = 1.1f;

        var rc = kit.AddComponent<RewardChoice>();
        var so = new SerializedObject(rc);
        so.FindProperty("reward").enumValueIndex = (int)kind;
        so.FindProperty("item").objectReferenceValue = item;
        so.FindProperty("itemCount").intValue = MedicineCount;
        so.FindProperty("critBonus").floatValue = CritBonus;
        so.FindProperty("takenFlag").stringValue = TakenFlag;
        so.FindProperty("prompt").objectReferenceValue = prompt;
        so.FindProperty("toast").objectReferenceValue = toast;
        so.FindProperty("toastRoot").objectReferenceValue = toastRoot;
        so.FindProperty("confirmText").stringValue = confirm;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // --- The free testing Medicine ---

    private static int ClearDebugMedicine(UnityEngine.SceneManagement.Scene scene, ItemData medicine)
    {
        int changed = 0;
        foreach (var inv in Object.FindObjectsByType<InventoryUI>(FindObjectsInactive.Include))
        {
            if (inv.gameObject.scene != scene || inv.debugItems == null || !inv.debugItems.Contains(medicine)) continue;
            Undo.RecordObject(inv, "Build Observation Reward");
            inv.debugItems.RemoveAll(i => i == medicine);
            EditorUtility.SetDirty(inv);
            changed++;
        }
        return changed;
    }

    // --- UI ---

    private static void BuildUI(Transform parent, out GameObject medPrompt, out GameObject boostPrompt, out TMP_Text toast,
                                out GameObject toastRoot)
    {
        var canvasGO = new GameObject("ObservationReward_UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(parent, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 55;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var root = canvasGO.transform;

        medPrompt = Prompt(root, "MedkitPrompt", "E - TAKE MEDKIT\n<size=70%>Medicine x" + MedicineCount + "  (only one choice)</size>");
        boostPrompt = Prompt(root, "StatBoostPrompt", "E - TAKE STAT BOOST\n<size=70%>+" + CritBonus + "% crit  (only one choice)</size>");

        // Confirmation line near the top: a container (shown/hidden by RewardChoice) with the dark box, then the text over it
        var holder = new GameObject("Toast", typeof(RectTransform));
        holder.transform.SetParent(root, false);
        var hrt = (RectTransform)holder.transform;
        hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0.8f);
        hrt.sizeDelta = new Vector2(900f, 80f);
        var box = Panel("ToastBox", holder.transform, new Color(0f, 0f, 0f, 0.85f));
        Stretch(box.rectTransform);
        var t = Text("ToastText", holder.transform, "", 36f, new Color(1f, 0.8f, 0.4f));
        t.fontStyle = FontStyles.Bold;
        Stretch(t.rectTransform);
        holder.SetActive(false);
        toastRoot = holder;
        toast = t;
    }

    private static GameObject Prompt(Transform root, string name, string text)
    {
        var box = Panel(name, root, new Color(0f, 0f, 0f, 0.85f));
        box.rectTransform.sizeDelta = new Vector2(420f, 86f);
        var edge = box.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(1f, 0.78f, 0.35f, 0.8f);
        edge.effectDistance = new Vector2(2f, -2f);
        var t = Text("Text", box.transform, text, 30f, new Color(1f, 0.8f, 0.4f));
        t.fontStyle = FontStyles.Bold;
        Stretch(t.rectTransform);
        box.gameObject.SetActive(false);
        return box.gameObject;
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.text = text;
        t.fontSize = size;
        t.alignment = TextAlignmentOptions.Center;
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

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // --- Helpers ---

    private static GameObject Cube(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat, bool keepCollider)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    private static Transform FindInScene(UnityEngine.SceneManagement.Scene scene, System.Func<Transform, bool> match)
    {
        foreach (var go in scene.GetRootGameObjects())
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (match(t)) return t;
        return null;
    }

    private static Transform FindByName(UnityEngine.SceneManagement.Scene scene, string name)
    {
        foreach (var go in scene.GetRootGameObjects())
            if (go.name == name) return go.transform;
        return null;
    }

    private static Material GetMaterial(string path, Color color, Color emission)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (emission != Color.black && mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission);
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
