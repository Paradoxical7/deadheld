using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;

public class EnemyState : MonoBehaviour
{
    private BattleStateMachine BSM;
    public TurnBasedPlayer enemy;

    public enum TurnState { WAITING, ACTION, DEAD }
    public TurnState currentState;

    private Vector3 startPosition;
    private bool actionStarted = false;
    public GameObject playerToAttack;
    private float animSpeed = 0.3f;

    [FormerlySerializedAs("moves")]
    public List<PlayerMove> attackMoves = new List<PlayerMove>();
    public float healThreshold = 0.6f; // heal allies below this fraction of max HP
    public float protectThreshold = 0.4f; // protect allies below this fraction of max HP
    [HideInInspector] public GameObject protector; // set on the enemy being covered
    private GameObject protectedAlly; // set on the Guard
    public string displayName;
    public bool reserveEnergyForProtect = true; // keep enough energy banked for Protect

    public float focusExtraEnergy = 1f;
    public float focusDamageIncrease = 0.15f;
    public float guardDamageReduction = 0.5f;

    [System.NonSerialized] public StatusEffects statuses = new StatusEffects();
    private readonly Dictionary<PlayerMove, int> cooldowns = new Dictionary<PlayerMove, int>();
    private PlayerMove currentMove;

    public bool justSummoned; // set by BSM, makes a new arrival skip its first turn
    public bool IsAlive { get { return currentState != TurnState.DEAD; } }

    private Animator animator;

    [Header("Combat Audio")]
    public AudioSource enemyAudio;
    public AudioClip attackSound;
    public AudioClip hurtSound;

    void Start()
    {
        animator = GetComponentInChildren<Animator>(); // the boss model's Animator

        currentState = TurnState.WAITING;
        BSM = GameObject.Find("BattleManager").GetComponent<BattleStateMachine>();
        startPosition = transform.position;

        enemy.currentHP = enemy.baseHP;
        enemy.currentNRG = 0f;
    }

    void Update()
    {
        if (currentState == TurnState.ACTION)
        {
            StartCoroutine(TimeForAction());
        }
    }

    // energy and cooldowns
    public void GainEnergy(float amount)
    {
        enemy.currentNRG = Mathf.Min(enemy.currentNRG + amount, enemy.baseNRG);
    }

    public bool HasEnoughEnergy(float cost) { return enemy.currentNRG >= cost; }

    public void SpendEnergy(float amount)
    {
        enemy.currentNRG = Mathf.Max(0f, enemy.currentNRG - amount);
    }

    public int CooldownRemaining(PlayerMove move)
    {
        int c;
        return cooldowns.TryGetValue(move, out c) ? c : 0;
    }

    public bool CanUse(PlayerMove move)
    {
        return HasEnoughEnergy(move.energyCost) && CooldownRemaining(move) == 0;
    }

    // spend the energy and start the cooldown (same rule as the player)
    public void BeginMove(PlayerMove move)
    {
        SpendEnergy(move.energyCost);
        if (move.cooldown > 0) cooldowns[move] = move.cooldown + 1;
    }

    private void TickCooldowns()
    {
        foreach (PlayerMove move in new List<PlayerMove>(cooldowns.Keys))
        {
            cooldowns[move]--;
            if (cooldowns[move] <= 0) cooldowns.Remove(move);
        }
    }

    // healing
    GameObject FindMostHurtAlly()
    {
        GameObject best = null;
        float lowest = healThreshold;
        foreach (GameObject ally in BSM.EnemyInBattle)
        {
            if (ally == null) continue;
            EnemyState es = ally.GetComponent<EnemyState>();
            if (es == null || es.enemy.baseHP <= 0) continue;
            float pct = es.enemy.currentHP / es.enemy.baseHP;
            if (pct < lowest)
            {
                lowest = pct;
                best = ally;
            }
        }
        return best;
    }

    public void Heal(float amount)
    {
        enemy.currentHP = Mathf.Min(enemy.currentHP + amount, enemy.baseHP);
        Debug.Log(enemy.name + " healed " + amount + ". HP now: " + enemy.currentHP);
    }

    public void DoHeal(GameObject target, float amount)
    {
        StartCoroutine(HealRoutine(target, amount));
    }

    private IEnumerator HealRoutine(GameObject target, float amount)
    {
        yield return new WaitForSeconds(0.5f);
        if (target != null)
        {
            EnemyState es = target.GetComponent<EnemyState>();
            if (es != null) es.Heal(amount);
        }
        yield return new WaitForSeconds(0.3f);
        BSM.onActionComplete();
    }

    // guard protection
    GameObject FindAllyToProtect()
    {
        GameObject best = null;
        float lowest = protectThreshold;
        foreach (GameObject ally in BSM.EnemyInBattle)
        {
            if (ally == null || ally == gameObject) continue;
            EnemyState es = ally.GetComponent<EnemyState>();
            if (es == null || es.enemy.baseHP <= 0) continue;
            float pct = es.enemy.currentHP / es.enemy.baseHP;
            if (pct < lowest) { lowest = pct; best = ally; }
        }
        return best; // weakest ally under the threshold, or null
    }

    public void ClearProtection()
    {
        if (protectedAlly != null)
        {
            EnemyState es = protectedAlly.GetComponent<EnemyState>();
            if (es != null && es.protector == gameObject) es.protector = null;
        }
        protectedAlly = null;
    }

    public void DoProtect(GameObject ally)
    {
        ClearProtection();
        if (ally != null)
        {
            EnemyState es = ally.GetComponent<EnemyState>();
            if (es != null)
            {
                es.protector = gameObject;
                protectedAlly = ally;
                Debug.Log(gameObject.name + " is protecting " + ally.name);
            }
        }
        BSM.onActionComplete();
    }

    // weapon passives (Machete)
    public void ApplyBleedStack()
    {
        statuses.ApplyStack(StatusId.Bleed, "Bleed", true, PassiveRules.BleedBurstStacks, 0,
            s => s + "/" + PassiveRules.BleedBurstStacks + " stacks. Takes " + PassiveRules.BleedTickDamage
                 + " damage each turn. At " + PassiveRules.BleedBurstStacks + " stacks it bursts for "
                 + Mathf.RoundToInt(PassiveRules.BleedBurstPercent * 100f) + "% of max HP.");

        if (statuses.Stacks(StatusId.Bleed) >= PassiveRules.BleedBurstStacks)
        {
            statuses.Remove(StatusId.Bleed);
            float burst = enemy.baseHP * PassiveRules.BleedBurstPercent;
            Debug.Log(enemy.name + " bleed burst for " + burst);
            LoseHP(burst);
        }
    }

    public void ApplyPoisonStack()
    {
        statuses.ApplyStack(StatusId.Poison, "Poison", true, PassiveRules.PoisonMaxStacks, PassiveRules.PoisonDuration,
            s => s + "/" + PassiveRules.PoisonMaxStacks + " stacks. Takes "
                 + (s * PassiveRules.PoisonDamagePerStack) + " damage each turn.");
    }

    // bleed and poison hurt at the start of this enemy's turn. Returns false if it died.
    private bool TickDamageOverTime()
    {
        float dot = 0f;
        if (statuses.Has(StatusId.Bleed)) dot += PassiveRules.BleedTickDamage;
        if (statuses.Has(StatusId.Poison)) dot += PassiveRules.PoisonDamagePerStack * statuses.Stacks(StatusId.Poison);
        if (dot <= 0f) return true;

        Debug.Log(enemy.name + " takes " + dot + " damage from bleed/poison");
        return LoseHP(dot);
    }

    // enemy AI
    public void TakeTurn()
    {
        if (BSM.PlayerInBattle.Count == 0)
        {
            Debug.Log("All players are dead. Game over.");
            return;
        }

        if (justSummoned)
        {
            justSummoned = false;
            Debug.Log(gameObject.name + " just arrived and sits this turn out");
            BSM.onActionComplete();
            return;
        }

        GainEnergy(1f);
        if (statuses.Has(StatusId.Surge)) GainEnergy(statuses.Magnitude(StatusId.Surge)); // Surge: bonus energy

        if (!TickDamageOverTime())
        {
            BSM.onActionComplete(); // it died to bleed/poison, hand the turn on
            return;
        }

        statuses.Remove(StatusId.Guard);
        statuses.Remove(StatusId.Focus);
        statuses.Tick(); // timed effects (Fortify, Surge, Poison) count down on this enemy's turn
        TickCooldowns();
        ClearProtection();

        // players who aren't already afraid (Scream is wasted on them)
        List<GameObject> fearTargets = BSM.PlayerInBattle
            .Where(p => !p.GetComponent<PlayerState>().IsFeared).ToList();
        System.Func<PlayerMove, bool> usefulDebuff = m => m.effect != MoveEffect.Fear || fearTargets.Count > 0;

        List<PlayerMove> affordable = attackMoves.Where(m => CanUse(m)).ToList(); // energy AND cooldown
        List<PlayerMove> summons = affordable.Where(m => m.kind == MoveKind.Summon && m.summonPrefab != null).ToList();
        List<PlayerMove> heals = affordable.Where(m => m.kind == MoveKind.Heal).ToList();
        List<PlayerMove> attacks = affordable.Where(m => m.kind == MoveKind.Attack).ToList();
        List<PlayerMove> protects = affordable.Where(m => m.kind == MoveKind.Protect).ToList();
        List<PlayerMove> buffs = affordable.Where(m => m.kind == MoveKind.Buff
            && ((m.effect == MoveEffect.Fortify && !statuses.Has(StatusId.Fortify))
             || (m.effect == MoveEffect.Surge && !statuses.Has(StatusId.Surge)))).ToList();
        List<PlayerMove> debuffs = affordable.Where(m => m.kind == MoveKind.Debuff && usefulDebuff(m)).ToList();
        GameObject healTarget = FindMostHurtAlly();
        GameObject protectTarget = FindAllyToProtect();

        attacks = attacks.Where(m => m.effect != MoveEffect.Siphon || enemy.currentHP < enemy.baseHP).ToList();

        // 1) saving for a summon or a debuff we can't afford yet (it's ready now or next turn)
        PlayerMove savingFor = attackMoves.FirstOrDefault(m =>
            ((m.kind == MoveKind.Summon && m.summonPrefab != null && BSM.HasFreeEnemySlot())
             || (m.kind == MoveKind.Debuff && usefulDebuff(m)))
            && !HasEnoughEnergy(m.energyCost)
            && m.energyCost <= enemy.baseNRG
            && CooldownRemaining(m) <= 1);

        // 2) keep enough energy banked for Protect while there are allies to protect
        PlayerMove protectMove = attackMoves.Where(m => m.kind == MoveKind.Protect)
                                            .OrderBy(m => m.energyCost).FirstOrDefault();
        float reserve = 0f;
        if (reserveEnergyForProtect && protectMove != null
            && protectMove.energyCost <= enemy.baseNRG
            && CooldownRemaining(protectMove) <= 1 // ready now or next turn
            && BSM.EnemyInBattle.Count > 1)
            reserve = protectMove.energyCost;

        // free moves are always allowed; paid moves must leave the reserve intact
        System.Func<PlayerMove, bool> canSpend = m =>
            m.energyCost <= 0f || (savingFor == null && enemy.currentNRG - m.energyCost >= reserve);
        attacks = attacks.Where(canSpend).ToList();
        buffs = buffs.Where(canSpend).ToList();
        debuffs = debuffs.Where(canSpend).ToList();

        HandleTurn myTurn = new HandleTurn();
        myTurn.Attacker = gameObject.name;
        myTurn.Type = "Enemy";
        myTurn.AttackersGameObject = gameObject;

        if (summons.Count > 0 && BSM.HasFreeEnemySlot())
        {
            myTurn.Action = "Summon";
            myTurn.Move = summons[Random.Range(0, summons.Count)];
            myTurn.AttackersTarget = null;
        }
        else if (healTarget != null && heals.Count > 0)
        {
            myTurn.Action = "Heal";
            myTurn.Move = heals[Random.Range(0, heals.Count)];
            myTurn.AttackersTarget = healTarget;
        }
        else if (protects.Count > 0 && protectTarget != null)
        {
            myTurn.Action = "Protect";
            myTurn.Move = protects[Random.Range(0, protects.Count)];
            myTurn.AttackersTarget = protectTarget;
        }
        else if (buffs.Count > 0)
        {
            myTurn.Action = "Buff";
            myTurn.Move = buffs[Random.Range(0, buffs.Count)];
            myTurn.AttackersTarget = null;
        }
        else if (debuffs.Count > 0)
        {
            PlayerMove debuff = debuffs[Random.Range(0, debuffs.Count)];
            myTurn.Action = "Debuff";
            myTurn.Move = debuff;
            myTurn.AttackersTarget = debuff.effect == MoveEffect.Fear
                ? fearTargets[Random.Range(0, fearTargets.Count)]
                : BSM.PlayerInBattle[Random.Range(0, BSM.PlayerInBattle.Count)];
        }
        else if (attacks.Count > 0)
        {
            myTurn.Action = "Attack";
            myTurn.Move = attacks[Random.Range(0, attacks.Count)];
            myTurn.AttackersTarget = BSM.PlayerInBattle[Random.Range(0, BSM.PlayerInBattle.Count)];
        }
        else
        {
            myTurn.Action = (Random.value < 0.5f) ? "Focus" : "Guard";
            myTurn.AttackersTarget = null;
        }

        Debug.Log(gameObject.name + " | energy=" + enemy.currentNRG + "/" + enemy.baseNRG
            + " | chose " + myTurn.Action + (myTurn.Move != null ? "/" + myTurn.Move.moveName : ""));

        BSM.CollectActions(myTurn);
    }

    // actions
    public void PerformAttack(PlayerMove move, GameObject target)
    {
        BeginMove(move);
        currentMove = move;
        playerToAttack = target;
        currentState = TurnState.ACTION;
    }

    public void PerformSummon(PlayerMove move)
    {
        BeginMove(move);
        StartCoroutine(SummonRoutine(move));
    }

    private IEnumerator SummonRoutine(PlayerMove move)
    {
        Debug.Log(gameObject.name + " used " + move.moveName);
        yield return new WaitForSeconds(0.5f);

        GameObject spawned = BSM.SummonEnemy(move.summonPrefab);
        Debug.Log("Summon result: " + (spawned != null ? spawned.name : "NOTHING SPAWNED"));

        yield return new WaitForSeconds(0.5f);
        BSM.onActionComplete();
    }

    public void DoGuard()
    {
        Debug.Log(gameObject.name + " used Guard");
        statuses.Apply(StatusId.Guard, "Guard", false, 1,
            s => "Take " + Mathf.RoundToInt(guardDamageReduction * 100f) + "% less damage until its next turn.");
        BSM.onActionComplete();
    }

    public void PerformBuff(PlayerMove move)
    {
        BeginMove(move);
        Debug.Log(gameObject.name + " used " + move.moveName);
        PlayMoveAnimation(move);

        if (move.effect == MoveEffect.Fortify)
        {
            statuses.ApplyTimed(StatusId.Fortify, "Fortify", false, move.effectValue, move.effectDuration,
                "Take " + Mathf.RoundToInt(move.effectValue * 100f) + "% less damage.");
        }
        else if (move.effect == MoveEffect.Surge)
        {
            statuses.ApplyTimed(StatusId.Surge, "Surge", false, move.effectValue, move.effectDuration,
                "Gain " + Mathf.RoundToInt(move.effectValue) + " extra energy at the start of each turn.");
        }

        StartCoroutine(FinishAfter(Mathf.Max(0.6f, move.animDuration)));
    }

    public void PerformDebuff(PlayerMove move, GameObject target)
    {
        BeginMove(move);
        StartCoroutine(DebuffRoutine(move, target));
    }

    private IEnumerator DebuffRoutine(PlayerMove move, GameObject target)
    {
        Debug.Log(gameObject.name + " used " + move.moveName);

        MoveApproach approach = target != null ? move.approach : MoveApproach.Stay;
        if (approach != MoveApproach.Stay)
            yield return StartCoroutine(MoveInto(approach, SpotInFront(target, move.approachDistance)));

        PlayMoveAnimation(move);
        yield return new WaitForSeconds(move.hitDelay);

        // the effect lands partway through the animation (the moment of the scream)
        PlayerState ps = target != null ? target.GetComponent<PlayerState>() : null;
        if (ps != null && move.effect == MoveEffect.Fear)
            ps.ApplyFear(Mathf.Max(1, move.effectDuration));

        float rest = move.animDuration - move.hitDelay;
        if (rest > 0f) yield return new WaitForSeconds(rest);

        if (approach != MoveApproach.Stay)
            yield return StartCoroutine(MoveHome(approach));

        BSM.onActionComplete();
    }

    private IEnumerator FinishAfter(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        BSM.onActionComplete();
    }

    public void DoFocus()
    {
        Debug.Log(gameObject.name + " used Focus");
        statuses.Apply(StatusId.Focus, "Focus", true, 1,
            s => "Take " + Mathf.RoundToInt(focusDamageIncrease * 100f) + "% more damage until its next turn.");
        GainEnergy(focusExtraEnergy);
        BSM.onActionComplete();
    }

    private IEnumerator TimeForAction()
    {
        if (actionStarted) yield break;
        actionStarted = true;

        // one crit roll covers every hit of the move
        AttackRoll roll = Combat.PrepareAttack(currentMove.damage, enemy.critChance, statuses);
        int hits = Mathf.Max(1, currentMove.hits);
        MoveApproach approach = currentMove.approach;

        if (approach != MoveApproach.Stay)
            yield return StartCoroutine(MoveInto(approach, SpotInFront(playerToAttack, currentMove.approachDistance)));

        PlayMoveAnimation(currentMove);

        if (enemyAudio != null && attackSound != null)
        enemyAudio.PlayOneShot(attackSound);

        float elapsed = currentMove.hitDelay;
        yield return new WaitForSeconds(currentMove.hitDelay);

        PlayerState target = playerToAttack.GetComponent<PlayerState>();
        if (target != null)
        {
            for (int h = 0; h < hits; h++)
            {
                if (!target.IsAlive) break;

                Debug.Log(gameObject.name + " used " + currentMove.moveName + " on " + playerToAttack.name);
                float dealt = target.TakeDamage(roll.damage, roll.isCrit);

                // Mortal Wounds: each hit that lands has a chance to inflict bleed
                if (dealt > 0f && target.IsAlive
                    && currentMove.effect == MoveEffect.BleedChance
                    && Random.value * 100f < currentMove.effectValue)
                    target.ApplyBleedStack();

                // Siphon: heal for the HP actually taken (Effect Value = fraction, 0 counts as 1)
                if (currentMove.effect == MoveEffect.Siphon && dealt > 0f)
                {
                    float fraction = currentMove.effectValue > 0f ? currentMove.effectValue : 1f;
                    Heal(dealt * fraction);
                }

                if (h < hits - 1)
                {
                    yield return new WaitForSeconds(currentMove.hitInterval);
                    elapsed += currentMove.hitInterval;
                }
            }
        }

        // let the animation finish before leaving
        if (currentMove.animDuration > elapsed)
            yield return new WaitForSeconds(currentMove.animDuration - elapsed);

        if (approach != MoveApproach.Stay)
            yield return StartCoroutine(MoveHome(approach));

        actionStarted = false;
        currentState = TurnState.WAITING;
        BSM.onActionComplete();
    }

    // returns true if the hit landed (false if dodged)
    public bool TakeDamage(float amount, bool wasCrit = false)
    {
        if (Combat.RollDodge(enemy.dodgeChance))
        {
            Debug.Log(enemy.name + " dodged the attack!");
            return false;
        }

        float finalDamage = amount;
        if (statuses.Has(StatusId.Guard)) { finalDamage *= (1f - guardDamageReduction); }
        if (statuses.Has(StatusId.Focus)) { finalDamage *= (1f + focusDamageIncrease); }
        if (statuses.Has(StatusId.Fortify)) { finalDamage *= (1f - statuses.Magnitude(StatusId.Fortify)); }

        enemy.currentHP -= finalDamage;

        if (finalDamage > 0f && enemyAudio != null && hurtSound != null)
        enemyAudio.PlayOneShot(hurtSound);
        
        Debug.Log(enemy.name + (wasCrit ? " took a CRITICAL hit: " : " took ") + finalDamage + " damage. HP now: " + enemy.currentHP);

        if (enemy.currentHP <= 0) Die();
        return true;
    }

    // true damage (bleed, poison, burst): no dodge, guard or fortify. Returns false if it died.
    private bool LoseHP(float amount)
    {
        enemy.currentHP -= amount;
        if (enemy.currentHP <= 0)
        {
            Die();
            return false;
        }
        return true;
    }

    private void Die()
    {
        if (currentState == TurnState.DEAD) return;

        enemy.currentHP = 0;
        currentState = TurnState.DEAD;
        Debug.Log(enemy.name + " has died.");

        BSM.OnEnemyDied(gameObject);
        ClearProtection();

        gameObject.SetActive(false);
    }

    private bool MoveTo(Vector3 target)
    {
        return target != (transform.position = Vector3.MoveTowards(transform.position, target, animSpeed));
    }

    private void PlayMoveAnimation(PlayerMove move)
    {
        if (animator == null || string.IsNullOrEmpty(move.animTrigger)) return;
        animator.ResetTrigger(move.animTrigger);
        animator.SetTrigger(move.animTrigger);
    }

    // where this enemy stands to hit a player: in front of them, at its own height
    private Vector3 SpotInFront(GameObject target, float distance)
    {
        Vector3 p = target.transform.position;
        return new Vector3(p.x + distance, startPosition.y, p.z);
    }

    private IEnumerator MoveInto(MoveApproach approach, Vector3 spot)
    {
        if (approach == MoveApproach.Slide) { while (MoveTo(spot)) { yield return null; } }
        else if (approach == MoveApproach.Teleport) { transform.position = spot; }
    }

    private IEnumerator MoveHome(MoveApproach approach)
    {
        if (approach == MoveApproach.Slide) { while (MoveTo(startPosition)) { yield return null; } }
        else if (approach == MoveApproach.Teleport) { transform.position = startPosition; }
    }
}