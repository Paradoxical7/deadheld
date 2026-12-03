using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

// First-person mouse look for the intro. Lives on the intro CinemachineCamera, parented to the player at head height:
// mouse X turns the player, mouse Y tilts this camera. It only rotates; it never moves the player.
// Cinemachine decides which camera is on screen (by priority), so this script no longer switches cameras itself.
// Ported from the nahin-first-person-cam branch.
public class FirstPersonLook : MonoBehaviour
{
    [SerializeField] private float mouseSensitivity = 0.1f;   // degrees per pixel of mouse movement
    [SerializeField] private float minPitch = -80f;
    [SerializeField] private float maxPitch = 80f;
    [Tooltip("Seconds to ignore the mouse after turning on. Locking the cursor reports one big jump that would snap the view.")]
    [SerializeField] private float settleTime = 0.15f;

    // Where the view starts when this turns on (degrees, + looks down). IntroSequence sets it to its framed shot.
    public float StartPitch { get; set; }

    private TankController player;
    private float pitch;
    private float settleUntil;
    private readonly List<(Renderer renderer, ShadowCastingMode mode)> hiddenBody = new List<(Renderer, ShadowCastingMode)>();

    private void Awake()
    {
        player = GetComponentInParent<TankController>();
    }

    private void OnEnable()
    {
        pitch = Mathf.Clamp(StartPitch, minPitch, maxPitch);
        transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        HideBody();
        LockCursor();
        settleUntil = Time.time + settleTime;
    }

    private void OnDisable()
    {
        // put the body back and give the mouse back
        foreach (var (r, mode) in hiddenBody) if (r != null) r.shadowCastingMode = mode;
        hiddenBody.Clear();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Update()
    {
        // Escape in the editor drops the lock; a click takes it back. Not while the game is paused (inventory).
        if (Cursor.lockState != CursorLockMode.Locked)
        {
            if (CanLook() && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                LockCursor();
                settleUntil = Time.time + settleTime;   // re-locking jumps too
            }
            return;
        }
        if (!CanLook()) return;

        var mouse = Mouse.current;
        if (mouse == null) return;
        if (Time.time < settleUntil) return;   // swallow the cursor-lock jump

        Vector2 delta = mouse.delta.ReadValue() * mouseSensitivity;
        pitch = Mathf.Clamp(pitch - delta.y, minPitch, maxPitch);
        transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        // Turning the body (not just the camera) means the follow cam starts behind wherever you were looking.
        if (player != null) player.transform.Rotate(0f, delta.x, 0f, Space.World);
    }

    // Looking works while TankController is off: the intro freezes movement but still lets you look around.
    private bool CanLook() => Time.timeScale > 0f;

    private static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    // The head camera sits inside the character model; keep its shadow but don't draw it. Leaves the held lighter visible.
    private void HideBody()
    {
        if (player == null || hiddenBody.Count > 0) return;
        foreach (var r in player.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            hiddenBody.Add((r, r.shadowCastingMode));
            r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        }
    }
}
