using UnityEngine;
using Color = UnityEngine.Color;

public class EnemyIdentity : MonoBehaviour
{
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    public enum EnemyRole
    {
        Guard,
        Medic,
        Engineer
    }

    public enum EnemyStage
    {
        Stage1,
        Stage2,
        Stage3
    }

    [Header("Enemy Identity")]
    public EnemyRole role = EnemyRole.Guard;
    public EnemyStage stage = EnemyStage.Stage1;

    [Header("Model")]
    [Tooltip("Extra turn in degrees, if a model faces the wrong way")]
    public float modelYaw = 0f;
    [HideInInspector] public GameObject modelInstance;   // the role/stage model spawned under this enemy (null = capsule)

    private Renderer _renderer;

    void Awake()
    {
        // swap the placeholder capsule for the model that matches role + stage (no catalog or model = keep the capsule)
        modelInstance = EnemyModelSwap.Apply(this);
    }

    void Start()
    {
        _renderer = GetComponent<Renderer>();
        if (modelInstance == null) SetColor();   // capsule enemies keep their placeholder tint
    }

    // Update is called once per frame
    void Update()
    {
        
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
            default:
                baseColor = Color.white;
                break;
        }

        if (stage == EnemyStage.Stage2)
        {
            baseColor = baseColor * 0.7f;
        }
        else if (stage == EnemyStage.Stage3)
        {
            baseColor = baseColor * 0.4f;
        }

        // the real models keep their renderers on child objects, so there is nothing to tint on the root
        if (_renderer != null) _renderer.material.color = baseColor;
    }
}
