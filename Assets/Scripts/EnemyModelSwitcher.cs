using UnityEngine;
using UnityEngine.AI;

public class EnemyModelSwitcher : MonoBehaviour
{
    [Header("Models (children of this prefab)")]
    public GameObject guardModel;
    public GameObject medicModel;
    public GameObject engineerModel;

    [Header("Animation")]
    public string walkingBool = "IsWalking";   
    public float walkSpeedThreshold = 0.1f;    

    private NavMeshAgent agent;
    private Animator animator;
    private int walkingHash;
    private bool hasWalkingParam;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();

        EnemyIdentity identity = GetComponent<EnemyIdentity>();
        if (identity == null) identity = GetComponentInChildren<EnemyIdentity>();
        EnemyIdentity.EnemyRole role = identity != null ? identity.role : EnemyIdentity.EnemyRole.Guard;
        if (identity == null)
            Debug.LogWarning(name + ": no EnemyIdentity found, defaulting to the Guard model.");

        GameObject chosen = ModelFor(role);
        if (chosen == null)
            Debug.LogWarning(name + ": no model assigned for role " + role + ", so no model will show.");

        SetActiveIfExists(guardModel, false);
        SetActiveIfExists(medicModel, false);
        SetActiveIfExists(engineerModel, false);
        if (chosen != null) chosen.SetActive(true);

        animator = chosen != null ? chosen.GetComponentInChildren<Animator>() : null;
        walkingHash = Animator.StringToHash(walkingBool);

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            foreach (AnimatorControllerParameter p in animator.parameters)
                if (p.nameHash == walkingHash && p.type == AnimatorControllerParameterType.Bool)
                    hasWalkingParam = true;

            if (!hasWalkingParam)
                Debug.LogWarning(name + ": the Animator has no Bool parameter called '" + walkingBool + "'.");
        }
        else if (chosen != null)
        {
            Debug.LogWarning(name + ": the " + role + " model has no Animator with a controller assigned.");
        }
    }

    void Update()
    {
        if (!hasWalkingParam) return;

        bool walking = false;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
            walking = !agent.isStopped
                      && agent.velocity.sqrMagnitude > walkSpeedThreshold * walkSpeedThreshold;

        animator.SetBool(walkingHash, walking);
    }

    GameObject ModelFor(EnemyIdentity.EnemyRole role)
    {
        switch (role)
        {
            case EnemyIdentity.EnemyRole.Guard: return guardModel;
            case EnemyIdentity.EnemyRole.Medic: return medicModel;
            case EnemyIdentity.EnemyRole.Engineer: return engineerModel;
            default: return null;
        }
    }

    void SetActiveIfExists(GameObject go, bool active)
    {
        if (go != null) go.SetActive(active);
    }
}