using UnityEngine;
using Color = UnityEngine.Color;

public class EnemyIdentity : MonoBehaviour
{
    public enum EnemyRole
    {
        Guard,
        Medic,
        Engineer,
        Boss
    }

    [Header("Enemy Identity")]
    public EnemyRole role = EnemyRole.Guard;

    [Tooltip("Tint the renderer on this object by role. Turn off for models with their own art.")]
    public bool applyColor = true;

    private Renderer _renderer;

    void Start()
    {
        _renderer = GetComponent<Renderer>();
        if (applyColor && _renderer != null) SetColor();
    }

    void SetColor()
    {
        Color baseColor;
        switch (role)
        {
            case EnemyRole.Guard:
                baseColor = Color.cyan;
                break;
            case EnemyRole.Medic:
                baseColor = Color.green;
                break;
            case EnemyRole.Engineer:
                baseColor = Color.red;
                break;
            case EnemyRole.Boss:
                baseColor = new Color(0.55f, 0.1f, 0.7f);
                break;
            default:
                baseColor = Color.white;
                break;
        }

        _renderer.material.color = baseColor;
    }
}