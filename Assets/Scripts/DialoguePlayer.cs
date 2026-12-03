using UnityEngine;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using TMPro;



// shows one line from dialogue.json on screen, if the story flags allow it.
public class DialoguePlayer : MonoBehaviour
{
    [SerializeField] private TMP_Text dialogueText; // drag the on screen text object here in the Inspector
    // The dialogue box, shown while a talk plays
    [SerializeField] private GameObject panel;
    // That sections's lines in order
    private List<DialogueLine> lines;
        
    // Which entry of lines is showing
    private int index;

    // True while a conversation is on screen.
    private bool playing;

    //Frame play ran on, so that E press is ignored.
    private int openedFrame;

    // Simon's controller, disabled while talking
    private TankController player;

    // Raised when the last line closes. NpcInteract
    //listens to chain S3 into S4 and unlock the hub.
    public event System.Action Finished;
    // Start a conversation with one seciton, e.g. "S3"
    public void Play(string section)
    {
        // Fetch the whole section once
        lines=DialogueDatabase.GetSection(section);
        playing=true;
        openedFrame=Time.frameCount;
        // Find Simon and freeze him while he talks
        player=FindFirstObjectByType<TankController>();
        LockPlayer(true);
        if(panel!=null) panel.SetActive(true); // show box
        ShowFrom(0);
    }

    void Update()
    {
        // No keyboard connected: nothing to read.
        var kb=Keyboard.current;
        if(kb==null) return;
        // Only read keys mid-talk, and not on the frame
        // the E press that opened the talk went down
        if(!playing|| Time.frameCount==openedFrame) return;
        // Only react on the frame the key goes down.
        if(kb.eKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
        {
            ShowFrom(index + 1);
        }
    }

    // True if this line should play right now.
    bool CanPlay(DialogueLine line)
    {
        // Question 1: are all the story flags this line needs set?
        bool flagsOk=GameManager.Instance.HasFlags(line.needs);

        // Question 2: does it have no stage, or is it the current stage?
        bool stageOk=string.IsNullOrEmpty(line.stage)|| line.stage==GameManager.Instance.GetStage();

        //play only if both answers are yes
        return flagsOk && stageOk;
        
    }
    
    // Shows the first playable line at or after start, or ends
    void ShowFrom(int start)
    {
        for(int i=start; i<lines.Count; i++)
        {
            // Not playable (wrong stage or flags): try the next one.
            if(!CanPlay(lines[i])) continue;

            index=i;
            var line=lines[i];
            dialogueText.text=line.speaker+": "+line.text;
            GameManager.Instance.SetFlags(line.sets);
            return;
        }

        // Nothing playable left: the conversation is over. 
        if(panel!=null) panel.SetActive(false); // hide box
        index=lines.Count;
        playing=false; // keys stop advancing
        LockPlayer(false); // Simon can walk again
        // Tell listeners (e.g. NpcInteract) it's over
        Finished?.Invoke();
    }

    // Freeze or release Simon, like StoryPickup does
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

}