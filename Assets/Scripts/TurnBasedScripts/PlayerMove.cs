using UnityEngine;

public enum MoveKind { Attack, Heal, Buff, Summon, Protect, Debuff }
public enum MoveTarget { SingleEnemy, AllEnemies, Self }
public enum MoveEffect { None, Aim, Chamber, Fortify, CoatToggle, Fear, Surge, BleedChance, Siphon }
public enum MoveApproach { Slide, Teleport, Stay }

[System.Serializable]
public class PlayerMove
{
    public string moveName;
    public float energyCost;
    public float damage; // flat damage (replaced dmgMultiplier)
    public int cooldown; // cooldown as in turns
    public MoveKind kind = MoveKind.Attack; // Attack by default
    public MoveTarget target = MoveTarget.SingleEnemy;
    public MoveEffect effect = MoveEffect.None;
    public float healAmount; // only used when kind == Heal
    public GameObject summonPrefab; // only used by Summon moves
    public float effectValue;   // Fortify: 0.2 = take 20% less damage
    public int effectDuration;  // Fortify: how many of the owner's turns it lasts
    [TextArea] public string description; // shown in the inventory
    public int hits = 1; // flurry = 3

    [Header("Animation")]
    public MoveApproach approach = MoveApproach.Slide; // how the attacker reaches the target
    public float approachDistance = 1.5f;              // how far in front of the target it stands
    public string animTrigger;                         // Animator trigger to fire (empty = none)
    public float hitDelay = 0.5f;                      // seconds from the animation start until the first hit lands
    public float hitInterval = 0.25f;                  // seconds between hits of a multi-hit move
    public float animDuration = 0f;                    // total animation length (0 = no extra waiting)
}
