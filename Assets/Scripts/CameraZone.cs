using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Collider))]
public class CameraZone : MonoBehaviour
{
    // Every camera a zone knows about registers here, so a prefab needs no scene wiring.
    private static readonly HashSet<Camera> registered = new HashSet<Camera>();

    [SerializeField] private Camera zoneCamera;
    [SerializeField] private Camera fallbackCamera;
    [SerializeField] private Camera[] allCameras;
    [Tooltip("Turn this zone's camera and AudioListener off at startup. Use on CameraRig pieces; leave off for the scene's starting camera.")]
    [SerializeField] private bool startDisabled;

    // IntroSequence sets this when the Cinemachine follow cam owns the view, so walking through zones no longer cuts to fixed cameras.
    public static bool Suspended;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRegistry() { registered.Clear(); Suspended = false; }

    // Turns every fixed zone camera off and stops zones switching. Only 'keep' (the Main Camera) stays on.
    public static void SuspendAll(Camera keep)
    {
        Suspended = true;
        registered.RemoveWhere(c => c == null);
        foreach(var c in registered) if(c != keep) SetActive(c, false);
        // stray rig cameras nothing registered, same rule as Show
        foreach(var c in Camera.allCameras) if(c != keep && c.depth >= 0f) SetActive(c, false);
        if(keep != null) SetActive(keep, true);
    }

    private void Awake()
    {
        Register(zoneCamera);
        Register(fallbackCamera);
        if(allCameras != null)
            foreach(var c in allCameras) Register(c);

        if(startDisabled && zoneCamera != null) SetActive(zoneCamera, false);
    }

    private void OnTriggerEnter(Collider other)
    {
        if(!Suspended && other.CompareTag("Player")) Show(zoneCamera);
    }

    private static void Register(Camera cam)
    {
        if(cam != null) registered.Add(cam);
    }

    private static void Show(Camera cam)
    {
        registered.RemoveWhere(c => c == null);
        foreach(var c in registered) SetActive(c, c == cam);
        // also switch off any other zone camera still on (stray rig cameras nothing registered); Main Camera is depth -1, so it stays
        foreach(var c in Camera.allCameras) if(c != cam && c.depth >= 0f) SetActive(c, false);
        // keep exactly one audio listener: the Main Camera's goes quiet once a zone camera is showing
        if(Camera.main != null && Camera.main != cam) { var l = Camera.main.GetComponent<AudioListener>(); if(l != null) l.enabled = false; }
    }

    private static void SetActive(Camera cam, bool on)
    {
        cam.enabled = on;
        var listener = cam.GetComponent<AudioListener>();
        if(listener != null) listener.enabled = on;
    }

}
