using System;
using System.Collections;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

// Minerva pulls Simon back after a lost battle (GameManager.HandleBattleLoss, up to MaxMinervaSaves times):
//   battle scene: fade to black, then GameManager reloads Zone 1
//   Zone 1:       still black, Simon is put ~2.6 m from Minerva facing her with full HP,
//                 fade in, she says the rescue section (R1, or R2 on the last save) through her
//                 DialoguePlayer (E / Space), then he can move again.
// Added to the GameManager at runtime, so it and its black overlay survive the scene change.
public class MinervaRescue : MonoBehaviour
{
    private const float FadeOutTime = 0.6f;
    private const float HoldBlack = 0.5f;       // camera settles behind the black
    private const float FadeInTime = 0.6f;
    private const float SpawnDistance = 2.6f;   // outside her 1.8 m talk trigger, so E advances lines, not a new talk
    private const float MinDistance = 2.1f;

    private Image fade;
    private GameObject fadeCanvas;   // kept directly: Image.canvas is null while the overlay is switched off
    private bool dialogueDone;

    // ---- battle scene ----

    public void FadeOutThenLoad(Action load)
    {
        StopAllCoroutines();
        StartCoroutine(FadeOutRoutine(load));
    }

    private IEnumerator FadeOutRoutine(Action load)
    {
        yield return FadeTo(1f, FadeOutTime);
        load();
    }

    // ---- Zone 1 (called from GameManager.OnSceneLoaded, before any Start runs) ----

    public void Begin(Vector3 fallbackPosition, string section)
    {
        StopAllCoroutines();
        SetFade(1f);
        StartCoroutine(Run(fallbackPosition, section));
    }

    private IEnumerator Run(Vector3 fallback, string section)
    {
        // Let every Start run first: NpcPatrol puts Minerva in the hub after S3, IntroSequence hands control back.
        yield return null;
        yield return null;

        var gm = GameManager.Instance;
        var player = FindAnyObjectByType<TankController>();
        Freeze(player);

        var npc = FindAnyObjectByType<NpcInteract>();
        Vector3 spot = fallback;
        bool found = npc != null && FindSpot(npc.transform, player, out spot);
        if (!found)
        {
            spot = fallback;
            Debug.LogWarning("MinervaRescue: " + (npc == null ? "no Minerva in this scene" : "no clear spot next to Minerva") +
                             " - returning Simon to where the fight started.");
        }
        if (player != null)
        {
            Place(player, spot);
            if (found) Face(player, npc.transform.position);
            SnapCameras(spot);
        }
        if (gm != null) gm.currentHP = gm.maxHP;

        yield return new WaitForSecondsRealtime(HoldBlack);
        yield return FadeTo(0f, FadeInTime);

        var dialogue = found ? npc.Dialogue : null;
        if (dialogue == null || DialogueDatabase.GetSection(section).Count == 0)
        {
            if (found) Debug.LogWarning("MinervaRescue: no DialoguePlayer on Minerva or no lines in section '" + section + "'.");
            if (player != null) player.enabled = true;
            yield break;
        }

        if (npc.NpcAnimator != null) npc.NpcAnimator.SetBool("Talking", true);
        dialogueDone = false;
        dialogue.Finished += OnDialogueFinished;   // before Play: an empty section finishes at once
        dialogue.Play(section);
        while (!dialogueDone && dialogue != null) yield return null;
        if (dialogue != null) dialogue.Finished -= OnDialogueFinished;
        if (npc != null && npc.NpcAnimator != null) npc.NpcAnimator.SetBool("Talking", false);
        // DialoguePlayer releases Simon when the last line closes
    }

    private void OnDialogueFinished() => dialogueDone = true;

    // In front of her first, then her sides, then behind, then all the way round: on the NavMesh,
    // nothing solid between her and the spot, and not inside her talk trigger.
    private static bool FindSpot(Transform npc, TankController player, out Vector3 spot)
    {
        Vector3 fwd = npc.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();
        float[] angles = { 0f, 90f, -90f, 180f, 45f, -45f, 135f, -135f, 30f, -30f, 60f, -60f, 120f, -120f, 150f, -150f };
        foreach (float distance in new[] { SpawnDistance, 3.2f })
            foreach (float a in angles)
            {
                Vector3 want = npc.position + Quaternion.Euler(0f, a, 0f) * fwd * distance;
                if (!NavMesh.SamplePosition(want, out var hit, 0.6f, NavMesh.AllAreas)) continue;
                Vector3 p = hit.position;
                Vector3 flat = p - npc.position; flat.y = 0f;
                if (flat.magnitude < MinDistance) continue;
                if (Blocked(npc, player, npc.position + Vector3.up, p + Vector3.up)) continue;
                spot = p;
                return true;
            }
        spot = Vector3.zero;
        return false;
    }

    // A wall or door between the two points (triggers, Minerva and Simon don't count).
    private static bool Blocked(Transform npc, TankController player, Vector3 from, Vector3 to)
    {
        Vector3 dir = to - from;
        float len = dir.magnitude;
        if (len < 0.01f) return false;
        foreach (var hit in Physics.RaycastAll(from, dir / len, len, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.IsChildOf(npc)) continue;
            if (player != null && hit.collider.transform.IsChildOf(player.transform)) continue;
            return true;
        }
        return false;
    }

    private static void Freeze(TankController player)
    {
        if (player == null) return;
        player.enabled = false;
        var rb = player.GetComponent<Rigidbody>();
        if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        var anim = player.GetComponentInChildren<Animator>();
        if (anim != null) anim.SetFloat("Speed", 0f);
    }

    private static void Place(TankController player, Vector3 spot)
    {
        var cc = player.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        player.transform.position = spot;
        var rb = player.GetComponent<Rigidbody>();
        if (rb != null) { rb.position = spot; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        if (cc != null) cc.enabled = true;
        Physics.SyncTransforms();
    }

    private static void Face(TankController player, Vector3 target)
    {
        Vector3 to = target - player.transform.position; to.y = 0f;
        if (to.sqrMagnitude < 0.0001f) return;
        var facing = Quaternion.LookRotation(to);
        player.transform.rotation = facing;
        var rb = player.GetComponent<Rigidbody>();
        if (rb != null) rb.rotation = facing;   // keep physics in step so it doesn't snap back
    }

    // He jumped across the map: cut the cameras to him instead of letting them glide over.
    private static void SnapCameras(Vector3 spot)
    {
        foreach (var cam in FindObjectsByType<CinemachineCamera>())
            cam.PreviousStateIsValid = false;
        // Fixed zone cameras only when the follow cam isn't running the view
        if (!CameraZone.Suspended) CameraZone.ShowNearest(spot);
    }

    // ---- black overlay, under the GameManager so it lasts through the scene load ----

    private IEnumerator FadeTo(float target, float seconds)
    {
        EnsureOverlay();
        float from = fade.color.a;
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            SetFade(Mathf.Lerp(from, target, t / seconds));
            yield return null;
        }
        SetFade(target);
    }

    private void SetFade(float alpha)
    {
        EnsureOverlay();
        fade.color = new Color(0f, 0f, 0f, alpha);
        fadeCanvas.SetActive(alpha > 0f);   // gone when clear, so it never sits over the HUD
    }

    private void EnsureOverlay()
    {
        if (fade != null && fadeCanvas != null) return;
        if (fadeCanvas != null) Destroy(fadeCanvas);
        var canvasGO = new GameObject("RescueFade", typeof(RectTransform), typeof(Canvas));
        fadeCanvas = canvasGO;
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 999;   // over every HUD, under the game-over card (1000)
        var go = new GameObject("Black", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(canvasGO.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        fade = go.GetComponent<Image>();
        fade.raycastTarget = false;
    }
}
