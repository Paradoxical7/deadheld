using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class BossInteract : MonoBehaviour
{
    public static bool DialogOpen;

    [Header("Interaction")]
    public float interactDistance = 3.5f;
    public string promptText = "E to open";

    [Header("Warning")]
    public string warningTitle = "BOSS FIGHT";
    [TextArea] public string warningText = "Opening this will trigger a boss fight. Are you ready?";
    public string confirmLabel = "Fight  [E]";
    public string cancelLabel = "Not yet  [Esc]";

    [Header("Battle")]
    public string battleSceneName = "TurnBasedScene";
    public string bossId = "boss_zone1";      
    public Transform returnPoint;             
    public GameObject bossModel;              
    public bool takeOverDoor = false;         

    [Header("Look (optional)")]
    public TMP_FontAsset font;                
    public Sprite panelSprite;               
    public Sprite buttonSprite;              
    public Color panelColor = new Color(0.10f, 0.05f, 0.07f, 0.97f);
    public Color buttonColor = new Color(0.45f, 0.08f, 0.12f, 1f);
    public Color textColor = new Color(0.91f, 0.86f, 0.78f, 1f);

    private Transform player;
    private GameObject uiRoot, promptObj, dialogObj;
    private bool defeated;
    private bool opened;                      
    private float openedAt;
    private float prevTimeScale = 1f;
    private CursorLockMode prevLock;
    private bool prevVisible;
    private FirstPersonLook look;
    private bool lookWasEnabled;

    void Start()
    {
        GameManager gm = GameManager.Instance;
        if (gm != null && gm.IsEnemyDefeated(bossId))
        {
            defeated = true;
            GameObject model = bossModel != null ? bossModel : gameObject;
            model.SetActive(false);
            return;
        }

        if (takeOverDoor)
        {
            foreach (SlidingDoors d in GetComponentsInChildren<SlidingDoors>()) d.enabled = false;
            foreach (DoorNotice n in GetComponentsInChildren<DoorNotice>()) n.enabled = false;
        }

        BuildUI();
    }

    void Update()
    {
        if (defeated || uiRoot == null) return;

        if (DialogOpen)
        {
            if (!opened || Time.unscaledTime - openedAt < 0.25f) return;

            if (ConfirmPressed()) Confirm();
            else if (CancelPressed()) Close();
            return;
        }

        bool canInteract = Time.timeScale != 0f && IsPlayerNear(); 
        promptObj.SetActive(canInteract);
        if (canInteract && InteractPressed()) Open();
    }

    bool IsPlayerNear()
    {
        if (player == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p == null) return false;
            player = p.transform;
        }

        Vector3 offset = player.position - transform.position;
        offset.y = 0f; 
        return offset.magnitude <= interactDistance;
    }

    void Open()
    {
        DialogOpen = true;
        opened = true;
        openedAt = Time.unscaledTime;

        promptObj.SetActive(false);
        dialogObj.SetActive(true);

        prevTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        prevLock = Cursor.lockState;
        prevVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        look = FindAnyObjectByType<FirstPersonLook>();
        if (look != null) { lookWasEnabled = look.enabled; look.enabled = false; }
    }

    void Close()
    {
        dialogObj.SetActive(false);
        RestoreWorld();
    }

    void RestoreWorld()
    {
        Time.timeScale = prevTimeScale;
        Cursor.lockState = prevLock;
        Cursor.visible = prevVisible;
        if (look != null) look.enabled = lookWasEnabled;
        DialogOpen = false;
        opened = false;
    }

    void Confirm()
    {
        Time.timeScale = prevTimeScale;
        DialogOpen = false;
        opened = false;
        StartBattle();
    }

    void StartBattle()
    {
        GameManager gm = GameManager.Instance;
        if (gm != null)
        {
            gm.SetPendingEnemy(EnemyIdentity.EnemyRole.Boss);
            gm.pendingEnemyId = bossId; 

            Vector3 back = returnPoint != null ? returnPoint.position
                         : (player != null ? player.position : transform.position);
            gm.SetReturnPoint(SceneManager.GetActiveScene().name, back);
        }
        else
        {
            Debug.LogWarning("BossInteract: no GameManager found, loading the battle without a pending enemy.");
        }

        SceneManager.LoadScene(battleSceneName);
    }

    void OnDestroy()
    {
        if (opened) RestoreWorld(); 
        if (uiRoot != null) Destroy(uiRoot);
    }

    bool InteractPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.E);
#endif
    }

    bool ConfirmPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null
            && (Keyboard.current.eKey.wasPressedThisFrame || Keyboard.current.enterKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Return);
#endif
    }

    bool CancelPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null
            && (Keyboard.current.escapeKey.wasPressedThisFrame || Keyboard.current.nKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.N);
#endif
    }

    void BuildUI()
    {
        uiRoot = new GameObject("BossPromptUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = uiRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;
        CanvasScaler scaler = uiRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        promptObj = MakeText(uiRoot.transform, "Prompt", promptText, 36f,
                             new Vector2(0f, 160f), new Vector2(900f, 80f), 0f).gameObject;
        promptObj.SetActive(false);

        Image dim = MakeImage(uiRoot.transform, "Dialog", new Color(0f, 0f, 0f, 0.65f), null, Vector2.zero, Vector2.zero);
        RectTransform dr = (RectTransform)dim.transform;
        dr.anchorMin = Vector2.zero;
        dr.anchorMax = Vector2.one;
        dr.offsetMin = Vector2.zero;
        dr.offsetMax = Vector2.zero;
        dialogObj = dim.gameObject;

        Image box = MakeImage(dialogObj.transform, "Box", panelColor, panelSprite, Vector2.zero, new Vector2(1000f, 460f));
        MakeText(box.transform, "Title", warningTitle, 56f, new Vector2(0f, 150f), new Vector2(900f, 90f));
        MakeText(box.transform, "Message", warningText, 34f, new Vector2(0f, 20f), new Vector2(860f, 160f));
        MakeButton(box.transform, confirmLabel, new Vector2(-230f, -150f), Confirm);
        MakeButton(box.transform, cancelLabel, new Vector2(230f, -150f), Close);

        dialogObj.SetActive(false);
    }

    Image MakeImage(Transform parent, string name, Color color, Sprite sprite, Vector2 pos, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image img = go.GetComponent<Image>();
        img.color = color;
        if (sprite != null)
        {
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
        }
        return img;
    }

    TMP_Text MakeText(Transform parent, string name, string text, float size, Vector2 pos, Vector2 boxSize, float anchorY = 0.5f)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, anchorY);
        rt.anchoredPosition = pos;
        rt.sizeDelta = boxSize;

        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset f = font != null ? font : TMP_Settings.defaultFontAsset;
        if (f != null) t.font = f;
        t.text = text;
        t.fontSize = size;
        t.color = textColor;
        t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false;
#if UNITY_6000_0_OR_NEWER
        t.textWrappingMode = TextWrappingModes.Normal;
#else
        t.enableWordWrapping = true;
#endif
        return t;
    }

    void MakeButton(Transform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        Image img = MakeImage(parent, "Button", buttonColor, buttonSprite, pos, new Vector2(380f, 90f));
        Button b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        b.onClick.AddListener(onClick);
        MakeText(img.transform, "Label", label, 34f, Vector2.zero, new Vector2(360f, 80f));
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, interactDistance); 
    }
}