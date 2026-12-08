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

    // Which section of dialogue.json to play, for example S1.
    [SerializeField] private string section="S1";

    // Tick to play section on Start. Off by default: NpcInteract and IntroSequence start their talks with Play,
    // and a default of true made NPC_Guide (which never saved this field) auto-play S1 in its panel.
    [SerializeField] private bool playOnStart=false;

    // Plays each line's recording (2D, Play On Awake off)
    [SerializeField] private AudioSource voiceSource;

    // Deimos's lines play here instead. Its filters make him
    // sound like he's on the hatch speaker.
    [SerializeField] private AudioSource radioSource;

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

    // Raised when the last line closes (not when Stop is called). NpcInteract
    //listens to chain S3 into S4 and unlock the hub; IntroSequence waits on it too.
    public event System.Action Finished;

    void Start()
    {
        if(playOnStart) Play(section);
    }

    // Start a conversation with one seciton, e.g. "S3"
    public void Play(string section)
    {
        this.section=section;
        // Fetch the whole section once
        lines=DialogueDatabase.GetSection(section);
        playing=true;
        openedFrame=Time.frameCount;
        // Find Simon and freeze him while he talks
        player=FindFirstObjectByType<TankController>();
        LockPlayer(true);
        if(panel!=null) panel.SetActive(true); // show box
        dialogueText.gameObject.SetActive(true);
        ShowFrom(0);
    }

    // Ends the conversation early and hides the text, without firing Finished.
    public void Stop()
    {
        if(lines!=null) index=lines.Count;
        playing=false; // keys stop advancing
        LockPlayer(false); // never leave Simon stuck
        dialogueText.gameObject.SetActive(false);
        StopVoice(); // cut the voice with the text
    }

    void Update()
    {
        // Nothing playing (not started yet, or already finished): nothing to advance.
        if(lines==null || index>=lines.Count) return;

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
            PlayVoice(line); // speak it too, if recorded
            GameManager.Instance.SetFlags(line.sets);
            return;
        }

        // Nothing playable left: the conversation is over.
        if(panel!=null) panel.SetActive(false); // hide box
        StopVoice(); // the last line's voice ends too
        index=lines.Count;
        playing=false; // keys stop advancing
        LockPlayer(false); // Simon can walk again
        // Tell listeners (e.g. NpcInteract, IntroSequence) it's over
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

    // Plays this line's recording, if it has one.
    // Public so StoryPickup pages (S5/S7/S9) can speak too
    public void PlayVoice(DialogueLine line)
    {
        // Cut the last line off, so two voices never overlap
        StopVoice();
        if(!line.voiced) return;
        // "VO/<id>" loads Assets/Audio/Resources/VO/<id>.wav
        var clip=Resources.Load<AudioClip>("VO/"+line.id);
        // Not recorded yet: the text still shows, just silent
        if(clip==null) return;
        // Deimos talks through the hatch speaker
        var source=line.speaker=="Deimos"
            ? radioSource : voiceSource;
        // No radio source wired yet: play him clean
        if(source==null) source=voiceSource;
        if(source==null) return;
        source.clip=clip;
        source.Play();
    }

    // Silences both sources: skipped line, end of talk or Stop
    public void StopVoice()
    {
        if(voiceSource!=null) voiceSource.Stop();
        if(radioSource!=null) radioSource.Stop();
    }

}
