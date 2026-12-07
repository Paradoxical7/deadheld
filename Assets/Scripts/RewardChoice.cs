using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

// One of the two kits in the Observation dome. Simon walks up, presses E and takes it; both kits share
// takenFlag, so taking either one makes BOTH vanish (now, and after any scene reload) - a one-time choice.
//   Medkit        -> PlayerProgress.AddItem(item, itemCount)          (Medicine x3, used in battle)
//   CritBoost     -> PlayerProgress.bonusCrit += critBonus            (permanent; PlayerState reads it every fight)
// Same E pattern as StoryPickup (trigger + floating prompt + E, only while Simon can move). With both kits in
// reach, only the one nearest Simon shows its prompt, so one E press can never take both.
// Tools > Deadheld > Build Observation Reward creates and wires these.
public class RewardChoice : MonoBehaviour
{
    public enum Reward { Medkit, CritBoost }

    [SerializeField] private Reward reward = Reward.Medkit;
    [SerializeField] private ItemData item;              // Medkit: Assets/Items/Medicine.asset
    [SerializeField] private int itemCount = 3;
    [SerializeField] private float critBonus = 15f;      // CritBoost: percentage points
    [SerializeField] private string takenFlag = "observation_reward_taken";

    [Header("UI")]
    [SerializeField] private GameObject prompt;          // this kit's own "E - ..." prompt
    [SerializeField] private float promptHeight = 0.6f;
    [SerializeField] private TMP_Text toast;             // shared confirmation line
    [SerializeField] private GameObject toastRoot;       // what to show/hide for it (its box + text); defaults to the text
    [SerializeField] private string confirmText = "MEDKIT ACQUIRED - MEDICINE x3";
    [SerializeField] private float toastTime = 3f;

    private static readonly List<RewardChoice> all = new List<RewardChoice>();
    private static float toastUntil;

    private TankController player;
    private bool playerInside;
    private bool gone;

    private void OnEnable()
    {
        all.Add(this);
        playerInside = false;
        gone = false;
        if (prompt != null) prompt.SetActive(false);
    }

    private void OnDisable()
    {
        all.Remove(this);
        if (prompt != null) prompt.SetActive(false);
    }

    // After a battle the scene reloads but the GameManager keeps its flags: already chosen, stay gone
    private void Start()
    {
        toastUntil = 0f;
        if (Taken()) Vanish();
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

    private bool Taken()
    {
        var gm = GameManager.Instance;
        return gm != null && gm.HasFlags(new[] { takenFlag });
    }

    private void Update()
    {
        // Every kit runs the shared toast, so it still clears after its own kit is gone
        var shown = toastRoot != null ? toastRoot : (toast != null ? toast.gameObject : null);
        if (shown != null) shown.SetActive(Time.time < toastUntil);

        if (!gone && Taken()) Vanish();
        if (gone) return;

        bool canTake = playerInside && player != null && player.enabled && Nearest();
        ShowPrompt(canTake);

        var kb = Keyboard.current;
        if (canTake && kb != null && kb.eKey.wasPressedThisFrame) Take();
    }

    // The kit closest to Simon among those he's in reach of
    private bool Nearest()
    {
        float mine = (player.transform.position - transform.position).sqrMagnitude;
        foreach (var k in all)
        {
            if (k == this || k.gone || !k.playerInside) continue;
            if ((player.transform.position - k.transform.position).sqrMagnitude < mine) return false;
        }
        return true;
    }

    private void Take()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        switch (reward)
        {
            case Reward.Medkit:
                if (item == null) { Debug.LogWarning("RewardChoice: no item set on " + name, this); return; }
                PlayerProgress.AddItem(item, itemCount);
                break;
            case Reward.CritBoost:
                PlayerProgress.bonusCrit += critBonus;
                break;
        }
        gm.SetFlags(new[] { takenFlag });   // the other kit sees this and vanishes too
        Debug.Log("RewardChoice: took " + reward + " - " + confirmText);

        if (toast != null)
        {
            toast.text = confirmText;
            toastUntil = Time.time + toastTime;
        }
        Vanish();
    }

    // Hide the kit but keep this script running for the toast
    private void Vanish()
    {
        gone = true;
        ShowPrompt(false);
        foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
        foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
        foreach (var l in GetComponentsInChildren<Light>()) l.enabled = false;
    }

    private void ShowPrompt(bool show)
    {
        if (prompt == null) return;
        if (show)
        {
            var cam = NpcInteract.ViewCamera();
            Vector3 screen = cam != null ? cam.WorldToScreenPoint(transform.position + Vector3.up * promptHeight) : Vector3.zero;
            show = cam != null && screen.z > 0f;
            if (show) prompt.transform.position = screen;
        }
        prompt.SetActive(show);
    }
}
