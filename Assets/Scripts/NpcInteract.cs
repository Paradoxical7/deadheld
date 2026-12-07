using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

public class NpcInteract : MonoBehaviour
{
    [SerializeField] private GameObject prompt;
    [SerializeField] private GameObject dialoguePanel;
    [SerializeField] private TMP_Text dialogueText;
    [SerializeField] private ZoneMapUI zoneMap;
    [SerializeField] private float promptHeight = 2.1f;
    // Optional: the NPC's Animator, so talking can switch her into the Talk animation
    [SerializeField] private Animator npcAnimator;
    // Plays Minerva's S3 and S4 lines from dialogue.json
    [SerializeField] private DialoguePlayer dialoguePlayer;
    [SerializeField, TextArea] private string[] lines =
    {
        "You're awake... good. Not many come out of cryo anymore.",
        "The Main Hub is sealed. I've patched my access into its doors - they'll open for you now.",
        "Take this map of Zone 1. Press M to look at it.",
        "And stay out of the dark corners."
    };
    [SerializeField, TextArea] private string repeatLine = "The Hub is open. Check your map with M. Go.";
    // Kept separate from `lines` because the scene already saves its own copy of those.
    [SerializeField, TextArea] private string parasiteLine =
        "Check your parasite meter. That's all the time you've got. Don't let it hit zero - that's how they get you.";

    private bool playerInside;
    private bool talking;
    private int lineIndex;
    private string[] current;
    private TankController player;
    // True while dialoguePlayer is playing S3 or S4
    private bool storyTalk;
    // Frame the last talk ended on, to ignore that E press
    private int endedFrame=-1;
    // NpcPatrol stops walking while the player is close or talking.
    public bool Busy => CanTalk || talking;
    // NpcPatrol sets this while she walks to the hub
    public bool Travelling { get; set;}
    // No prompt and no talk until she gets there
    private bool CanTalk => playerInside && !Travelling;
    // NpcPatrol waits for this before she leaves
    public bool Talking => talking;
    public Transform Player => player != null ? player.transform : null;
    // Npc Patrol reads this to switch the walk animation on and off
    public Animator NpcAnimator=>npcAnimator;
    // Her dialogue box player; MinervaRescue plays the rescue lines through it
    public DialoguePlayer Dialogue=>dialoguePlayer;

    // Play Mode Options skips the reload, so these keep their last-session values.
    private void OnEnable()
    {
        playerInside=false; talking=false;lineIndex=0;
        storyTalk=false;
        //Hear when DialoguePlayer ends a section
        if(dialoguePlayer!=null)
        dialoguePlayer.Finished += OnStoryDone;
    }

    // Stop listening while this NPC is disabled
    private void OnDisable()
    {
        if(dialoguePlayer!=null)
        dialoguePlayer.Finished -= OnStoryDone;
    }
    private void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag("Player")) return;
        playerInside = true;
        player = other.GetComponentInParent<TankController>();
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player")) playerInside = false;
    }

    private void Update()
    {
        if (prompt != null)
        {
            bool show=CanTalk && !talking;
            prompt.SetActive(show);
            if (show) PlacePrompt();
        }

        var kb = Keyboard.current;
        if (kb == null) return;
        // DialoguePlayer owns the key during S3 and S4
        if(storyTalk || Time.frameCount==endedFrame) return;

        if (talking)
        {
            if (kb.eKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) NextLine();
            else if (kb.escapeKey.wasPressedThisFrame) EndTalk(false);
        }
        else if (CanTalk && kb.eKey.wasPressedThisFrame)
        {
            StartTalk();
        }
    }

    private void StartTalk()
    {
        // Story first: S3, then S4, played by DialoguePlayer
        string section=StorySection();
        if(section!=null && dialoguePlayer!=null)
        {
            // Set beffore play, in case it finishes at once
            storyTalk=true;
            talking=true;

            // Talk animation on; EndTalk turns it off
            if(npcAnimator!=null)
                npcAnimator.SetBool("Talking", true);

            dialoguePlayer.Play(section);
            return; // skip the old lines
        
            
        }        
        var gm = GameManager.Instance;
        bool alreadyHelped = gm != null && gm.hubUnlocked && gm.parasiteActive;
        if(alreadyHelped) current=new[] { HintLine() };
        else if (string.IsNullOrEmpty(parasiteLine)) current = lines;
        else
        {
            current = new string[lines.Length + 1];
            lines.CopyTo(current, 0);
            current[lines.Length] = parasiteLine;   // closing line: the parasite handoff
        }
        lineIndex = 0;
        talking = true;
        dialogueText.text = current[0];
        dialoguePanel.SetActive(true);
        LockPlayer(true);
        // Switch the NPC into her Talk animation while the panel is open.
        if(npcAnimator!=null) npcAnimator.SetBool("Talking", true);
    }

    private void NextLine()
    {
        lineIndex++;
        if (lineIndex < current.Length) dialogueText.text = current[lineIndex];
        else EndTalk(true);
    }

    // Leaving early with Escape doesn't hand anything over; the player has to hear him out.
    private void EndTalk(bool finished)
    {
        talking = false;
        dialoguePanel.SetActive(false);
        LockPlayer(false);

        // Back to idle; placed beffore the early return so Escape also stops
        // the Talk animation.
        if(npcAnimator!=null) npcAnimator.SetBool("Talking", false);

        var gm = GameManager.Instance;
        if (!finished || gm == null) return;

        if (!gm.hubUnlocked)
        {
            gm.UnlockHubAndGiveMap();
            if (zoneMap != null) zoneMap.AnnounceMap();
        }
        // Checked on its own so the meter still starts if the hub was opened another way (e.g. the F8 debug key).
        if (!gm.parasiteActive) gm.ActivateParasite();
    }

    //Which story section the next talk plays, or null
    // once both are heard ( then the repeat line plays).
    private string StorySection()
    {
        var gm=GameManager.Instance;
        if(gm==null) return null;
        if(!gm.HasFlags(new[] { "met_student" }))
            return "S3";
        if(!gm.HasFlags(new[] { "knows_engineering" }))
            return "S4";
        // Deimos asked for the vial: she has S8 ready
        if(gm.HasFlags(new[] { "asked_for_vial" }) 
            && !gm.HasFlags(new[] { "has_recording"}))
            return "S8";
        return null;
    }
    // Next goal from the story flags, so a lost player can ask minerva where to go 
    private string HintLine()
    {
        var gm=GameManager.Instance;
        if(gm==null) return repeatLine;
        if(!gm.HasFlags(new[] { "met_engineer" }))
            return "Find Deimos. East, past the drive corridor.";
        if(!gm.HasFlags(new[] { "has_plate" }))
            return "Deimos needs a wrench and a plate. Try Maintenance.";
        if(!gm.HasFlags(new[] { "delivered_wrench_plate" }))
            return "Take them to Deimos's hatch.";
        // After S8: she sends Simon back with both
        if(!gm.HasFlags(new[] { "asked_for_pillow"}))
            return "Bring the vial and the recording to Deimos.";
        return repeatLine;
    }

    // DialoguePlayer finished a sectin: same hand-off as the old lines
    private void OnStoryDone()
    {
        if(!storyTalk) return; // another script's talk
        storyTalk=false;
        // This E press must not start the next talk
        endedFrame=Time.frameCount;
        EndTalk(true);
    }
    private void PlacePrompt()
    {
        Camera cam = ViewCamera();
        if (cam == null) return;
        Vector3 screen = cam.WorldToScreenPoint(transform.position + Vector3.up * promptHeight);
        if (screen.z < 0f) { prompt.SetActive(false); return; }
        prompt.transform.position = screen;
    }

    // The fixed zone cameras sit above the Main Camera by depth, so the deepest enabled one is what's on screen.
    // Public so the keypad and pod prompts place themselves with the same camera.
    public static Camera ViewCamera()
    {
        Camera best = null;
        foreach (var c in Camera.allCameras)
            if (best == null || c.depth > best.depth) best = c;
        return best;
    }

    private void LockPlayer(bool locked)
    {
        if (player == null) return;
        player.enabled = !locked;

        if (locked)
        {
            var rb = player.GetComponent<Rigidbody>();
            rb.linearVelocity = Vector3.zero;
            var anim = player.GetComponentInChildren<Animator>();
            if (anim != null) anim.SetFloat("Speed", 0f);
        }
    }
}
