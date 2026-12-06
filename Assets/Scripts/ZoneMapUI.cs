using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

public class ZoneMapUI : MonoBehaviour
{
    [SerializeField] private GameObject mapPanel;
    [SerializeField] private RectTransform mapImage;
    [SerializeField] private RectTransform playerMarker;
    [SerializeField] private TMP_Text toast;
    [SerializeField] private string toastText = "ZONE 1 MAP ACQUIRED - PRESS M";
    [SerializeField] private float toastTime = 4f;

    [Header("World area the map image covers (x, z)")]
    [SerializeField] private Vector2 worldMin = new Vector2(-17f, -21.5f);
    [SerializeField] private Vector2 worldMax = new Vector2(63f, 78f);

    // Map dots that follow something moving in the world while the map is open (e.g. Minerva).
    [System.Serializable]
    public class TrackedMarker
    {
        public Transform target;
        public RectTransform marker;
    }
    [SerializeField] private TrackedMarker[] trackedMarkers = new TrackedMarker[0];

    private Transform player;
    private bool open;
    private float toastUntil;

    // Play Mode Options skips the reload, so these keep their last-session values.
    private void OnEnable()
    {
        open = false;
        toastUntil = 0f;
        if (mapPanel != null) mapPanel.SetActive(false);
        if (toast != null) toast.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (toast != null) toast.gameObject.SetActive(Time.time < toastUntil);

        var kb = Keyboard.current;
        if (kb == null) return;

        bool hasMap = GameManager.Instance != null && GameManager.Instance.hasZoneMap;
        if (hasMap && kb.mKey.wasPressedThisFrame) SetOpen(!open);
        else if (open && kb.escapeKey.wasPressedThisFrame) SetOpen(false);

        if (open)
        {
            UpdateMarker();
            UpdateTracked();
        }
    }

    private void UpdateTracked()
    {
        if (mapImage == null || trackedMarkers == null) return;
        foreach (var t in trackedMarkers)
        {
            if (t == null || t.marker == null) continue;
            // Gone or switched off (e.g. not in this scene any more): hide its dot.
            bool show = t.target != null && t.target.gameObject.activeInHierarchy;
            t.marker.gameObject.SetActive(show);
            if (show) t.marker.anchoredPosition = MapPoint(t.target.position);
        }
    }

    // World position -> point on the map image (centre-anchored), the same for every dot.
    private Vector2 MapPoint(Vector3 world)
    {
        Vector2 uv = new Vector2(
            Mathf.InverseLerp(worldMin.x, worldMax.x, world.x),
            Mathf.InverseLerp(worldMin.y, worldMax.y, world.z));
        return (uv - new Vector2(0.5f, 0.5f)) * mapImage.rect.size;
    }

    public void AnnounceMap()
    {
        if (toast == null) return;
        toast.text = toastText;
        toastUntil = Time.time + toastTime;
    }

    private void SetOpen(bool value)
    {
        open = value;
        mapPanel.SetActive(open);
    }

    private void UpdateMarker()
    {
        if (playerMarker == null || mapImage == null) return;

        // Look up the player by its controller, not the "Player" tag: other scene objects can carry that tag too.
        if (player == null)
        {
            var p = FindFirstObjectByType<TankController>();
            if (p == null) { playerMarker.gameObject.SetActive(false); return; }
            player = p.transform;
        }

        // The marker sits centre-anchored on the map image, so 0..1 across the world maps to -half..+half of the image.
        playerMarker.gameObject.SetActive(true);
        playerMarker.anchoredPosition = MapPoint(player.position);
    }
}
