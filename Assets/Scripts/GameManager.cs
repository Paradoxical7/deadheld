using UnityEngine;
using System.Collections.Generic;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance;   // the one global instance

    [Header("Enemy that triggered combat")]
    public EnemyIdentity.EnemyRole pendingEnemyRole;
    public EnemyIdentity.EnemyStage pendingEnemyStage;
    public bool hasPendingEnemy = false;

    public string pendingEnemyId;                 // which enemy triggered combat
    private HashSet<string> defeatedEnemies = new HashSet<string>();

    public enum Outcome { None, Won, Lost }
    public Outcome lastOutcome = Outcome.None;

    [Header("Room 01 puzzle")]
    public bool codeFound = false;
    public bool doorUnlocked = false;
    public string puzzleCode;                     // generated once per run

    [Header("Zone 1 progress")]
    public bool hubUnlocked = false;              // set by the guide NPC; opens the Main Hub doors
    public bool hasZoneMap = false;               // player can view the Zone 1 map (M)
    public bool labDoorUnlocked = false;          // Simon's crew ID was accepted at a Lab door keypad
    public bool labEnemyDefeated = false;         // the Lab enemy was beaten: the security lockdown lifts
    public const string LabDoorCode = "29147";    // Simon Hale's crew ID, on the Security roster
    public const string LabEnemyId = "Lab_Enemy"; // EnemyID.id of the enemy guarding the Lab
    public const string CrewEnemyId = "Crew_Enemy";   // EnemyID.id of the optional Crew Quarters enemy
    public float crewBonusMaxHP = 40f;                // permanent boost for beating it (once per run)
    public float crewBonusCrit = 10f;
    public int minervaSaves = 0;                  // battles lost that Minerva pulled Simon back from
    public const int MaxMinervaSaves = 4;         // the next loss after this many is a real game over
    private bool rescuePending;                   // a lost battle is reloading Zone 1 for a Minerva rescue

    private HashSet<string> storyFlags=new HashSet<string>();   // names for dialogue.json "needs"/"sets"

    [Header("Battle return")]
    public string returnScene;            // scene to come back to after a battle
    public Vector3 returnPosition;        // where the player stood when combat started
    public bool hasReturnPoint = false;

    [Header("Player stats (persist across scenes)")]
    public float maxHP = 100f;                    // matches the battle player's baseHP
    public float currentHP = 100f;
    [Range(0f, 1f)] public float lossRecoverFraction = 0.25f;   // HP you come back with after losing a fight

    [Header("Exploration stamina (separate from battle NRG)")]
    public float maxEnergy = 100f;
    public float currentEnergy = 100f;
    public float sprintDrainPerSecond = 20f;
    public float energyRegenPerSecond = 12f;
    public float regenDelay = 0.75f;              // pause after sprinting before energy refills
    public float sprintResumeEnergy = 15f;        // after running dry, wait for this much before sprinting again
    private bool sprintExhausted;
    private float lastSprintTime;
    // Simon, found again after each scene reload
    private TankController player;

    [Header("Parasite meter (granted by the guide NPC)")]
    public bool parasiteActive = false;
    public float parasiteMax = 1800f;             // seconds of life when full (30 min)
    public float parasiteCurrent = 1800f;
    public float parasiteDrainPerSecond = 1f;     // 1 = the meter counts down in real seconds
    // Lowest the meter goes before the reveal: 70% of parasiteMax, so GetStage stays "G" until then
    public float parasiteRevealFloor=1260f;
    public float parasiteRestorePerKill = 120f;   // time bought back per fight won
    public string battleSceneName = "TurnBasedScene";   // the meter is paused while this scene is active
    public string mainMenuScene = "MainMenu";
    public float deathScreenSeconds = 3f;
    private bool dying;

    void Awake()
    {
        // singleton: keep only one, and survive scene loads
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += OnSceneLoaded;
        puzzleCode = Random.Range(0, 10000).ToString("D4");
        ResetPlayerStats();
        // The clock runs from wake-up; the HUD hides it until Minerva tells simon (clock_seen)
        ActivateParasite();
    }

    // Marks story flags as set; called when a dialogue line's "sets" fire
    public void SetFlags(string[] flags)
    {
        if(flags==null) return;
        foreach(var f in flags) storyFlags.Add(f);
    }

    // true when every flags in "needs" is already set
    public bool HasFlags(string[] needs)
    {
        if (needs == null) return true; // no requirements listed, so the line is allowed
        foreach(var f in needs) if (!storyFlags.Contains(f)) return false;
        return true;
    }

    

    // Which timer stage we are in. Matches "stage" in dialogue.json.
    public string GetStage()
    {
        // Before the guides gives the parasite, the clock is always green.
        if(!parasiteActive) return "G";

        // How much of the meter is left, from 0 to 1.
        float left = parasiteCurrent / parasiteMax;
        
        // if parasiteCurrent has more than 2/3 of the time left play green line
        if(left > 2f/3f) return "G";
        // if parasiteCurrent has more than 1/3 of the timer left play yellow line
        if(left > 1f/3f) return "Y";
        // if parasiteCurrent has less than 1/3 of the timer left play red line
        return "R";
    }

    // fresh run: full health and stamina
    public void ResetPlayerStats()
    {
        currentHP = maxHP;
        currentEnergy = maxEnergy;
        sprintExhausted = false;
        minervaSaves = 0;
    }

    // Called by BattleOutcome when Simon loses a fight. Minerva rescues him the first MaxMinervaSaves times
    // (fade out, back to Zone 1 beside her); after that it's a real game over. Returns true when it took over.
    public bool HandleBattleLoss()
    {
        if (dying) return true;
        if (minervaSaves >= MaxMinervaSaves)
        {
            Debug.Log("GameManager: battle lost with no rescues left - game over");
            StartCoroutine(GameOver("no one came for you this time"));
            return true;
        }
        minervaSaves++;
        Debug.Log("GameManager: battle lost - Minerva rescue " + minervaSaves + "/" + MaxMinervaSaves);
        string back = !string.IsNullOrEmpty(returnScene) ? returnScene : "Room_01";
        Rescue().FadeOutThenLoad(() =>
        {
            rescuePending = true;
            SceneManager.LoadScene(back);
        });
        return true;
    }

    private MinervaRescue Rescue()
    {
        var r = GetComponent<MinervaRescue>();
        return r != null ? r : gameObject.AddComponent<MinervaRescue>();
    }

    // called by the battle scene when a fight ends
    public void SetHPFromBattle(float remainingHP, bool lost)
    {
        currentHP = lost
            ? Mathf.Max(1f, maxHP * lossRecoverFraction)   // no game over yet, so a loss sends you back weakened
            : Mathf.Clamp(remainingHP, 1f, maxHP);
        Debug.Log("GameManager: player HP after battle " + currentHP + "/" + maxHP);
    }

    // called every frame by the exploration controller; returns whether the player may sprint this frame
    public bool TickSprint(bool wantsToSprint, float deltaTime)
    {
        if (currentEnergy <= 0f) sprintExhausted = true;
        else if (sprintExhausted && currentEnergy >= sprintResumeEnergy) sprintExhausted = false;

        bool sprinting = wantsToSprint && !sprintExhausted;
        if (sprinting)
        {
            currentEnergy = Mathf.Max(0f, currentEnergy - sprintDrainPerSecond * deltaTime);
            lastSprintTime = Time.time;
        }
        else if (Time.time - lastSprintTime >= regenDelay)
        {
            currentEnergy = Mathf.Min(maxEnergy, currentEnergy + energyRegenPerSecond * deltaTime);
        }
        return sprinting;
    }

    void OnDestroy()
    {
        // unsubscribing a handler that was never added is harmless, and a dying GameManager clears Instance first
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (dying) Time.timeScale = 1f;
    }

    void Update()
    {
        if (!parasiteActive || dying) return;
        if (SceneManager.GetActiveScene().name == battleSceneName) return;   // the parasite waits out battles
        // Talks freeze Simon; the parasite waits too
        if(player==null)
            player=FindFirstObjectByType<TankController>();
        if(player!=null && !player.enabled) return;

        // Before the reveal the clock can't kill him
        float floor=storyFlags.Contains("clock_seen") ? 0f : parasiteRevealFloor;
        parasiteCurrent=Mathf.Max(floor, parasiteCurrent-parasiteDrainPerSecond*Time.deltaTime);
        if (parasiteCurrent <= 0f) StartCoroutine(ParasiteDeath());
    }

    // the guide NPC hands the parasite over: the meter starts full and begins draining
    public void ActivateParasite()
    {
        parasiteActive = true;
        parasiteCurrent = parasiteMax;
        Debug.Log("GameManager: parasite meter active (" + parasiteMax + "s)");
    }

    private System.Collections.IEnumerator ParasiteDeath()
    {
        Debug.Log("GameManager: parasite meter hit zero - the player is dead");
        return GameOver("the parasite took over");
    }

    // The real game over: the "THEY GOT YOU" card, then back to the main menu with a fresh GameManager.
    private System.Collections.IEnumerator GameOver(string subtitle)
    {
        dying = true;
        ShowDeathScreen(subtitle);
        Time.timeScale = 0f;
        yield return new WaitForSecondsRealtime(deathScreenSeconds);
        Time.timeScale = 1f;

        // Fresh run: drop this GameManager so the one in the level scene starts clean
        // (parasite off, full HP, puzzles and enemies reset), and clear the static battle progress
        // (stat bonuses, items, weapons) so none of it carries into the next run.
        PlayerProgress.ResetAll();
        Instance = null;
        SceneManager.LoadScene(mainMenuScene);
        Destroy(gameObject);
    }

    // A plain "they got you" card; it lives under this object, so it goes when the GameManager does.
    private void ShowDeathScreen(string subtitle)
    {
        var canvasGO = new GameObject("ParasiteDeathScreen", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        var scaler = canvasGO.GetComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        var bg = new GameObject("Black", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        bg.transform.SetParent(canvasGO.transform, false);
        var bgRect = (RectTransform)bg.transform;
        bgRect.anchorMin = Vector2.zero;
        bgRect.anchorMax = Vector2.one;
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;
        bg.GetComponent<UnityEngine.UI.Image>().color = new Color(0.02f, 0f, 0f, 0.96f);

        DeathText(canvasGO.transform, "THEY GOT YOU", 110f, new Color(0.75f, 0.08f, 0.06f), 40f);
        DeathText(canvasGO.transform, subtitle, 32f, new Color(0.55f, 0.55f, 0.55f), -60f);
    }

    private static void DeathText(Transform parent, string text, float size, Color color, float y)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(1600f, 160f);
        rt.anchoredPosition = new Vector2(0f, y);
        var t = go.AddComponent<TMPro.TextMeshProUGUI>();
        if (TMPro.TMP_Settings.defaultFontAsset != null) t.font = TMPro.TMP_Settings.defaultFontAsset;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = TMPro.TextAlignmentOptions.Center;
        t.characterSpacing = 12f;
        t.raycastTarget = false;
    }

    // after returning from a battle, drop the player back where they were
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // A lost battle: MinervaRescue puts him next to her behind the black screen once the scene has started
        // (or back at the fight spot if she can't be found), instead of the usual return below.
        if (rescuePending && (string.IsNullOrEmpty(returnScene) || scene.name == returnScene))
        {
            rescuePending = false;
            Vector3 fallback = returnPosition;
            hasReturnPoint = false;
            Rescue().Begin(fallback, minervaSaves >= MaxMinervaSaves ? "R2" : "R1");
            return;
        }
        if (!hasReturnPoint) return;
        if (!string.IsNullOrEmpty(returnScene) && scene.name != returnScene) return;

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null)
        {
            CharacterController cc = p.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;        // CC fights direct position sets
            p.transform.position = returnPosition;
            Rigidbody rb = p.GetComponent<Rigidbody>();
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            if (cc != null) cc.enabled = true;
            // He may be between camera zones
            CameraZone.ShowNearest(returnPosition);
        }
        hasReturnPoint = false;
    }

    public void SetReturnPoint(string sceneName, Vector3 pos)
    {
        returnScene = sceneName;
        returnPosition = pos;
        hasReturnPoint = true;
    }

    public void SetPendingEnemy(EnemyIdentity.EnemyRole role, EnemyIdentity.EnemyStage stage)
    {
        pendingEnemyRole = role;
        pendingEnemyStage = stage;
        hasPendingEnemy = true;
        Debug.Log("GameManager: battle queued vs " + role + " (" + stage + ")");
    }

    // called once per won fight (BattleOutcome); also buys back parasite time
    public void MarkEnemyDefeated(string id)
    {
        if (parasiteActive)
            parasiteCurrent = Mathf.Min(parasiteMax, parasiteCurrent + parasiteRestorePerKill);

        bool firstTime = !string.IsNullOrEmpty(id) && defeatedEnemies.Add(id);

        // Only the Lab enemy lifts the lockdown on the sealed room doors.
        if (id == LabEnemyId && !labEnemyDefeated)
        {
            labEnemyDefeated = true;
            Debug.Log("GameManager: Lab enemy defeated - security lockdown lifted");
        }
        // The optional Crew Quarters enemy: a one-time permanent boost, on top of the normal reward pick.
        else if (id == CrewEnemyId && firstTime)
        {
            ApplyCrewBoost();
        }
    }

    // Same as the reward screen's Health / Crit boosts. Runs while the battle scene is still up, so the
    // live battle HP is raised too; otherwise the win's HP save would clamp the extra current HP away.
    private void ApplyCrewBoost()
    {
        maxHP += crewBonusMaxHP;
        currentHP += crewBonusMaxHP;
        foreach (PlayerState ps in FindObjectsByType<PlayerState>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            ps.player.baseHP += crewBonusMaxHP;
            ps.player.currentHP += crewBonusMaxHP;
        }
        PlayerProgress.bonusCrit += crewBonusCrit;
        Debug.Log($"GameManager: Crew enemy defeated - +{crewBonusMaxHP} max HP (now {maxHP}), " +
                  $"+{crewBonusCrit}% crit (now {PlayerProgress.Crit}%)");
    }

    public bool IsEnemyDefeated(string id)
    {
        return !string.IsNullOrEmpty(id) && defeatedEnemies.Contains(id);
    }

    public void MarkCodeFound()
    {
        codeFound = true;
        Debug.Log("GameManager: puzzle code found");
    }

    public void UnlockHubAndGiveMap()
    {
        hubUnlocked = true;
        hasZoneMap = true;
        Debug.Log("GameManager: Main Hub unlocked, Zone 1 map given");
    }

    // The Lab door keypads: Simon's crew ID opens every Lab door.
    public bool TryUnlockLabDoor(string entered)
    {
        if (entered != LabDoorCode) return false;
        labDoorUnlocked = true;
        Debug.Log("GameManager: crew ID accepted - Lab door unlocked");
        return true;
    }

    public bool TryUnlockDoor(string entered)
    {
        if (entered != puzzleCode) return false;
        doorUnlocked = true;
        return true;
    }

    // the Antidote item: buys back parasite time. Returns false (with a message) if it can't be used now.
    public bool TryAddParasiteTime(float seconds, out string message)
    {
        // No antidote before simon knows about the clock
        if(!parasiteActive || dying || !storyFlags.Contains("clock_seen"))
        {
            message = "You aren't infected yet. Save it for later.";
            return false;
        }
        if (parasiteCurrent >= parasiteMax)
        {
            message = "The parasite meter is already full.";
            return false;
        }

        float before = parasiteCurrent;
        parasiteCurrent = Mathf.Min(parasiteMax, parasiteCurrent + seconds);
        message = "Antidote used: +" + Mathf.RoundToInt(parasiteCurrent - before) + " seconds.";
        Debug.Log("GameManager: " + message);
        return true;
    }
}
