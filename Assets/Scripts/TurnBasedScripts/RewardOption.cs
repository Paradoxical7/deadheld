using Unity.VisualScripting;
using UnityEngine;

public enum RewardType { Antidote, CritChance, DodgeChance, ExtraEnergyChance, DamageBoost, HealthBoost, MaxEnergy, Item, Weapon }
public enum RewardRarity { Common, Uncommon, Rare }

[System.Serializable]
public class RewardOption
{
    public string title;
    [TextArea] public string description;
    public Sprite icon;
    public RewardType type;
    public RewardRarity rarity;
    public float weight = 10f;  // higher = shows up more often
    public float amount; // percent / HP / seconds / energy / item count
    public ItemData item; // Item rewards
    public WeaponData weapon; // Weapon rewards

    // the card art: its own icon first, otherwise the item's or weapon's icon
    public Sprite GetIcon()
    {
        if (icon != null) return icon;
        if (item != null && item.icon != null) return item.icon;
        if (weapon != null && weapon.icon != null) return weapon.icon;
        return null;
    }
}