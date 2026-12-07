using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Rebuilds the Zone 1 map (the M-key map) from the scene itself:
//   1. Redraws Assets/Art/UI/Zone1_Map.png top-down from every floor piece under Zone1_Updated/Rooms and /Hallways
//      (renderers on objects named Floor*, or under one), in the original style: grid, hallways, rooms, hub, cryo.
//   2. Points the scene's ZoneMapUI at the new covered area, so the player dot lines up.
//   3. Replaces the room labels and the markers (Minerva, whose dot follows her live, and the Deimos door) on the map.
// Re-run it whenever the layout changes, then save the scene.
public static class ZoneMapBuilder
{
    private const string ScenePath = "Assets/Scenes/Zone1_Greybox_Workspace.unity";
    private const string MapPath = "Assets/Art/UI/Zone1_Map.png";
    private const string LevelRootName = "Zone1_Updated";
    private const float Margin = 4f;          // metres of empty grid around the layout
    private const int PixelsPerMetre = 12;    // same scale as the original map
    private const int MaxTextureSize = 2048;  // the importer's limit; scale drops if the layout ever outgrows it
    private const float MapHeight = 900f;     // on-screen height of the map image, in canvas units

    private const string LabelPrefix = "Label_";
    private const string MarkerPrefix = "Marker_";
    private const string LegendName = "MapLegend";

    // Colours sampled from the original Zone1_Map.png.
    private static readonly Color32 Background = new Color32(14, 24, 38, 255);
    private static readonly Color32 GridMinor = new Color32(22, 36, 56, 255);
    private static readonly Color32 GridMajor = new Color32(30, 48, 74, 255);
    private static readonly Color32 HallFill = new Color32(52, 86, 120, 255);
    private static readonly Color32 RoomFill = new Color32(64, 104, 142, 255);
    private static readonly Color32 HubFill = new Color32(150, 112, 40, 255);
    private static readonly Color32 CryoFill = new Color32(60, 120, 96, 255);
    private static readonly Color32 Outline = new Color32(170, 214, 236, 255);

    private static readonly Color MinervaColor = new Color(0.4f, 1f, 0.8f);     // her visor colour
    private static readonly Color DoorColor = new Color(1f, 0.45f, 0.35f);

    // Room / hallway name fragment -> label. null = deliberately unlabelled (no spoilers).
    private static readonly (string key, string label)[] Labels =
    {
        ("Room_01", "CRYO\n(START)"),
        ("MainHub", "MAIN HUB"),
        ("Medical", "MEDICAL"),
        ("Storage", "STORAGE"),
        ("Security", "SECURITY"),
        ("Maintenance", "MAINTENANCE"),
        ("Engineering", "ENGINEERING"),
        ("Lab", "LAB"),
        ("CrewQuarters", "CREW\nQUARTERS"),
        ("Boss", null),
        ("Observation", "OBSERVATION"),
    };

    private enum Fill : byte { None, Hall, Room, Hub, Cryo }

    private struct Area
    {
        public string group;   // the Room_ / Hallway_ object the floor belongs to
        public Fill fill;
        public Bounds bounds;
    }

    [MenuItem("Tools/Deadheld/Rebuild Zone 1 Map")]
    public static void RebuildMenu()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("ZoneMapBuilder: open " + ScenePath + " first.");
            return;
        }
        if (Rebuild()) EditorSceneManager.MarkSceneDirty(scene);
    }

    // Also called by NpcHubSetup.Build, so a fresh map UI never starts with stale labels or bounds.
    public static bool Rebuild()
    {
        var scene = EditorSceneManager.GetActiveScene();
        var ui = FindInScene<ZoneMapUI>(scene);
        if (ui == null)
        {
            Debug.LogError("ZoneMapBuilder: no ZoneMapUI in the scene - run Tools > Deadheld > Build NPC + Hub Lock first.");
            return false;
        }
        var level = FindByName(scene, LevelRootName);
        if (level == null)
        {
            Debug.LogError("ZoneMapBuilder: no " + LevelRootName + " in the scene.");
            return false;
        }

        var areas = CollectFloors(level);
        if (areas.Count == 0)
        {
            Debug.LogError("ZoneMapBuilder: found no Floor renderers under " + LevelRootName + ".");
            return false;
        }

        // Markers: Minerva (her dot follows her while the map is open) and the Deimos door.
        var markers = new List<(string name, Vector3 pos, string kind)>();
        var npc = FindInScene<NpcInteract>(scene);
        if (npc != null) markers.Add(("Minerva", npc.transform.position, "npc"));
        else Debug.LogWarning("ZoneMapBuilder: no NpcInteract (Minerva) in the scene - no marker for her.");
        var deimos = FindByName(scene, "Deimos_Door");
        if (deimos != null) markers.Add(("DeimosDoor", deimos.position, "door"));
        else Debug.LogWarning("ZoneMapBuilder: no Deimos_Door in the scene - no marker or DEIMOS label.");

        // Covered area: every floor and marker, plus a margin, snapped to whole metres so grid lines sit on metres.
        var all = areas[0].bounds;
        foreach (var a in areas) all.Encapsulate(a.bounds);
        foreach (var m in markers) all.Encapsulate(m.pos);
        var worldMin = new Vector2(Mathf.Floor(all.min.x - Margin), Mathf.Floor(all.min.z - Margin));
        var worldMax = new Vector2(Mathf.Ceil(all.max.x + Margin), Mathf.Ceil(all.max.z + Margin));

        var sprite = WriteMapPng(areas, worldMin, worldMax);
        if (sprite == null) return false;

        ApplyToUi(ui, sprite, worldMin, worldMax, areas, markers, deimos, npc != null ? npc.transform : null);
        Debug.Log("ZoneMapBuilder: map rebuilt from " + areas.Count + " floor pieces, covering x " + worldMin.x + ".." + worldMax.x +
                  ", z " + worldMin.y + ".." + worldMax.y + ", with " + markers.Count + " marker(s). Save the scene to keep it.");
        return true;
    }

    // --- Scene reading ---

    private static List<Area> CollectFloors(Transform level)
    {
        var areas = new List<Area>();
        foreach (var r in level.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!r.enabled || !UnderFloor(r.transform, level)) continue;
            var group = GroupOf(r.transform, level);
            bool isRoom = IsUnder(r.transform, level, "Rooms");
            Fill fill = Fill.Hall;
            if (isRoom)
            {
                if (group.Contains("MainHub")) fill = Fill.Hub;
                else if (group.Contains("Room_01")) fill = Fill.Cryo;
                else fill = Fill.Room;
            }
            areas.Add(new Area { group = group, fill = fill, bounds = r.bounds });
        }
        return areas;
    }

    private static bool UnderFloor(Transform t, Transform stop)
    {
        for (var c = t; c != null && c != stop; c = c.parent)
            if (c.name.StartsWith("Floor")) return true;
        return false;
    }

    private static bool IsUnder(Transform t, Transform level, string childName)
    {
        for (var c = t; c != null && c != level; c = c.parent)
            if (c.parent == level) return c.name == childName;
        return false;
    }

    // The nearest ancestor that names a room or hallway, e.g. "Z1_Room_02_Medical" or "Hallway_Observation".
    private static string GroupOf(Transform t, Transform level)
    {
        for (var c = t; c != null && c != level; c = c.parent)
            if (c.name.Contains("Room_") || c.name.Contains("Hallway")) return c.name;
        return t.name;
    }

    // --- Texture ---

    private static Sprite WriteMapPng(List<Area> areas, Vector2 worldMin, Vector2 worldMax)
    {
        Vector2 size = worldMax - worldMin;
        int ppm = Mathf.Min(PixelsPerMetre, Mathf.FloorToInt(MaxTextureSize / Mathf.Max(size.x, size.y)));
        int w = Mathf.RoundToInt(size.x * ppm), h = Mathf.RoundToInt(size.y * ppm);

        // Fill grid: hallways first, rooms over them, so where a hallway runs into a room the room wins.
        var cells = new Fill[w * h];
        foreach (var pass in new[] { Fill.Hall, Fill.Room, Fill.Hub, Fill.Cryo })
            foreach (var a in areas)
            {
                if (a.fill != pass) continue;
                int x0 = Mathf.Clamp(Mathf.RoundToInt((a.bounds.min.x - worldMin.x) * ppm), 0, w);
                int x1 = Mathf.Clamp(Mathf.RoundToInt((a.bounds.max.x - worldMin.x) * ppm), 0, w);
                int y0 = Mathf.Clamp(Mathf.RoundToInt((a.bounds.min.z - worldMin.y) * ppm), 0, h);
                int y1 = Mathf.Clamp(Mathf.RoundToInt((a.bounds.max.z - worldMin.y) * ppm), 0, h);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        cells[y * w + x] = pass;
            }

        // Texture rows run bottom to top, the same way as world z, so no flip is needed.
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                var f = cells[i];
                if (f == Fill.None)
                {
                    bool major = x % (ppm * 5) == 0 || y % (ppm * 5) == 0;
                    bool minor = x % ppm == 0 || y % ppm == 0;
                    px[i] = major ? GridMajor : minor ? GridMinor : Background;
                }
                else if (IsEdge(cells, w, h, x, y)) px[i] = Outline;
                else px[i] = f == Fill.Hub ? HubFill : f == Fill.Cryo ? CryoFill : f == Fill.Room ? RoomFill : HallFill;
            }

        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.SetPixels32(px);
        tex.Apply();
        File.WriteAllBytes(MapPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        // Same file, same .meta (same GUID), so every reference to the old sprite now shows the new one.
        AssetDatabase.ImportAsset(MapPath, ImportAssetOptions.ForceUpdate);
        var importer = AssetImporter.GetAtPath(MapPath) as TextureImporter;
        if (importer != null && (importer.textureType != TextureImporterType.Sprite || importer.mipmapEnabled ||
                                 importer.maxTextureSize < Mathf.Max(w, h)))
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.maxTextureSize = Mathf.Max(importer.maxTextureSize, MaxTextureSize);
            importer.SaveAndReimport();
        }
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(MapPath);
        if (sprite == null) Debug.LogError("ZoneMapBuilder: couldn't load the map sprite at " + MapPath);
        return sprite;
    }

    // A filled pixel touching an empty one (or the image edge) is part of the outline of the whole layout.
    private static bool IsEdge(Fill[] cells, int w, int h, int x, int y)
    {
        if (x == 0 || y == 0 || x == w - 1 || y == h - 1) return true;
        return cells[y * w + x - 1] == Fill.None || cells[y * w + x + 1] == Fill.None ||
               cells[(y - 1) * w + x] == Fill.None || cells[(y + 1) * w + x] == Fill.None;
    }

    // --- UI ---

    private static void ApplyToUi(ZoneMapUI ui, Sprite sprite, Vector2 worldMin, Vector2 worldMax, List<Area> areas,
                                  List<(string name, Vector3 pos, string kind)> markers, Transform deimos, Transform npc)
    {
        var so = new SerializedObject(ui);
        var mapRT = so.FindProperty("mapImage").objectReferenceValue as RectTransform;
        var mapPanel = so.FindProperty("mapPanel").objectReferenceValue as GameObject;
        var playerMarker = so.FindProperty("playerMarker").objectReferenceValue as RectTransform;
        if (mapRT == null)
        {
            Debug.LogError("ZoneMapBuilder: ZoneMapUI has no Map Image assigned.");
            return;
        }

        Undo.RecordObject(ui, "Rebuild Zone 1 Map");
        so.FindProperty("worldMin").vector2Value = worldMin;
        so.FindProperty("worldMax").vector2Value = worldMax;
        so.ApplyModifiedProperties();

        var image = mapRT.GetComponent<Image>();
        Undo.RecordObject(image, "Rebuild Zone 1 Map");
        Undo.RecordObject(mapRT, "Rebuild Zone 1 Map");
        image.sprite = sprite;
        image.preserveAspect = true;
        mapRT.sizeDelta = new Vector2(MapHeight * sprite.rect.width / sprite.rect.height, MapHeight);
        Vector2 mapSize = mapRT.sizeDelta;

        // Clear the previous labels, markers and legend (this tool's, or NpcHubSetup's original labels).
        var doomed = new List<GameObject>();
        foreach (Transform c in mapRT)
            if (c.name.StartsWith(LabelPrefix) || c.name.StartsWith(MarkerPrefix)) doomed.Add(c.gameObject);
        if (mapPanel != null)
            foreach (Transform c in mapPanel.transform)
                if (c.name == LegendName) doomed.Add(c.gameObject);
        foreach (var go in doomed) Undo.DestroyObjectImmediate(go);

        // Room labels, centred on each room's floor.
        var groups = new Dictionary<string, Bounds>();
        foreach (var a in areas)
        {
            if (groups.TryGetValue(a.group, out var b)) { b.Encapsulate(a.bounds); groups[a.group] = b; }
            else groups[a.group] = a.bounds;
        }
        foreach (var g in groups)
        {
            string text = LabelFor(g.Key, out bool known);
            if (!known)
            {
                if (g.Value.size.x > 6f && g.Value.size.z > 6f && !g.Key.Contains("Hallway"))
                    Debug.LogWarning("ZoneMapBuilder: no label set for '" + g.Key + "' - add it to ZoneMapBuilder.Labels.");
                continue;
            }
            if (text == null) continue;
            AddLabel(mapRT, text, MapPoint(new Vector2(g.Value.center.x, g.Value.center.z), worldMin, worldMax, mapSize), 20f);
        }

        // Markers, placed where things stand now; ZoneMapUI moves Minerva's dot to follow her while the map is open.
        RectTransform npcMarker = null;
        foreach (var m in markers)
        {
            var at = MapPoint(new Vector2(m.pos.x, m.pos.z), worldMin, worldMax, mapSize);
            var marker = AddMarker(mapRT, MarkerPrefix + m.name, m.kind, at);
            if (m.kind == "npc") npcMarker = marker;
        }
        var tso = new SerializedObject(ui);
        var tracked = tso.FindProperty("trackedMarkers");
        tracked.arraySize = 0;
        if (npc != null && npcMarker != null)
        {
            tracked.arraySize = 1;
            var entry = tracked.GetArrayElementAtIndex(0);
            entry.FindPropertyRelative("target").objectReferenceValue = npc;
            entry.FindPropertyRelative("marker").objectReferenceValue = npcMarker;
        }
        tso.ApplyModifiedProperties();
        if (deimos != null)
        {
            var at = MapPoint(new Vector2(deimos.position.x, deimos.position.z), worldMin, worldMax, mapSize);
            AddLabel(mapRT, "DEIMOS", at + new Vector2(0f, 22f), 18f, DoorColor);
        }

        if (mapPanel != null) AddLegend(mapPanel.transform, mapRT);

        // The player dot stays on top of everything drawn on the map.
        if (playerMarker != null && playerMarker.parent == mapRT) playerMarker.SetAsLastSibling();
    }

    private static string LabelFor(string group, out bool known)
    {
        foreach (var l in Labels)
            if (group.Contains(l.key)) { known = true; return l.label; }
        known = false;
        return null;
    }

    private static Vector2 MapPoint(Vector2 world, Vector2 worldMin, Vector2 worldMax, Vector2 mapSize)
    {
        // Same maths as ZoneMapUI.UpdateMarker, so labels and the player dot agree.
        Vector2 uv = new Vector2(
            Mathf.InverseLerp(worldMin.x, worldMax.x, world.x),
            Mathf.InverseLerp(worldMin.y, worldMax.y, world.y));
        return (uv - new Vector2(0.5f, 0.5f)) * mapSize;
    }

    private static void AddLabel(RectTransform map, string text, Vector2 at, float size, Color? color = null)
    {
        var label = Text(LabelPrefix + text.Split('\n')[0], map, text, size, color ?? Color.white);
        label.rectTransform.sizeDelta = new Vector2(200f, 60f);
        label.rectTransform.anchoredPosition = at;
    }

    private static RectTransform AddMarker(Transform parent, string name, string kind, Vector2 at)
    {
        var img = Icon(name, parent, kind);
        img.rectTransform.anchoredPosition = at;
        return img.rectTransform;
    }

    // Minerva = round dot, door = bar.
    private static Image Icon(string name, Transform parent, string kind)
    {
        var go = new GameObject(name, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(go, "Rebuild Zone 1 Map");
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.raycastTarget = false;
        var rt = img.rectTransform;
        switch (kind)
        {
            case "npc":
                img.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
                img.color = MinervaColor;
                rt.sizeDelta = new Vector2(16f, 16f);
                break;
            default:
                img.color = DoorColor;
                rt.sizeDelta = new Vector2(20f, 7f);
                break;
        }
        return img;
    }

    // A small key in the corner of the map screen.
    private static void AddLegend(Transform mapPanel, RectTransform map)
    {
        var legend = new GameObject(LegendName, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(legend, "Rebuild Zone 1 Map");
        legend.transform.SetParent(mapPanel, false);
        var rt = (RectTransform)legend.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        // Just right of the map, level with its bottom edge.
        rt.anchoredPosition = map.anchoredPosition + new Vector2(map.sizeDelta.x * 0.5f + 40f, -map.sizeDelta.y * 0.5f + 60f);
        rt.sizeDelta = Vector2.zero;

        var rows = new[] { ("npc", "MINERVA"), ("door", "DOOR"), ("player", "YOU") };
        for (int i = 0; i < rows.Length; i++)
        {
            float y = (rows.Length - 1 - i) * 30f;
            Image icon;
            if (rows[i].Item1 == "player")
            {
                icon = Icon("Key_" + rows[i].Item2, legend.transform, "door");
                icon.color = new Color(1f, 0.3f, 0.3f);   // matches the player dot NpcHubSetup makes
                icon.rectTransform.sizeDelta = new Vector2(14f, 14f);
            }
            else icon = Icon("Key_" + rows[i].Item2, legend.transform, rows[i].Item1);
            icon.rectTransform.anchoredPosition = new Vector2(10f, y);

            var t = Text("KeyText_" + rows[i].Item2, legend.transform, rows[i].Item2, 18f, new Color(0.8f, 0.8f, 0.8f));
            t.alignment = TextAlignmentOptions.Left;
            t.rectTransform.sizeDelta = new Vector2(160f, 30f);
            t.rectTransform.anchoredPosition = new Vector2(30f + 80f, y);
        }
    }

    private static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(go, "Rebuild Zone 1 Map");
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = FontStyles.Bold;
        t.alignment = TextAlignmentOptions.Center;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    // --- Helpers ---

    private static IEnumerable<Transform> AllTransforms(UnityEngine.SceneManagement.Scene scene)
    {
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
            if (t.gameObject.scene == scene) yield return t;
    }

    private static Transform FindByName(UnityEngine.SceneManagement.Scene scene, string name)
    {
        foreach (var t in AllTransforms(scene))
            if (t.name == name) return t;
        return null;
    }

    private static T FindInScene<T>(UnityEngine.SceneManagement.Scene scene) where T : Component
    {
        foreach (var c in Object.FindObjectsByType<T>(FindObjectsInactive.Include))
            if (c.gameObject.scene == scene) return c;
        return null;
    }
}
