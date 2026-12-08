using UnityEngine;
using UnityEngine.InputSystem;
using TMPro; // TMP_Text, for the panel's text
using System.Collections.Generic; // List, for the pages


// A story object the player uses with E: an item to pick up (wrench, plate, pillow) or a document to read(tock card)
// It sets a story flag so dialogue and puzzles know it
public class StoryPickup : MonoBehaviour
{
    // Flag this sets, e.g. has_wrench (must match dialogue.json).
    // Empty, so a note can't give the wrench by mistake
    [SerializeField] private string setsFlag="";
    //Optional: flat it needs first, e.g. met_engineer
    [SerializeField] private string needsFlag="";
    // Optional: flag that turns this off, e.g. has_plate
    [SerializeField] private string hiddenByFlag="";
    // Optional: text shows when used (a note, a card, a label)
    [SerializeField, TextArea] private string documentText="";
    //On for documents you can  re-read; off for items that vanish
    [SerializeField] private bool staysAfterUse=false;
    // The "Press E" prompt shown while the player is close
    [SerializeField] private GameObject prompt;
    // Optional: empty object where the prompt floats
    [SerializeField] private Transform promptAnchor;
    // Optional: example lines from dialogue.json (e.g. SH_E6_002);
    // Only the version for the current timer stage plays
    [SerializeField] private string[] lineIds;
    // Optional: a whole scene from dialogue.json, e.g. S5
    [SerializeField] private string section="";
    // Optional: a page shown only the first time this is used (e.g. a memory beat), after the document
    [SerializeField, TextArea] private string firstTimeText="";
    // Story flag that remembers the first time is over (needed for firstTimeText)
    [SerializeField] private string firstTimeFlag="";
    // The on-screen panel and its text(reuse the dialogue panel)
    [SerializeField] private GameObject textPanel;
    [SerializeField] private TMP_Text panelText;
    // Optional: the DialoguePlayer whose sources speak the
    // pages (NPC_Guide's). Empty: pages stay silent
    [SerializeField] private DialoguePlayer voice;

    //True while the player stands in the trigger
    private bool playerInside;
    // Pages to show (document text first, then lines)
    private List<string> pages=new List<string>();
    // The line behind each page, same order as pages;
    // null for document and first-time pages (no voice)
    private List<DialogueLine> pageLines=new List<DialogueLine>();
    private int page;
    // True while the panel is open
    private bool reading;
    // Simon's controller, so reading can freeze him
    private TankController player;
    // True while this object is the one showing the prompt
    private bool promptShown;
    // Frame any pickup's panel closed (shared by all) 
    private static int closedFrame=-1;

    // Play Mode Options can skip the reload, so reset on enable
    private void OnEnable()
    {
        playerInside=false; reading=false; promptShown=false;
    }

    // After a battle the scene reloads but GameManager keeps its flags, so an item that was already taken hides again
    private void Start()
    {
        var gm=GameManager.Instance;
        if(!staysAfterUse && !string.IsNullOrEmpty(setsFlag) && gm!=null && gm.HasFlags(new[] { setsFlag }))
            gameObject.SetActive(false);
    }
    
    // The player walked into this object's trigger collider
    private void OnTriggerEnter(Collider other)
    {
        if(!other.CompareTag("Player")) return;
        // Only Simon has this script; others may share the tag
        var tank=other.GetComponentInParent<TankController>();
        if(tank==null) return;
        playerInside=true;
        player=tank;
    }
    
    // The player walked back out of it
    private void OnTriggerExit(Collider other)
    {
        if(other.CompareTag("Player")) playerInside=false;
    }

    // True when the flag this needs is set (or it needs nothing)
    private bool CanUse()
    {
        var gm=GameManager.Instance;
        // A later flag turns it off, e.g. has_plate
        if(gm!=null && !string.IsNullOrEmpty(hiddenByFlag) && gm.HasFlags(new[] { hiddenByFlag })) return false;
        if(string.IsNullOrEmpty(needsFlag)) return true;
        return gm!=null && gm.HasFlags(new[] { needsFlag });
    }

    private void Update()
    {
        // Panel open: E or Space turns the page; nothing else runs
        if(reading)
        {
            ShowPrompt(false);
            var keys=Keyboard.current;
            if(keys!=null && (keys.eKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame))
                NextPage();
            return;
        }

        // Show "press E" only when Simon is close, the story
        // allows it, and no other panel has him frozen
        bool canUse=playerInside && CanUse()
            && player!=null && player.enabled;
        ShowPrompt(canUse);

        // E while allowed: use the object
        var kb=Keyboard.current;
        if(canUse && kb!=null && kb.eKey.wasPressedThisFrame && Time.frameCount!=closedFrame)
            Use();
    }
    
    private void Use()
    {
        // A pure hint sets nothing, so only set a flag if one is types
        var gm=GameManager.Instance;
        if(gm!=null && !string.IsNullOrEmpty(setsFlag))
            gm.SetFlags(new[]{ setsFlag });

        // Pages: the document text first, then each examine line
        pages.Clear();
        pageLines.Clear();
        page=0;
        if(!string.IsNullOrEmpty(documentText))
        {
            pages.Add(documentText);
            pageLines.Add(null); // a document has no voice
        }
        // A one-off page, only until its flag is set
        if(gm!=null && !string.IsNullOrEmpty(firstTimeText) && !string.IsNullOrEmpty(firstTimeFlag)
            && !gm.HasFlags(new[] { firstTimeFlag }))
        {
            pages.Add(firstTimeText);
            pageLines.Add(null); // no voice for this page
            gm.SetFlags(new[] { firstTimeFlag });
        }
        // G, Y, or R right now ("G" if theres no GameManager)
        string stage=gm!=null ? gm.GetStage() : "G";
        // A whole scene first, if one is typed
        if(!string.IsNullOrEmpty(section))
            foreach(var l in DialogueDatabase.GetSection(section))
                AddLine(l, gm, stage);
        if(lineIds!=null)
        {
            foreach(var id in lineIds)
            {
                var line=DialogueDatabase.Get(id);
                // A mistyped id warns in the Console, no crash
                if(line==null)
                {
                    Debug.LogWarning("No dialogue line " + id, this);
                    continue;
                }
                AddLine(line, gm, stage);
            }
        }

        // Nothing to show: finish now; otherwise open the panel
        if(pages.Count==0 || textPanel==null || panelText==null)
        {
            Finish();
            return;
        }
        reading=true;
        // Simon stands still while the player reads
        LockPlayer(true);
        textPanel.SetActive(true);
        ShowPage(0);
    }

    // Puts page i on screen and speaks it, if it's a line
    private void ShowPage(int i)
    {
        panelText.text=pages[i];
        if(voice==null) return;
        // A document page cuts off the last page's voice
        if(pageLines[i]!=null) voice.PlayVoice(pageLines[i]);
        else voice.StopVoice();
    }
    
    // Adds a line as a page if its flags and stage allow it
    private void AddLine(DialogueLine line, GameManager gm, string stage)
    {
        // Skip lines whose flags aren't set yet
        if(gm!= null && !gm.HasFlags(line.needs)) return;
        // Keep only this stage's version (or "any time")
        if(!string.IsNullOrEmpty(line.stage)
            && line.stage!=stage) return;
        pages.Add(line.speaker+": "+line.text);
        pageLines.Add(line); // keep pageLines in step
        // Lines set flags too, e.g. asked_for_vial
        if(gm!=null) gm.SetFlags(line.sets);
    }
    // Next page, or close the panel after the last one
    private void NextPage()
    {
        page++;
        if(page<pages.Count) ShowPage(page);
        else Finish();
    }

    // Panel close (or nothing to show): items vanish others stay
    private void Finish()
    {
        if(reading && textPanel!=null)
            textPanel.SetActive(false);
        // The voice ends with the panel
        if(voice!=null) voice.StopVoice();
        // Give the controls back only if this object took them
        if(reading) LockPlayer(false);

        reading=false;
        // Stamp the frame so this E can't open another
        closedFrame=Time.frameCount;
        if(!staysAfterUse)
        {
            // Hide the prompt too, in case it isn't a child of this
            if(prompt!=null) prompt.SetActive(false);
            gameObject.SetActive(false);
        }
    }

    // Freeze or release Simon, like the keypad and pod do
    private void LockPlayer(bool locked)
    {
        if(player==null) return;
        player.enabled=!locked;
        if(!locked) return;

        // Stop him now, or he would keep sliding
        var rb=player.GetComponent<Rigidbody>();
        if(rb!=null) rb.linearVelocity=Vector3.zero;
        var anim=player.GetComponentInChildren<Animator>();
        if(anim!=null) anim.SetFloat("Speed", 0f);
    }

    // Float the prompt over this object on the current camera
    private void ShowPrompt(bool show)
    {
        if(prompt==null) return;
        Vector3 screen=Vector3.zero;
        if(show)
        {
            var cam=NpcInteract.ViewCamera();
            Vector3 at=promptAnchor!=null ? promptAnchor.position
                : transform.position+Vector3.up*0.5f;
            if(cam!=null) screen=cam.WorldToScreenPoint(at);
            // z is 0 or less when it's behind the camera
            show=cam!=null && screen.z>0f;
        }
        // Only hide it if this object showed it, so pickups
        // sharing one prompt don't turn it off for each other
        if(show || promptShown) prompt.SetActive(show);
        promptShown=show;
        if(show) prompt.transform.position=screen;
    }
}
