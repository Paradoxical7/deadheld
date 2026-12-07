using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

// On-screen keypad for the Lab's doors. Opened by any Lab door's DoorNotice (E); one code unlocks them all.
// Clickable 0-9 / CLR / ENT buttons (children named Key_0..Key_9, Key_Clear, Key_Enter),
// plus the number row / numpad, Backspace, Enter and Escape (back out).
// Simon's crew ID (GameManager.LabDoorCode) unlocks the door; anything else is denied and cleared.
// OpenFor reuses the same keypad for another code (e.g. Elias's ID): it reports right or wrong to a callback
// after the keypad closes, instead of opening a door.
public class LabKeypad : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private TMP_Text display;
    [SerializeField] private TMP_Text message;
    [SerializeField] private int codeLength = 5;
    [SerializeField] private float closeDelay = 1f;   // seconds "ACCESS GRANTED" stays up
    [SerializeField] private Color deniedColor = new Color(1f, 0.35f, 0.3f);
    [SerializeField] private Color grantedColor = new Color(0.4f, 1f, 0.6f);

    private bool open;
    private bool granted;
    private string entered = "";
    private int openedFrame = -1;
    private TankController player;
    private SlidingDoors door;
    private CursorLockMode prevLock;
    private bool prevVisible;
    // OpenFor mode: the code to match and who to tell (null = the Lab door mode)
    private string customCode;
    private System.Action<bool> onResult;
    private bool? result;
    private TMP_Text title;
    private string defaultTitle;

    public bool IsOpen => open;

    private void Awake()
    {
        foreach (var t in panel.GetComponentsInChildren<TMP_Text>(true))
            if (t.name == "Title") { title = t; defaultTitle = t.text; break; }
        // Wire the buttons by name, so the editor tool doesn't need saved listeners.
        foreach (var b in panel.GetComponentsInChildren<Button>(true))
        {
            string key = b.name.StartsWith("Key_") ? b.name.Substring(4) : null;
            if (key == null) continue;
            if (key.Length == 1 && char.IsDigit(key[0]))
            {
                char c = key[0];
                b.onClick.AddListener(() => Clicked(() => Press(c)));
            }
            else if (key == "Clear") b.onClick.AddListener(() => Clicked(Clear));
            else if (key == "Enter") b.onClick.AddListener(() => Clicked(Submit));
            else if (key == "Back") b.onClick.AddListener(() => Clicked(Close));
        }
    }

    // Play Mode Options can skip the reload, so reset on enable
    private void OnEnable()
    {
        open = false;
        granted = false;
        entered = "";
        if (panel != null) panel.SetActive(false);
    }

    private void OnDisable()
    {
        if (Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput;
        if (open) RestoreCursor();
    }

    public void Open(TankController p, SlidingDoors d)
    {
        if (open) return;
        customCode = null;
        onResult = null;
        if (title != null) title.text = defaultTitle;
        OpenPanel(p, d);
    }

    // Same keypad, another code: onResult(true/false) runs once the keypad has closed
    // (Escape just closes it without a result).
    public void OpenFor(TankController p, string code, string heading, System.Action<bool> resultCallback)
    {
        if (open) return;
        customCode = code;
        onResult = resultCallback;
        if (title != null) title.text = string.IsNullOrEmpty(heading) ? defaultTitle : heading;
        OpenPanel(p, null);
    }

    private void OpenPanel(TankController p, SlidingDoors d)
    {
        result = null;
        player = p;
        door = d;
        open = true;
        granted = false;
        entered = "";
        openedFrame = Time.frameCount;   // the E that opened it isn't input
        message.text = "";
        Refresh();
        panel.SetActive(true);
        LockPlayer(true);

        // The intro hides and locks the cursor; free it so the buttons can be clicked.
        prevLock = Cursor.lockState;
        prevVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (Keyboard.current != null) Keyboard.current.onTextInput += OnTextInput;
    }

    public void Close()
    {
        if (!open) return;
        CancelInvoke(nameof(Close));
        open = false;
        panel.SetActive(false);
        if (Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput;
        RestoreCursor();
        LockPlayer(false);

        var callback = onResult;
        var outcome = result;
        onResult = null;
        result = null;
        if (callback != null && outcome.HasValue) callback(outcome.Value);
    }

    private void Update()
    {
        if (!open || granted || Time.frameCount == openedFrame) return;
        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb.escapeKey.wasPressedThisFrame) Close();
        else if (kb.backspaceKey.wasPressedThisFrame) Backspace();
        else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Submit();
    }

    // Number row and numpad both arrive here as typed characters.
    private void OnTextInput(char c)
    {
        if (!open || granted || Time.frameCount == openedFrame) return;
        if (c >= '0' && c <= '9') Press(c);
    }

    // After a click, drop UI focus: otherwise Enter/Space would "click" the same button again.
    private void Clicked(System.Action action)
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        if (!open || granted) return;
        action();
    }

    private void Press(char c)
    {
        if (entered.Length >= codeLength) return;
        entered += c;
        message.text = "";
        Refresh();
    }

    private void Clear()
    {
        entered = "";
        message.text = "";
        Refresh();
    }

    private void Backspace()
    {
        if (entered.Length == 0) return;
        entered = entered.Substring(0, entered.Length - 1);
        Refresh();
    }

    private void Submit()
    {
        var gm = GameManager.Instance;
        if (gm == null)
        {
            Debug.LogWarning("LabKeypad: no GameManager in the scene");
            return;
        }

        if (customCode != null)
        {
            if (entered == customCode)
            {
                granted = true;
                result = true;
                message.color = grantedColor;
                message.text = "ID CONFIRMED";
                Invoke(nameof(Close), closeDelay);
            }
            else
            {
                result = false;
                Close();
            }
            return;
        }

        if (gm.TryUnlockLabDoor(entered))
        {
            granted = true;
            message.color = grantedColor;
            message.text = "ACCESS GRANTED";
            if (door != null) door.Open();
            Invoke(nameof(Close), closeDelay);
        }
        else
        {
            message.color = deniedColor;
            message.text = "ACCESS DENIED";
            entered = "";
            Refresh();
        }
    }

    private void Refresh()
    {
        // "2 9 1 _ _"
        var chars = new string[codeLength];
        for (int i = 0; i < codeLength; i++) chars[i] = i < entered.Length ? entered[i].ToString() : "_";
        display.text = string.Join(" ", chars);
    }

    private void RestoreCursor()
    {
        Cursor.lockState = prevLock;
        Cursor.visible = prevVisible;
    }

    // Freeze or release Simon, like the other keypad and the pickups do
    private void LockPlayer(bool locked)
    {
        if (player == null) return;
        player.enabled = !locked;
        if (!locked) return;

        var rb = player.GetComponent<Rigidbody>();
        if (rb != null) rb.linearVelocity = Vector3.zero;
        var anim = player.GetComponentInChildren<Animator>();
        if (anim != null) anim.SetFloat("Speed", 0f);
    }
}
