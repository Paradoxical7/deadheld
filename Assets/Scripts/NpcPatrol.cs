using UnityEngine;

// Walks the NPC back and forth between two points, pausing at each end.
// Stops and turns to the player while they're close enough to talk.
[RequireComponent(typeof(NpcInteract))]
public class NpcPatrol : MonoBehaviour
{
    [Tooltip("World positions of the two ends of the walk.")]
    [SerializeField] private Vector3 pointA = new Vector3(-14.09f, 0f, 28.5f);
    [SerializeField] private Vector3 pointB = new Vector3(-14.09f, 0f, 44.5f);
    [SerializeField] private float walkSpeed = 0.6f;
    [SerializeField] private float turnSpeed = 180f;
    [SerializeField] private float pauseAtEnds = 2f;
    // Corners she passes after S3; the last is her hub spot
    [SerializeField] private Vector3[] hubRoute;
    [SerializeField] private float travelSpeed = 1.5f;
    // The hub door she holds open on the way
    [SerializeField] private SlidingDoors hubDoor;

    private NpcInteract npc;
    private bool towardB;
    private float pauseUntil;
    // Where she stood last frame; if she moved since, she is walking.
    private Vector3 lastPosition;
    // Which corner of hubRoute she is walking into
    private int leg;

    private void Awake() { npc = GetComponent<NpcInteract>(); }

    // Play Mode Options skips the reload, so these keep their last-session values.
    private void OnEnable()
    {
        towardB=true; pauseUntil=0f;
        // Back to the first corder, not walking yet
        leg=0; npc.Travelling=false;
    }

    // A battle reloads the scene: after S3, start in the hub
    private void Start()
    {
        if(!ReadyToLeave()) return;
        leg=hubRoute.Length;
        transform.position=hubRoute[leg-1];
    }
    private void Update()
    {
        // S3 just ended: leave the patrol for the hub
        if(ReadyToLeave()) npc.Travelling=true;
        if(npc.Travelling)
        {
            WalkRoute();
            return;
        }
        if (npc.Busy)
        {
            if (npc.Player != null) TurnTowards(npc.Player.position - transform.position);
            return;
        }
        // In the hub: stay, and face the way she came in
        if(leg>0)
        {
            int from=Mathf.Max(0, leg-2);
            TurnTowards(hubRoute[from]-transform.position);
            return;
        }
        if(Time.time<pauseUntil) return;

        Vector3 target = towardB ? pointB : pointA;
        target.y = transform.position.y;
        Vector3 toTarget = target - transform.position;

        if (toTarget.magnitude < 0.05f)
        {
            towardB = !towardB;
            pauseUntil = Time.time + pauseAtEnds;
            return;
        }

        TurnTowards(toTarget);
        transform.position = Vector3.MoveTowards(transform.position, target, walkSpeed * Time.deltaTime);
    }
    // Runs after Update has moved her, so it sees this fram's final position
    private void LateUpdate()
    {
        float speed=Vector3.Distance(transform.position, lastPosition)/Time.deltaTime;
        lastPosition=transform.position;
        if(npc.NpcAnimator!=null) npc.NpcAnimator.SetBool("Walking", speed>0.1f);
        
    }

    // True once S3 is over and she hasn't reached the hub.
    // An empty route keeps her in patrol.
    private bool ReadyToLeave()
    {
        var gm=GameManager.Instance;
        return gm!=null && leg<hubRoute.Length && !npc.Talking && gm.HasFlags(new[] { "met_student" });
    }

    // One frame of the walk to the hub
    private void WalkRoute()
    {
        // Every fram, or it could shut on her
        if(hubDoor !=null) hubDoor.Open();
        // Step faster too, so her feet don't slide
        if(npc.NpcAnimator!=null)
            npc.NpcAnimator.speed=travelSpeed/walkSpeed;

        Vector3 target=hubRoute[leg];
        target.y = transform.position.y;
        TurnTowards(target-transform.position);
        transform.position=Vector3.MoveTowards(transform.position, target, travelSpeed*Time.deltaTime);

        // At this corder: aim for the next one
        if(Vector3.Distance(transform.position, target)<0.05f)
            leg++;
        // That was the last one: she can talk again
        if(leg==hubRoute.Length)
        {
            npc.Travelling=false;
            // Normal speed again for idle and walk
            if(npc.NpcAnimator!=null)
                npc.NpcAnimator.speed=1f;
        }
    }

    private void TurnTowards(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return;
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation, Quaternion.LookRotation(direction), turnSpeed * Time.deltaTime);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(pointA, pointB);
        Gizmos.DrawWireSphere(pointA, 0.3f);
        Gizmos.DrawWireSphere(pointB, 0.3f);
    }
}
