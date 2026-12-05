using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

// Floating notice over a locked room door, shown automatically while Simon is close:
//   before the hub is unlocked    -> preHubText     (only doors that are locked then, i.e. the Lab)
//   during the security lockdown  -> lockdownText
//   a Lab keypad door             -> keypadText, and E opens the LabKeypad
// Every DoorNotice shares one on-screen label; whichever door Simon is at owns it.
public class DoorNotice : MonoBehaviour
{
    [SerializeField] private SlidingDoors door;
    [SerializeField] private GameObject noticeRoot;          // shared label (background + text)
    [SerializeField] private TMP_Text noticeText;
    [SerializeField] private LabKeypad keypad;               // only on the Lab doors
    [SerializeField] private float showDistance = 3f;        // metres from the doorway, either side
    [SerializeField] private float height = 2.8f;            // where the label floats above the floor
    [SerializeField] private string preHubText = "SEALED";
    [SerializeField] private string lockdownText = "SEALED - SECURITY LOCKDOWN";
    [SerializeField, TextArea] private string keypadText = "Crew ID required - see Security records.\nE - KEYPAD";

    private static DoorNotice owner;   // the notice currently using the shared label
    private TankController player;

    // Play Mode Options can skip the reload, so reset on enable
    private void OnEnable()
    {
        if (owner == this) owner = null;
    }

    private void OnDisable()
    {
        if (owner == this) Hide();
    }

    private void Update()
    {
        if (player == null) player = FindAnyObjectByType<TankController>();
        string text = CurrentText(out bool keypadReady);

        // Only while Simon can move: talks, readers and the keypad itself freeze him
        bool show = text != null && player != null && player.enabled && Near();

        if (show && keypadReady && keypad != null && !keypad.IsOpen)
        {
            var kb = Keyboard.current;
            if (kb != null && kb.eKey.wasPressedThisFrame)
            {
                keypad.Open(player, door);
                show = false;
            }
        }

        if (show) Show(text);
        else if (owner == this) Hide();
    }

    // What to say right now, or null while the door is open to Simon
    private string CurrentText(out bool keypadReady)
    {
        keypadReady = false;
        if (door == null || door.IsUnlocked) return null;
        var gm = GameManager.Instance;
        bool hub = gm != null && gm.hubUnlocked;
        if (keypad != null && hub)
        {
            keypadReady = true;
            return keypadText;
        }
        return hub ? lockdownText : preHubText;
    }

    private bool Near()
    {
        Vector3 d = player.transform.position - transform.position;
        d.y = 0f;
        return d.magnitude <= showDistance;
    }

    private void Show(string text)
    {
        if (noticeRoot == null || noticeText == null) return;
        var cam = NpcInteract.ViewCamera();
        if (cam == null) { if (owner == this) Hide(); return; }
        Vector3 screen = cam.WorldToScreenPoint(transform.position + Vector3.up * height);
        // z is 0 or less when it's behind the camera
        if (screen.z <= 0f) { if (owner == this) Hide(); return; }

        owner = this;
        noticeText.text = text;
        noticeRoot.SetActive(true);
        noticeRoot.transform.position = screen;
    }

    private void Hide()
    {
        if (noticeRoot != null) noticeRoot.SetActive(false);
        owner = null;
    }
}
