using UnityEngine;

[System.Serializable]
public class EnemyPrefabEntry
{
    public EnemyIdentity.EnemyRole role;
    public GameObject prefab;           // the turn-based version of this enemy
    public bool inRandomPool = true;    // can it show up as a random extra?
    public bool soloEncounter;          // boss fights: no random extras
}