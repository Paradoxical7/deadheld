using UnityEngine;
using UnityEngine.InputSystem;

// Elias, the amnesiac crewman standing in Medical. A small memory quest driven by story flags:
//   no elias_asked             -> E plays askSection (its last line sets elias_asked in dialogue.json)
//   elias_asked, no elias_helped -> E opens the LabKeypad for his ID
//        right code -> sets elias_helped, plays rewardSection
//        wrong code -> plays wrongSection, then the keypad opens again (Escape backs out)
//   elias_helped               -> E plays repeatSection
// Same interaction pieces as Minerva: his own DialoguePlayer + panel (freezes Simon, E / Space to advance),
// an "E - TALK" prompt over his head, and a trigger sphere for talking range. No patrol: he stands and turns to Simon.
// Tools > Deadheld > Build Elias (Medical) creates and wires all of this.
[RequireComponent(typeof(Collider))]
public class EliasNpc : MonoBehaviour
{
    [SerializeField] private GameObject prompt;
    [SerializeField] private DialoguePlayer dialoguePlayer;
    [SerializeField] private LabKeypad keypad;
    [SerializeField] private float promptHeight = 2.2f;
    [SerializeField] private float turnSpeed = 240f;

    [Header("Quest")]
    [SerializeField] private string idCode = "84205";
    [SerializeField] private string keypadHeading = "ELIAS - CREW ID";
    [SerializeField] private string askedFlag = "elias_asked";
    [SerializeField] private string helpedFlag = "elias_helped";

    [Header("dialogue.json sections")]
    [SerializeField] private string askSection = "EL1";
    [SerializeField] private string wrongSection = "EL2";
    [SerializeField] private string rewardSection = "EL3";
    [SerializeField] private string repeatSection = "EL4";

    private TankController player;
    private bool playerInside;
    private bool talking;          // one of his sections is playing
    private bool reopenKeypad;     // the "wrong number" line is playing: keypad again after it
    private int endedFrame = -1;   // the E that closed a talk must not start the next one
    private Quaternion homeRotation;

    // Play Mode Options can skip the reload, so reset on enable
    private void OnEnable()
    {
        playerInside = false;
        talking = false;
        reopenKeypad = false;
        if (prompt != null) prompt.SetActive(false);
        if (dialoguePlayer != null) dialoguePlayer.Finished += OnTalkDone;
    }

    private void OnDisable()
    {
        if (dialoguePlayer != null) dialoguePlayer.Finished -= OnTalkDone;
        if (prompt != null) prompt.SetActive(false);
    }

    private void Start()
    {
        homeRotation = transform.rotation;
        if (keypad == null) keypad = FindAnyObjectByType<LabKeypad>(FindObjectsInactive.Include);
    }

    private void OnTriggerEnter(Collider other)
    {
        var tank = other.GetComponentInParent<TankController>();
        if (tank == null) return;
        player = tank;
        playerInside = true;
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.GetComponentInParent<TankController>() != null) playerInside = false;
    }

    private bool KeypadOpen => keypad != null && keypad.IsOpen;

    private void Update()
    {
        bool busy = talking || KeypadOpen;
        // Face Simon while he's close or talking; drift back to his spot otherwise
        if ((playerInside || busy) && player != null) TurnTowards(player.transform.position - transform.position);
        else transform.rotation = Quaternion.RotateTowards(transform.rotation, homeRotation, turnSpeed * 0.5f * Time.deltaTime);

        bool canTalk = playerInside && !busy && player != null && player.enabled && dialoguePlayer != null;
        if (prompt != null)
        {
            prompt.SetActive(canTalk);
            if (canTalk) PlacePrompt();
        }
        if (!canTalk || Time.frameCount == endedFrame) return;

        var kb = Keyboard.current;
        if (kb != null && kb.eKey.wasPressedThisFrame) StartTalk();
    }

    private void StartTalk()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        if (gm.HasFlags(new[] { helpedFlag })) Play(repeatSection);
        else if (gm.HasFlags(new[] { askedFlag })) OpenKeypad();
        else Play(askSection);
    }

    private void Play(string section)
    {
        if (prompt != null) prompt.SetActive(false);
        talking = true;
        dialoguePlayer.Play(section);   // freezes Simon; Finished fires when the last line closes
    }

    private void OpenKeypad()
    {
        if (keypad == null)
        {
            Debug.LogWarning("EliasNpc: no LabKeypad in the scene - run Tools > Deadheld > Build ID Gate Puzzle.");
            return;
        }
        if (prompt != null) prompt.SetActive(false);
        keypad.OpenFor(player, idCode, keypadHeading, OnCodeEntered);
    }

    private void OnCodeEntered(bool right)
    {
        if (right)
        {
            GameManager.Instance?.SetFlags(new[] { helpedFlag });
            Play(rewardSection);
        }
        else
        {
            reopenKeypad = true;
            Play(wrongSection);
        }
    }

    private void OnTalkDone()
    {
        if (!talking) return;   // not one of his
        talking = false;
        endedFrame = Time.frameCount;
        if (reopenKeypad)
        {
            reopenKeypad = false;
            OpenKeypad();
        }
    }

    private void TurnTowards(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), turnSpeed * Time.deltaTime);
    }

    private void PlacePrompt()
    {
        var cam = NpcInteract.ViewCamera();
        if (cam == null) { prompt.SetActive(false); return; }
        Vector3 screen = cam.WorldToScreenPoint(transform.position + Vector3.up * promptHeight);
        if (screen.z <= 0f) { prompt.SetActive(false); return; }
        prompt.transform.position = screen;
    }
}
