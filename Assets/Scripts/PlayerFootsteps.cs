using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class PlayerFootsteps : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private AudioSource audioSource;

    [Header("Footstep Sounds")]
    [SerializeField] private AudioClip[] walkingSounds;
    [SerializeField] private AudioClip[] sprintingSounds;

    [Header("Footstep Intervals")]
    [SerializeField] private float walkInterval = 0.5f;
    [SerializeField] private float sprintInterval = 0.3f;
    [SerializeField] private float crouchInterval = 0.8f;

    [Header("Footstep Volume")]
    [SerializeField] private float walkVolume = 0.4f;
    [SerializeField] private float sprintVolume = 0.7f;
    [SerializeField] private float crouchVolume = 0.15f;

    private Rigidbody rb;
    private TankController controller;
    private float stepTimer;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        controller = GetComponent<TankController>();
    }

    private void Update()
    {
        Vector3 velocity = rb.linearVelocity;
        velocity.y = 0f;

        // Do not play footsteps when standing still
        if (velocity.magnitude < 0.1f)
        {
            stepTimer = 0f;
            return;
        }

        float interval = walkInterval;
        float volume = walkVolume;
        AudioClip[] sounds = walkingSounds;

        if (controller.IsCrouching)
        {
            interval = crouchInterval;
            volume = crouchVolume;
        }
        else if (controller.IsSprinting)
        {
            interval = sprintInterval;
            volume = sprintVolume;
            sounds = sprintingSounds;
        }

        stepTimer -= Time.deltaTime;

        if (stepTimer <= 0f)
        {
            PlayFootstep(sounds, volume);
            stepTimer = interval;
        }
    }

    private void PlayFootstep(AudioClip[] sounds, float volume)
    {
        if (audioSource == null || sounds == null || sounds.Length == 0)
            return;

        int index = Random.Range(0, sounds.Length);

        audioSource.pitch = Random.Range(0.95f, 1.05f);
        audioSource.PlayOneShot(sounds[index], volume);
    }
}
