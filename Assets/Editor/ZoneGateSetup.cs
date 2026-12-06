using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

// One-click setup for the Zone 1 ID-card gate puzzle. Everything it creates goes under one "ZoneGate" root,
// which Build deletes and recreates, so it is safe to run again. It never touches NPC_HubLock (Minerva, the hub
// doors, the map UI), the Room 01 keypad or the battle scene.
//   ZoneGate/Doors        sliding doors in the room doorways, each with its lock (SlidingDoors.UnlockFlag)
//   ZoneGate/Security_Roster     crew roster clipboard lying on Security's desk (StoryPickup);
//                                the first read adds Simon's memory line
//   ZoneGate/ZoneGate_UI  door notice label, Lab keypad (LabKeypad), roster panel
// It also moves Enemy_petrol + Patrol_A/B/C into the Lab and gives the enemy the Lab enemy id
// (GameManager.LabEnemyId); those stay where they are on Remove.
public static class ZoneGateSetup
{
    private const string ScenePath = "Assets/Scenes/Zone1_Greybox_Workspace.unity";
    private const string RootName = "ZoneGate";
    private const string DoorPrefabPath = "Assets/Prefabs/Doors/SlidingDoor_Double.prefab";
    private const string BoardMatPath = "Assets/Materials/Roster_Clipboard.mat";
    private const string PaperMatPath = "Assets/Materials/Roster_Paper.mat";
    private const string ClipMatPath = "Assets/Materials/Roster_Clip.mat";
    private const string DeskMatPath = "Assets/Materials/Roster_Desk.mat";   // only if Security has no desk
    private const string EnemyName = "Enemy_petrol";
    private const string MemoryFlag = "remembered_name";

    private const string LockdownHint = "SEALED - GET ACCESS FROM THE LAB";

    // Room doorways are 2 m wide (the door's own width) and as tall as the hub's, whose doors use y 1.2.
    private static readonly Vector3 DoorScale = new Vector3(1f, 1.2f, 1f);
    private const float WallInset = 0.15f;   // doors sit in the middle of the 0.3 m wall, like the hub doors

    private enum Lock { Open, LabKeypad, LabSealed, Lockdown, Sealed }

    // Door name, the room it belongs to (name fragment under Zone1_Updated/Rooms), the doorway's world (x, z), lock.
    private static readonly (string name, string room, Vector2 at, Lock lockKind)[] Doors =
    {
        ("Door_Security_North", "Security", new Vector2(25f, 3f), Lock.Open),        // -> hub south
        ("Door_Security_West", "Security", new Vector2(20f, -1f), Lock.Open),        // -> Cryo's east hallway
        ("Door_Lab_West", "Lab", new Vector2(-7.5f, 53f), Lock.LabKeypad),           // -> Minerva's corridor
        ("Door_Lab_North", "Lab", new Vector2(-0.5f, 62f), Lock.LabKeypad),          // -> top loop
        ("Door_Lab_East", "Lab", new Vector2(6.5f, 53f), Lock.LabKeypad),            // -> z 53 hallway, hub north
        ("Door_Medical_West", "Medical", new Vector2(39.8f, 21.5f), Lock.Lockdown),  // -> hub east
        ("Door_Medical_East", "Medical", new Vector2(49.8f, 21.5f), Lock.Lockdown),  // -> east corridor
        ("Door_Storage", "Storage", new Vector2(-8f, 33f), Lock.Lockdown),           // -> west corridor
        ("Door_CrewQuarters_North", "CrewQuarters", new Vector2(57.3f, 15.5f), Lock.Lockdown),
        ("Door_CrewQuarters_South", "CrewQuarters", new Vector2(57.3f, 1.5f), Lock.Lockdown),
        ("Door_Boss", "Boss", new Vector2(57.3f, 76f), Lock.Sealed),
    };

    // Inside the Lab (floor about x -7.5..6.5, z 47.5..58.5), clear of the doorways.
    private static readonly Vector3 EnemySpot = new Vector3(-0.5f, 0f, 53f);
    private static readonly (string name, Vector3 pos)[] PatrolSpots =
    {
        ("Patrol_A", new Vector3(-4.5f, 0f, 50f)),
        ("Patrol_B", new Vector3(3.5f, 0f, 50f)),
        ("Patrol_C", new Vector3(-0.5f, 0f, 56.5f)),
    };
    private const float MaxSnap = 1.5f;

    private const string RosterText =
        "<b>SECURITY RECORDS - CREW ROSTER</b>\n" +
        "<size=75%><color=#8FB3C8>ZONE 1 - ACTIVE CREW</color></size>\n\n" +
        "Mara Okafor - 63058\n" +
        "Daniel Reyes - 40822\n" +
        "Ingrid Solberg - 75310\n" +
        "Tomas Weller - 18663\n" +
        "Priya Nandakumar - 50386\n" +
        "Simon Hale - 29147\n" +
        "Elias Brandt - 84205\n" +
        "Hana Mori - 36580";
    private const string MemoryText = "Simon: Simon Hale... that's me.";

    [MenuItem("Tools/Deadheld/Build ID Gate Puzzle")]
    public static void Build()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("ZoneGateSetup: open " + ScenePath + " first.");
            return;
        }
        var level = FindByName(scene, "Zone1_Updated");
        var rooms = level != null ? level.Find("Rooms") : null;
        if (rooms == null)
        {
            Debug.LogError("ZoneGateSetup: no Zone1_Updated/Rooms in the scene.");
            return;
        }
        var doorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DoorPrefabPath);
        if (doorPrefab == null)
        {
            Debug.LogError("ZoneGateSetup: no door prefab at " + DoorPrefabPath);
            return;
        }
        Undo.SetCurrentGroupName("Build ID Gate Puzzle");
        int group = Undo.GetCurrentGroup();

        var old = FindByName(scene, RootName);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build ID Gate Puzzle");

        var ui = BuildUI(root.transform, out var noticeRoot, out var noticeText, out var keypad,
                         out var rosterPanel, out var rosterText, out var rosterPrompt);

        int built = BuildDoors(root.transform, rooms, doorPrefab, noticeRoot, noticeText, keypad);
        BuildRoster(root.transform, rooms, rosterPrompt, rosterPanel, rosterText);
        MoveEnemyIntoLab();

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = root;
        Debug.Log("ZoneGateSetup: built " + built + "/" + Doors.Length + " doors, the Security roster, the Lab keypad. Save the scene to keep it.");
    }

    [MenuItem("Tools/Deadheld/Remove ID Gate Puzzle")]
    public static void Remove()
    {
        var scene = EditorSceneManager.GetActiveScene();
        var root = FindByName(scene, RootName);
        if (root == null)
        {
            Debug.Log("ZoneGateSetup: nothing to remove.");
            return;
        }
        Undo.DestroyObjectImmediate(root.gameObject);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("ZoneGateSetup: removed " + RootName + " (the enemy stays in the Lab). Save the scene to keep it removed.");
    }

    // --- Doors ---

    private static int BuildDoors(Transform parent, Transform rooms, GameObject prefab,
                                  GameObject noticeRoot, TMP_Text noticeText, LabKeypad keypad)
    {
        var group = new GameObject("Doors");
        group.transform.SetParent(parent, false);
        int built = 0;

        foreach (var d in Doors)
        {
            var room = FindRoom(rooms, d.room);
            if (room == null) { Debug.LogError("ZoneGateSetup: no room matching '" + d.room + "' - skipped " + d.name); continue; }
            var connector = NearestConnector(room, d.at, out float dist);
            if (connector == null || dist > 1.5f)
            {
                Debug.LogError("ZoneGateSetup: no doorway (Connector_n) of " + room.name + " near " + d.at + " - skipped " + d.name);
                continue;
            }

            // Which wall the doorway is in, from where it sits relative to the room's middle.
            Vector3 c = connector.position;
            Vector3 fromRoom = c - room.position;
            bool wallAlongZ = Mathf.Abs(fromRoom.x) > Mathf.Abs(fromRoom.z);   // east/west wall
            Vector3 inward = wallAlongZ ? new Vector3(-Mathf.Sign(fromRoom.x), 0f, 0f)
                                        : new Vector3(0f, 0f, -Mathf.Sign(fromRoom.z));
            Vector3 pos = new Vector3(c.x, room.position.y, c.z) + inward * WallInset;
            float yaw = wallAlongZ ? 90f : 0f;

            var door = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group.transform);
            door.name = d.name;
            door.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            door.transform.localScale = DoorScale;

            var sliding = door.GetComponentInChildren<SlidingDoors>();
            var so = new SerializedObject(sliding);
            so.FindProperty("openByProximity").boolValue = true;
            so.FindProperty("requiresUnlock").boolValue = d.lockKind != Lock.Open;
            if (d.lockKind != Lock.Open)
                so.FindProperty("unlockFlag").enumValueIndex = (int)ToFlag(d.lockKind);
            so.ApplyModifiedPropertiesWithoutUndo();

            if (d.lockKind != Lock.Open)
            {
                var notice = door.AddComponent<DoorNotice>();
                var nso = new SerializedObject(notice);
                nso.FindProperty("door").objectReferenceValue = sliding;
                nso.FindProperty("noticeRoot").objectReferenceValue = noticeRoot;
                nso.FindProperty("noticeText").objectReferenceValue = noticeText;
                if (d.lockKind == Lock.LabKeypad) nso.FindProperty("keypad").objectReferenceValue = keypad;
                // The rooms the Lab fight opens point the player at the Lab (the Boss door keeps the default).
                if (d.lockKind == Lock.Lockdown) nso.FindProperty("lockdownText").stringValue = LockdownHint;
                nso.ApplyModifiedPropertiesWithoutUndo();
            }
            built++;
        }
        return built;
    }

    private static SlidingDoors.UnlockFlag ToFlag(Lock l)
    {
        switch (l)
        {
            case Lock.LabKeypad: return SlidingDoors.UnlockFlag.LabKeypad;
            case Lock.LabSealed: return SlidingDoors.UnlockFlag.LabSealed;
            case Lock.Lockdown: return SlidingDoors.UnlockFlag.Lockdown;
            default: return SlidingDoors.UnlockFlag.Sealed;
        }
    }

    private static Transform FindRoom(Transform rooms, string fragment)
    {
        foreach (Transform t in rooms)
            if (t.name.Contains("Room_") && t.name.Contains(fragment)) return t;
        return null;
    }

    private static Transform NearestConnector(Transform room, Vector2 at, out float best)
    {
        Transform found = null;
        best = float.MaxValue;
        foreach (var t in room.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Connector_")) continue;
            float d = Vector2.Distance(new Vector2(t.position.x, t.position.z), at);
            if (d < best) { best = d; found = t; }
        }
        return found;
    }

    // --- Security roster (clipboard on a desk) ---

    // Clipboard footprint (x = width, z = length) and the clear gap kept around it.
    private const float BoardWidth = 0.32f, BoardLength = 0.42f, BoardGap = 0.05f;

    private static void BuildRoster(Transform parent, Transform rooms, GameObject prompt, GameObject panel, TMP_Text text)
    {
        var security = FindRoom(rooms, "Security");
        if (security == null) { Debug.LogError("ZoneGateSetup: no Security room - no roster."); return; }
        var floor = FloorBounds(security);

        // The room's own desk (or a table); otherwise a small desk of ours just inside the hub-side doorway.
        var desk = FindDesk(security);
        Bounds deskBounds;
        if (desk != null) deskBounds = RenderBounds(desk);
        else
        {
            desk = BuildDesk(parent, security, floor);
            deskBounds = RenderBounds(desk);
            Debug.Log("ZoneGateSetup: Security has no desk or table prop - added Roster_Desk at " + desk.position + ".", desk);
        }

        // The desk's front: the side facing the middle of the room, i.e. towards whoever walks in.
        Vector3 toRoom = floor.center - deskBounds.center;
        Vector3 front = Mathf.Abs(toRoom.x) > Mathf.Abs(toRoom.z)
            ? new Vector3(Mathf.Sign(toRoom.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(toRoom.z));

        Vector3 pos = FindDeskSpot(desk, deskBounds, security, front);
        // Lying flat, its top edge towards the back of the desk, so it reads the right way up from the front.
        var rot = Quaternion.LookRotation(-front, Vector3.up);

        var roster = new GameObject("Security_Roster");
        roster.transform.SetParent(parent, false);
        roster.transform.SetPositionAndRotation(pos, rot);

        var board = GameObject.CreatePrimitive(PrimitiveType.Cube);
        board.name = "Clipboard";
        Object.DestroyImmediate(board.GetComponent<Collider>());
        board.transform.SetParent(roster.transform, false);
        board.transform.localPosition = new Vector3(0f, 0.01f, 0f);
        board.transform.localScale = new Vector3(BoardWidth, 0.02f, BoardLength);
        board.GetComponent<Renderer>().sharedMaterial = GetMaterial(BoardMatPath, new Color(0.35f, 0.22f, 0.12f), Color.black);

        // The sheet glows faintly so it catches the eye in the dark room.
        var paper = GameObject.CreatePrimitive(PrimitiveType.Cube);
        paper.name = "Paper";
        Object.DestroyImmediate(paper.GetComponent<Collider>());
        paper.transform.SetParent(roster.transform, false);
        paper.transform.localPosition = new Vector3(0f, 0.023f, -0.015f);
        paper.transform.localScale = new Vector3(BoardWidth - 0.04f, 0.004f, BoardLength - 0.07f);
        paper.GetComponent<Renderer>().sharedMaterial = GetMaterial(PaperMatPath, new Color(0.92f, 0.9f, 0.82f), new Color(0.55f, 0.53f, 0.45f));

        // Printed lines on the sheet (dark strips), so it reads as a list from a distance.
        for (int i = 0; i < 8; i++)
        {
            var line = GameObject.CreatePrimitive(PrimitiveType.Cube);
            line.name = "Line_" + (i + 1);
            Object.DestroyImmediate(line.GetComponent<Collider>());
            line.transform.SetParent(roster.transform, false);
            line.transform.localPosition = new Vector3(-0.02f, 0.0255f, 0.09f - i * 0.035f);
            line.transform.localScale = new Vector3(BoardWidth - 0.12f, 0.001f, 0.008f);
            line.GetComponent<Renderer>().sharedMaterial = GetMaterial(BoardMatPath, new Color(0.35f, 0.22f, 0.12f), Color.black);
        }

        var clip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        clip.name = "Clip";
        Object.DestroyImmediate(clip.GetComponent<Collider>());
        clip.transform.SetParent(roster.transform, false);
        clip.transform.localPosition = new Vector3(0f, 0.03f, BoardLength * 0.5f - 0.03f);
        clip.transform.localScale = new Vector3(0.12f, 0.02f, 0.05f);
        clip.GetComponent<Renderer>().sharedMaterial = GetMaterial(ClipMatPath, new Color(0.7f, 0.72f, 0.75f), Color.black);

        // A soft light just above it, so it stands out on the desk.
        var lightGO = new GameObject("RosterLight");
        lightGO.transform.SetParent(roster.transform, false);
        lightGO.transform.localPosition = new Vector3(0f, 0.7f, 0f);
        var light = lightGO.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.93f, 0.8f);
        light.range = 2.2f;
        light.intensity = 1.6f;

        var anchor = new GameObject("PromptAnchor");
        anchor.transform.SetParent(roster.transform, false);
        // Just in front of the desk's edge and low (local -z is the desk's front), so it sits below the bright wall screens.
        anchor.transform.localPosition = new Vector3(0f, 0.4f, -0.55f);

        // Reach from in front of the desk.
        var trigger = roster.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.radius = 1.6f;
        trigger.center = Vector3.zero;

        Debug.Log("ZoneGateSetup: crew roster placed on " + desk.name + " in " + security.name + " at " + pos +
                  ", facing the room (" + front + ").", roster);

        var so = new SerializedObject(roster.AddComponent<StoryPickup>());
        so.FindProperty("documentText").stringValue = RosterText;
        so.FindProperty("staysAfterUse").boolValue = true;   // re-readable
        so.FindProperty("firstTimeText").stringValue = MemoryText;
        so.FindProperty("firstTimeFlag").stringValue = MemoryFlag;
        so.FindProperty("prompt").objectReferenceValue = prompt;
        so.FindProperty("promptAnchor").objectReferenceValue = anchor.transform;
        so.FindProperty("textPanel").objectReferenceValue = panel;
        so.FindProperty("panelText").objectReferenceValue = text;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // A prop named desk* in the room, else one named *Table*.
    private static Transform FindDesk(Transform room)
    {
        Transform table = null;
        foreach (var t in room.GetComponentsInChildren<Transform>(true))
        {
            if (!t.gameObject.activeInHierarchy) continue;
            string n = t.name.ToLowerInvariant();
            if (n.StartsWith("desk") && t.GetComponentInChildren<MeshRenderer>() != null) return t;
            if (table == null && n.Contains("table") && t.GetComponentInChildren<MeshRenderer>() != null) table = t;
        }
        return table;
    }

    private static Bounds RenderBounds(Transform t)
    {
        var rs = t.GetComponentsInChildren<MeshRenderer>();
        var b = rs.Length > 0 ? rs[0].bounds : new Bounds(t.position, Vector3.zero);
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // A clear, flat spot on the desk's work surface, as close to its front-centre as possible.
    // The surface comes from raycasting the desk's collider (so a raised back panel isn't mistaken for it);
    // anything already lying on the desk (mug, plate, drink...) is avoided.
    private static Vector3 FindDeskSpot(Transform desk, Bounds b, Transform room, Vector3 front)
    {
        Physics.SyncTransforms();
        bool alongX = Mathf.Abs(front.x) > 0.5f;   // the board's length runs front-to-back
        float halfX = (alongX ? BoardLength : BoardWidth) * 0.5f + BoardGap;
        float halfZ = (alongX ? BoardWidth : BoardLength) * 0.5f + BoardGap;

        // Surface height: the most common hit height on the desk's own collider.
        var heights = new Dictionary<int, int>();
        for (float x = b.min.x + 0.05f; x < b.max.x; x += 0.1f)
            for (float z = b.min.z + 0.05f; z < b.max.z; z += 0.1f)
                if (DeskHeight(desk, b, new Vector3(x, 0f, z), out float h))
                {
                    int key = Mathf.RoundToInt(h * 50f);   // 2 cm buckets
                    heights[key] = heights.TryGetValue(key, out int c) ? c + 1 : 1;
                }
        float surface = b.max.y;
        int best = 0;
        foreach (var kv in heights) if (kv.Value > best) { best = kv.Value; surface = kv.Key / 50f; }
        bool hasCollider = heights.Count > 0;
        if (!hasCollider)
            Debug.LogWarning("ZoneGateSetup: " + desk.name + " has no collider to read its surface from - using the top of its bounds.");

        // Things already on the desk: renderers sitting on the surface, not part of the desk itself.
        var clutter = new List<Bounds>();
        foreach (var r in room.GetComponentsInChildren<MeshRenderer>())
        {
            if (r.transform.IsChildOf(desk) || !r.enabled) continue;
            var rb = r.bounds;
            if (rb.min.y < surface - 0.1f || rb.min.y > surface + 0.3f) continue;
            if (rb.max.x < b.min.x || rb.min.x > b.max.x || rb.max.z < b.min.z || rb.min.z > b.max.z) continue;
            clutter.Add(rb);
        }

        Vector3 frontEdge = new Vector3(
            front.x != 0f ? (front.x > 0f ? b.max.x : b.min.x) : b.center.x, surface,
            front.z != 0f ? (front.z > 0f ? b.max.z : b.min.z) : b.center.z);

        Vector3 bestSpot = Vector3.zero;
        float bestScore = float.MaxValue;
        for (float x = b.min.x + halfX; x <= b.max.x - halfX; x += 0.05f)
            for (float z = b.min.z + halfZ; z <= b.max.z - halfZ; z += 0.05f)
            {
                var p = new Vector3(x, surface, z);
                if (hasCollider && !Supported(desk, b, p, halfX - BoardGap, halfZ - BoardGap, surface)) continue;
                if (Blocked(clutter, p, halfX, halfZ)) continue;
                // Close to the front edge first, then close to the middle.
                float score = Vector3.Distance(p, frontEdge);
                if (score < bestScore) { bestScore = score; bestSpot = p; }
            }

        if (bestScore == float.MaxValue)
        {
            Debug.LogWarning("ZoneGateSetup: no clear flat spot on " + desk.name + " - the roster goes at its front-centre; check it in the Scene view.");
            return frontEdge - front * (halfZ + 0.1f);
        }
        return bestSpot;
    }

    // Height of the desk's own collider straight below p (ignores everything else).
    private static bool DeskHeight(Transform desk, Bounds b, Vector3 p, out float h)
    {
        h = 0f;
        var from = new Vector3(p.x, b.max.y + 1f, p.z);
        float top = float.MinValue;
        foreach (var hit in Physics.RaycastAll(from, Vector3.down, b.size.y + 2f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider.transform.IsChildOf(desk) && hit.point.y > top) top = hit.point.y;
        if (top == float.MinValue) return false;
        h = top;
        return true;
    }

    // All four corners and the middle rest on the work surface (no edge overhang, no raised parts).
    private static bool Supported(Transform desk, Bounds b, Vector3 p, float hx, float hz, float surface)
    {
        Vector3[] pts = { p, p + new Vector3(hx, 0f, hz), p + new Vector3(-hx, 0f, hz), p + new Vector3(hx, 0f, -hz), p + new Vector3(-hx, 0f, -hz) };
        foreach (var q in pts)
            if (!DeskHeight(desk, b, q, out float h) || Mathf.Abs(h - surface) > 0.03f) return false;
        return true;
    }

    private static bool Blocked(List<Bounds> clutter, Vector3 p, float hx, float hz)
    {
        foreach (var c in clutter)
            if (p.x + hx > c.min.x && p.x - hx < c.max.x && p.z + hz > c.min.z && p.z - hz < c.max.z) return true;
        return false;
    }

    // Fallback when the room has no desk or table: a plain desk just inside the hub-side doorway, to one side of it.
    private static Transform BuildDesk(Transform parent, Transform room, Bounds floor)
    {
        Transform door = null;
        foreach (var t in room.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("Connector_") && (door == null || t.position.z > door.position.z)) door = t;   // the north (hub) doorway
        Vector3 entry = door != null ? door.position : floor.center;
        Vector3 pos = new Vector3(entry.x + 1.4f, floor.max.y, entry.z - 1.8f);

        var desk = new GameObject("Roster_Desk");
        desk.transform.SetParent(parent, false);
        desk.transform.position = pos;
        var mat = GetMaterial(DeskMatPath, new Color(0.22f, 0.24f, 0.27f), Color.black);

        var top = GameObject.CreatePrimitive(PrimitiveType.Cube);   // keeps its BoxCollider: the surface raycast hits it
        top.name = "Top";
        top.transform.SetParent(desk.transform, false);
        top.transform.localPosition = new Vector3(0f, 0.76f, 0f);
        top.transform.localScale = new Vector3(1.2f, 0.05f, 0.65f);
        top.GetComponent<Renderer>().sharedMaterial = mat;
        foreach (var leg in new[] { new Vector2(-0.55f, -0.28f), new Vector2(0.55f, -0.28f), new Vector2(-0.55f, 0.28f), new Vector2(0.55f, 0.28f) })
        {
            var l = GameObject.CreatePrimitive(PrimitiveType.Cube);
            l.name = "Leg";
            Object.DestroyImmediate(l.GetComponent<Collider>());
            l.transform.SetParent(desk.transform, false);
            l.transform.localPosition = new Vector3(leg.x, 0.37f, leg.y);
            l.transform.localScale = new Vector3(0.05f, 0.74f, 0.05f);
            l.GetComponent<Renderer>().sharedMaterial = mat;
        }
        return desk.transform;
    }

    private static Bounds FloorBounds(Transform room)
    {
        bool any = false;
        var b = new Bounds(room.position, Vector3.zero);
        foreach (var r in room.GetComponentsInChildren<MeshRenderer>())
        {
            bool floor = false;
            for (var t = r.transform; t != null && t != room.parent; t = t.parent)
                if (t.name.StartsWith("Floor")) { floor = true; break; }
            if (!floor) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        if (!any) Debug.LogWarning("ZoneGateSetup: no floor found under " + room.name + " - using its pivot.");
        return b;
    }

    // --- Enemy ---

    private static void MoveEnemyIntoLab()
    {
        GameObject enemy = null;
        foreach (var ai in Object.FindObjectsByType<EnemyAI>(FindObjectsInactive.Include))
        {
            if (ai.gameObject.name != EnemyName) continue;
            if (enemy != null) { Debug.LogError("ZoneGateSetup: more than one " + EnemyName + " - enemy not moved."); return; }
            enemy = ai.gameObject;
        }
        if (enemy == null) { Debug.LogError("ZoneGateSetup: no " + EnemyName + " with EnemyAI - enemy not moved."); return; }

        var points = new Transform[PatrolSpots.Length];
        for (int i = 0; i < PatrolSpots.Length; i++)
        {
            var go = GameObject.Find(PatrolSpots[i].name);
            if (go == null) { Debug.LogError("ZoneGateSetup: can't find " + PatrolSpots[i].name + " - enemy not moved."); return; }
            points[i] = go.transform;
        }

        // Check every target against the baked NavMesh before moving anything.
        if (!OnNavMesh(EnemySpot, "enemy", out var enemyHit)) return;
        var hits = new Vector3[PatrolSpots.Length];
        for (int i = 0; i < PatrolSpots.Length; i++)
            if (!OnNavMesh(PatrolSpots[i].pos, PatrolSpots[i].name, out hits[i])) return;

        var t = enemy.transform;
        float pivotHeight = NavMesh.SamplePosition(t.position, out var oldHit, 2f, NavMesh.AllAreas)
            ? t.position.y - oldHit.position.y : t.position.y;
        Vector3 face = new Vector3(-7.5f, 0f, 53f) - EnemySpot;   // watching the keypad door
        face.y = 0f;

        Undo.RecordObject(t, "Move enemy into Lab");
        t.SetPositionAndRotation(enemyHit + Vector3.up * pivotHeight, Quaternion.LookRotation(face));
        for (int i = 0; i < points.Length; i++)
        {
            Undo.RecordObject(points[i], "Move enemy into Lab");
            points[i].position = hits[i];
        }

        // Its own id: only this enemy lifts the lockdown, and a won fight keeps it gone (EnemyID.Start).
        var id = enemy.GetComponent<EnemyID>();
        if (id == null) id = Undo.AddComponent<EnemyID>(enemy);
        var so = new SerializedObject(id);
        so.FindProperty("id").stringValue = GameManager.LabEnemyId;
        so.ApplyModifiedProperties();

        // Locked in until the crew ID opens the Lab: no chase or fight through the walls before that.
        var aiSo = new SerializedObject(enemy.GetComponent<EnemyAI>());
        aiSo.FindProperty("waitsForLabAccess").boolValue = true;
        aiSo.ApplyModifiedProperties();

        Debug.Log("ZoneGateSetup: " + EnemyName + " moved into the Lab at " + t.position + " (id " + GameManager.LabEnemyId + ").", enemy);
    }

    private static bool OnNavMesh(Vector3 spot, string what, out Vector3 snapped)
    {
        if (NavMesh.SamplePosition(spot, out var hit, MaxSnap, NavMesh.AllAreas))
        {
            snapped = hit.position;
            return true;
        }
        snapped = spot;
        Debug.LogError($"ZoneGateSetup: no baked NavMesh within {MaxSnap} m of {spot} ({what}) - enemy not moved. " +
                       "Re-bake the Zone 1 NavMesh, then run Build ID Gate Puzzle again.");
        return false;
    }

    // --- UI ---

    private static GameObject BuildUI(Transform parent, out GameObject noticeRoot, out TMP_Text noticeText,
                                      out LabKeypad keypad, out GameObject rosterPanel, out TMP_Text rosterText,
                                      out GameObject rosterPrompt)
    {
        var canvasGO = new GameObject("ZoneGate_UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(parent, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;   // over NPC_UI (50), under the intro overlay (900)
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var root = canvasGO.transform;

        // Door notice: floats over the door, moved by DoorNotice.
        var notice = Panel("DoorNotice", root, new Color(0f, 0f, 0f, 0.75f));
        notice.rectTransform.sizeDelta = new Vector2(820f, 100f);
        noticeText = Text("Text", notice.transform, "", 30f, TextAlignmentOptions.Center, new Color(1f, 0.78f, 0.35f));
        noticeText.fontStyle = FontStyles.Bold;
        Stretch(noticeText.rectTransform, new Vector2(16f, 8f));
        noticeRoot = notice.gameObject;
        noticeRoot.SetActive(false);

        // Lab keypad.
        var pad = Panel("LabKeypadPanel", root, new Color(0.05f, 0.07f, 0.09f, 0.95f));
        pad.rectTransform.sizeDelta = new Vector2(560f, 820f);
        var title = Text("Title", pad.transform, "LAB ACCESS - CREW ID", 32f, TextAlignmentOptions.Center, new Color(0.67f, 0.84f, 0.93f));
        title.fontStyle = FontStyles.Bold;
        Place(title.rectTransform, new Vector2(0f, 360f), new Vector2(520f, 50f));

        var screenBg = Panel("DisplayBg", pad.transform, new Color(0f, 0f, 0f, 0.9f));
        Place(screenBg.rectTransform, new Vector2(0f, 275f), new Vector2(440f, 100f));
        var display = Text("Display", screenBg.transform, "_ _ _ _ _", 64f, TextAlignmentOptions.Center, new Color(0.45f, 1f, 0.75f));
        Stretch(display.rectTransform, Vector2.zero);
        var message = Text("Message", pad.transform, "", 30f, TextAlignmentOptions.Center, new Color(1f, 0.35f, 0.3f));
        message.fontStyle = FontStyles.Bold;
        Place(message.rectTransform, new Vector2(0f, 195f), new Vector2(520f, 44f));

        string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "Clear", "0", "Enter" };
        for (int i = 0; i < keys.Length; i++)
        {
            int col = i % 3, row = i / 3;
            string label = keys[i] == "Clear" ? "CLR" : keys[i] == "Enter" ? "ENT" : keys[i];
            Color bg = keys[i] == "Enter" ? new Color(0.15f, 0.4f, 0.25f) : keys[i] == "Clear" ? new Color(0.4f, 0.18f, 0.15f) : new Color(0.16f, 0.2f, 0.25f);
            var b = KeyButton("Key_" + keys[i], pad.transform, label, bg);
            Place((RectTransform)b.transform, new Vector2((col - 1) * 150f, 95f - row * 115f), new Vector2(130f, 100f));
        }
        var back = KeyButton("Key_Back", pad.transform, "BACK", new Color(0.2f, 0.2f, 0.2f));
        Place((RectTransform)back.transform, new Vector2(0f, -360f), new Vector2(200f, 56f));
        var hint = Text("Hint", pad.transform, "TYPE OR CLICK - ENTER TO SUBMIT - ESC TO BACK OUT", 18f, TextAlignmentOptions.Center, new Color(0.6f, 0.6f, 0.6f));
        Place(hint.rectTransform, new Vector2(0f, -305f), new Vector2(540f, 30f));
        pad.gameObject.SetActive(false);

        keypad = canvasGO.AddComponent<LabKeypad>();
        var kso = new SerializedObject(keypad);
        kso.FindProperty("panel").objectReferenceValue = pad.gameObject;
        kso.FindProperty("display").objectReferenceValue = display;
        kso.FindProperty("message").objectReferenceValue = message;
        kso.ApplyModifiedPropertiesWithoutUndo();

        // Roster reader: big and centred so all 8 lines read clearly.
        var roster = Panel("RosterPanel", root, new Color(0.03f, 0.05f, 0.07f, 0.94f));
        roster.rectTransform.sizeDelta = new Vector2(1000f, 700f);
        rosterText = Text("RosterText", roster.transform, "", 38f, TextAlignmentOptions.TopLeft, Color.white);
        rosterText.lineSpacing = 12f;
        Stretch(rosterText.rectTransform, new Vector2(60f, 50f));
        var cont = Text("ContinueHint", roster.transform, "[E] CONTINUE", 22f, TextAlignmentOptions.BottomRight, new Color(0.7f, 0.7f, 0.7f));
        Stretch(cont.rectTransform, new Vector2(30f, 20f));
        rosterPanel = roster.gameObject;
        rosterPanel.SetActive(false);

        // The roster's own "E" prompt: dark box, light edge, amber text, readable over the bright wall screens.
        var prompt = Panel("RosterPrompt", root, new Color(0f, 0f, 0f, 0.85f));
        prompt.rectTransform.sizeDelta = new Vector2(380f, 64f);
        var edge = prompt.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(1f, 0.78f, 0.35f, 0.8f);
        edge.effectDistance = new Vector2(2f, -2f);
        var promptText = Text("Text", prompt.transform, "E - READ ROSTER", 30f, TextAlignmentOptions.Center, new Color(1f, 0.8f, 0.4f));
        promptText.fontStyle = FontStyles.Bold;
        Stretch(promptText.rectTransform, Vector2.zero);
        rosterPrompt = prompt.gameObject;
        rosterPrompt.SetActive(false);

        return canvasGO;
    }

    private static Button KeyButton(string name, Transform parent, string label, Color bg)
    {
        var img = Panel(name, parent, bg);
        img.raycastTarget = true;
        var b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        b.navigation = new Navigation { mode = Navigation.Mode.None };   // keys never move UI focus
        var colors = b.colors;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
        b.colors = colors;
        var t = Text("Label", img.transform, label, 40f, TextAlignmentOptions.Center, Color.white);
        t.fontStyle = FontStyles.Bold;
        Stretch(t.rectTransform, Vector2.zero);
        return b;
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

    private static void Place(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private static void Stretch(RectTransform rt, Vector2 padding)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = padding;
        rt.offsetMax = -padding;
    }

    // --- Helpers ---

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
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        return mat;
    }
}
