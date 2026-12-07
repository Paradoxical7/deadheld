using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

// Tools > Deadheld > Build Crew Quarters Enemy  /  Remove Crew Quarters Enemy
// Copies the Lab enemy (same model, EnemyAI, sight, battle trigger, role/stage) into Crew Quarters as
// "Enemy_Crew" with EnemyID "Crew_Enemy" and its own patrol points ("Enemy_Crew_Patrol").
// Beating it never touches the Lab lockdown; GameManager.MarkEnemyDefeated gives its one-time boost.
// Re-runnable: removes the previous copy and its patrol points first. Never modifies the Lab enemy.
public static class CrewEnemySetup
{
    private const string ScenePath = "Assets/Scenes/Zone1_Greybox_Workspace.unity";
    private const string RoomName = "Z1_Room_09_CrewQuarters";
    private const string EnemyName = "Enemy_Crew";
    private const string PatrolRootName = "Enemy_Crew_Patrol";
    private const string LabEnemyName = "Enemy_petrol";
    private const float DoorClear = 4f;     // keep the post and patrol out of the doorways
    private const float MaxPatrolReach = 9f;  // stay well inside EnemyAI's leash

    [MenuItem("Tools/Deadheld/Build Crew Quarters Enemy")]
    public static void Build()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath) { Debug.LogError("CrewEnemySetup: open " + ScenePath + " first."); return; }

        var lab = FindLabEnemy();
        if (lab == null) return;

        var room = FindInScene(scene, t => t.name == RoomName)
                ?? FindInScene(scene, t => t.name.Contains("CrewQuarters") && !t.name.StartsWith("Door_")
                                           && t.GetComponentsInChildren<Transform>(true).Any(c => c.name.StartsWith("Floor")));
        if (room == null) { Debug.LogError("CrewEnemySetup: no " + RoomName + " in the scene."); return; }
        if (!FloorBounds(room, out var floor)) { Debug.LogError("CrewEnemySetup: no Floor under " + room.name + "."); return; }

        var doors = new List<Vector3>();
        foreach (var t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)))
            if (t.name.StartsWith("Door_CrewQuarters")) doors.Add(t.position);

        // Candidate spots: floor-level NavMesh (not the roof), clear of doors and of anything solid.
        var spots = Candidates(floor, doors);
        if (spots.Count < 3)
        {
            Debug.LogError($"CrewEnemySetup: only {spots.Count} clear NavMesh spots in {room.name} - nothing built. Re-bake the NavMesh?");
            return;
        }
        Vector3 centre = new Vector3(floor.center.x, floor.max.y, floor.center.z);
        Vector3 post = spots.OrderBy(p => Flat(p, centre)).First();

        // Patrol: the post plus two reachable spots spread around the room.
        var reachable = spots.Where(p => Flat(p, post) <= MaxPatrolReach && Reachable(post, p)).ToList();
        var b = reachable.OrderByDescending(p => Flat(p, post)).FirstOrDefault();
        var c = reachable.OrderByDescending(p => Mathf.Min(Flat(p, post), Flat(p, b))).FirstOrDefault();
        if (reachable.Count < 3 || Flat(b, post) < 3f || Mathf.Min(Flat(c, post), Flat(c, b)) < 2.5f)
        {
            Debug.LogError("CrewEnemySetup: couldn't find a reachable patrol loop in " + room.name + " - nothing built.");
            return;
        }

        Undo.SetCurrentGroupName("Build Crew Quarters Enemy");
        int group = Undo.GetCurrentGroup();
        RemoveExisting(scene);

        // Patrol points.
        var patrolRoot = new GameObject(PatrolRootName);
        Undo.RegisterCreatedObjectUndo(patrolRoot, "Build Crew Quarters Enemy");
        var points = new[] { post, b, c }.Select((p, i) =>
        {
            var go = new GameObject("Crew_Patrol_" + (char)('A' + i));
            go.transform.SetParent(patrolRoot.transform, false);
            go.transform.position = p;
            return go.transform;
        }).ToArray();

        // Exact copy of the Lab enemy (every component and value), then only the Crew differences.
        var labT = lab.transform;
        float pivotHeight = NavMesh.SamplePosition(labT.position, out var labHit, 2f, NavMesh.AllAreas)
            ? labT.position.y - labHit.position.y : 0f;
        Vector3 face = doors.Count > 0 ? doors.OrderBy(d => Flat(d, post)).First() - post : Vector3.forward;
        face.y = 0f;
        if (face.sqrMagnitude < 0.01f) face = Vector3.forward;

        var enemy = Object.Instantiate(lab, labT.parent);
        enemy.name = EnemyName;
        Undo.RegisterCreatedObjectUndo(enemy, "Build Crew Quarters Enemy");
        enemy.transform.SetPositionAndRotation(post + Vector3.up * pivotHeight, Quaternion.LookRotation(face));

        var id = enemy.GetComponent<EnemyID>();
        if (id == null) id = enemy.AddComponent<EnemyID>();
        var idSo = new SerializedObject(id);
        idSo.FindProperty("id").stringValue = GameManager.CrewEnemyId;
        idSo.ApplyModifiedPropertiesWithoutUndo();

        var aiSo = new SerializedObject(enemy.GetComponent<EnemyAI>());
        aiSo.FindProperty("waitsForLabAccess").boolValue = false;   // Lab-only: this one is active from the start
        var arr = aiSo.FindProperty("patrolPoints");
        arr.arraySize = points.Length;
        for (int i = 0; i < points.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = points[i];
        aiSo.ApplyModifiedPropertiesWithoutUndo();

        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = enemy;
        Debug.Log($"CrewEnemySetup: {EnemyName} (id {GameManager.CrewEnemyId}) built in {room.name} at {enemy.transform.position}, " +
                  $"patrol {post} -> {b} -> {c}. Copied from {lab.name}; the Lab enemy is unchanged.", enemy);
    }

    [MenuItem("Tools/Deadheld/Remove Crew Quarters Enemy")]
    public static void Remove()
    {
        var scene = EditorSceneManager.GetActiveScene();
        Undo.SetCurrentGroupName("Remove Crew Quarters Enemy");
        if (RemoveExisting(scene) == 0) { Debug.Log("CrewEnemySetup: nothing to remove."); return; }
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("CrewEnemySetup: Crew Quarters enemy removed.");
    }

    // --- helpers ---

    private static int RemoveExisting(UnityEngine.SceneManagement.Scene scene)
    {
        int n = 0;
        foreach (var t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList())
        {
            if (t == null) continue;
            bool ours = t.name == PatrolRootName
                     || (t.name == EnemyName && t.GetComponent<EnemyAI>() != null)
                     || (t.GetComponent<EnemyID>() is EnemyID e && e.id == GameManager.CrewEnemyId);
            if (!ours) continue;
            Undo.DestroyObjectImmediate(t.gameObject);
            n++;
        }
        return n;
    }

    private static GameObject FindLabEnemy()
    {
        var byId = Object.FindObjectsByType<EnemyID>(FindObjectsInactive.Include)
            .Where(e => e.id == GameManager.LabEnemyId && e.GetComponent<EnemyAI>() != null).ToList();
        if (byId.Count == 1) return byId[0].gameObject;
        if (byId.Count > 1) { Debug.LogError("CrewEnemySetup: more than one Lab_Enemy - nothing built."); return null; }

        var byName = Object.FindObjectsByType<EnemyAI>(FindObjectsInactive.Include).Where(a => a.name == LabEnemyName).ToList();
        if (byName.Count == 1) return byName[0].gameObject;
        Debug.LogError("CrewEnemySetup: can't find the Lab enemy (EnemyID " + GameManager.LabEnemyId + " / " + LabEnemyName +
                       "). Run Build ID Gate Puzzle first.");
        return null;
    }

    private static List<Vector3> Candidates(Bounds floor, List<Vector3> doors)
    {
        var list = new List<Vector3>();
        const float step = 0.75f, inset = 1f;
        for (float x = floor.min.x + inset; x <= floor.max.x - inset; x += step)
        for (float z = floor.min.z + inset; z <= floor.max.z - inset; z += step)
        {
            var probe = new Vector3(x, floor.max.y, z);
            if (!NavMesh.SamplePosition(probe, out var hit, 0.5f, NavMesh.AllAreas)) continue;
            if (Mathf.Abs(hit.position.y - floor.max.y) > 0.3f) continue;               // floor, not a roof or crate top
            if (Flat(hit.position, probe) > 0.3f) continue;
            if (doors.Any(d => Flat(d, hit.position) < DoorClear)) continue;
            // standing room for the enemy: nothing solid in a 0.6 m capsule (triggers ignored)
            var p = hit.position;
            if (Physics.CheckCapsule(p + Vector3.up * 0.7f, p + Vector3.up * 1.6f, 0.6f, ~0, QueryTriggerInteraction.Ignore)) continue;
            list.Add(p);
        }
        return list;
    }

    private static bool Reachable(Vector3 from, Vector3 to)
    {
        var path = new NavMeshPath();
        return NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    private static bool FloorBounds(Transform room, out Bounds b)
    {
        b = default;
        bool any = false;
        foreach (var r in room.GetComponentsInChildren<MeshRenderer>(true))
        {
            bool floor = false;
            for (var t = r.transform; t != null && t != room.parent; t = t.parent)
                if (t.name.StartsWith("Floor")) { floor = true; break; }
            if (!floor) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    private static Transform FindInScene(UnityEngine.SceneManagement.Scene scene, System.Func<Transform, bool> match)
    {
        foreach (var go in scene.GetRootGameObjects())
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (match(t)) return t;
        return null;
    }

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
}
