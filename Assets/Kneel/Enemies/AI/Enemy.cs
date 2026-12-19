using System;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(Health))]
public class Enemy : MonoBehaviour, IBlindable, IForceStaggerable
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int SpeedId = Animator.StringToHash("Speed");

    [Header("Attack Data")]
    public float aggressionRange;
    public float attackRange;
    public float attackMoveSpeed;

    // Damage dealt when the attack animation's AttackHit event fires.
    public float attackDamage = 15f;

    // The hit is a sphere this far in front of the enemy at chest height.
    public float attackReach = 1.1f;
    public float attackRadius = 0.8f;

    // Poise knocked off the player by the attack (see Poise).
    public float attackPoiseDamage = 30f;

    // How much heavier than a normal blow its attacks land (see DamageInfo.impact).
    public float attackImpact;

    // An attack only starts once the player is within this many degrees of straight ahead.
    public float attackFacingAngle = 15f;

    [SerializeField]
    private LayerMask playerMask;

    [Header("Poise Data")]
    public Poise poise = new Poise(30f, 2f, 20f);

    // Hits landed during an attack's wind-up deal this much more poise damage (a counter-hit).
    public float windupPoiseMultiplier = 2f;

    [Header("Idle Data")]
    public float idleTime;

    [Header("Move Data")]
    public float moveSpeed;
    public float chaseSpeed;
    public float turnSpeed;

    [Header("Engagement")]
    // Share of EngagementDirector's budget this enemy takes while it fights Kael (a Footman 1, the Brute and the Fool
    // 2). Without one a melee enemy circles in HoldState.
    public float engageWeight = 1f;

    // Archers: shares come from the ranged budget, and they never circle.
    public bool rangedEngagement = false;

    // How far from Kael it circles while it waits for a share of the fight.
    public float holdRadius = 4.5f;

    // How fast it walks round the ring (m/s).
    public float circleSpeed = 1.1f;

    public HoldState holdState { get; private set; }

    // The type's chase (where a turn starts) and idle (where it goes when Kael leaves). HoldState uses them.
    public virtual EnemyState EngageState => null;
    public virtual EnemyState RestState => null;

    [SerializeField]
    private Transform[] patrolPoints;
    private int currentPatrolIndex;

    // Raised once when an enemy's health runs out, whatever killed it (the player's Ash meter listens).
    public static event Action<Enemy> Killed;

    // Turning speed while blinded, as a share of turnSpeed.
    private const float BlindTurnMultiplier = 0.25f;

    private float blindUntil = -999f;
    private bool killed;

    public Transform player { get; private set; }
    public Animator anim { get; private set; }
    public NavMeshAgent agent { get; private set; }
    public EnemyStateMachine stateMachine { get; private set; }
    public Health health { get; private set; }

    // Held by the F1 overlay's spawner: the state machine doesn't run and hits are ignored, so a placed encounter waits
    // in its first state until it's released. Each type's Update and TakeHit check it.
    public bool Frozen { get; set; }

    // 0..1 red telegraph shown while winding up an attack; set by the attack state.
    public float telegraph { get; set; }

    private readonly Collider[] overlapBuffer = new Collider[8];
    private Renderer[] renderers;
    private MaterialPropertyBlock propertyBlock;
    private Color[] baseColors;
    private float flash;

    protected virtual void Awake()
    {
        stateMachine = new EnemyStateMachine();
        agent = GetComponent<NavMeshAgent>();
        anim = GetComponent<Animator>();
        bool strafes = HasParameter(anim, "Circle");
        holdState = new HoldState(this, stateMachine, strafes ? "Circle" : "Move", strafes);
        health = GetComponent<Health>();
        health.OnDepleted += OnHealthDepleted;
        health.OnDamaged += _ => Kneel.Audio.EnemyAudio.Hurt(this);
        // Struck while waiting its turn: it fights back now.
        health.OnDamaged += _ =>
        {
            if (stateMachine.currentState == holdState)
                EngagementDirector.ForceTurn(this);
        };
        lastStepPosition = transform.position;
        poise.Reset();

        GameObject playerObject = GameObject.Find("Player");
        if (playerObject == null)
        {
            // The level's player may be renamed; the combat component is the reliable marker.
            var playerCombat = FindAnyObjectByType<PlayerCombat>();
            playerObject = playerCombat != null ? playerCombat.gameObject : null;
        }
        player = playerObject != null ? playerObject.transform : transform;

        renderers = GetComponentsInChildren<Renderer>();
        propertyBlock = new MaterialPropertyBlock();
        baseColors = new Color[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            Material material = renderers[i].sharedMaterial;
            baseColors[i] = material != null && material.HasProperty(BaseColorId) ? material.GetColor(BaseColorId) : Color.white;
        }
    }

    protected virtual void Start()
    {
        InitializePatrolPoints();
    }

    protected virtual void OnEnable() => CombatPresence.Register(this);

    protected virtual void OnDisable()
    {
        CombatPresence.Unregister(this);
        EngagementDirector.Release(this);
    }

    // Asks for a turn to fight. Ranged enemies ask for one before each shot, from their own budget.
    public bool MayEngage() => EngagementDirector.Request(this);

    protected virtual void Update()
    {
        poise.Tick(Time.deltaTime);
        UpdateTint();

        // Footsteps by distance walked (on the ground only: a body knocked back or falling doesn't step).
        Vector3 moved = transform.position - lastStepPosition;
        lastStepPosition = transform.position;
        moved.y = 0f;
        if (agent != null && agent.enabled && moved.sqrMagnitude < 1f)
        {
            Kneel.Audio.EnemyAudio.Step(this, ref stepTravelled, moved.magnitude);
        }
    }

    private Vector3 lastStepPosition;
    private float stepTravelled;

    private void OnDrawGizmos()
    {
        Gizmos.DrawWireSphere(transform.position, aggressionRange);
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, attackRange);
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(AttackCenter(), attackRadius);
    }

    public void AnimationTrigger() => stateMachine.currentState.AnimationTrigger();

    // Animation event on the attack clip at the moment the weapon connects.
    public virtual void AttackHit() => TryAttackHit();

    public bool TryAttackHit() => TryAttackHit(attackReach);

    public bool TryAttackHit(float reach) => TryAttackHit(reach, attackRadius, attackDamage, attackPoiseDamage);

    // One overlap check `reach` in front of the enemy. Returns true if it hit the player.
    public bool TryAttackHit(float reach, float radius, float damage, float poiseDamage)
    {
        Kneel.Audio.EnemyAudio.Swing(this);
        Vector3 center = AttackCenter(reach);
        int count = Physics.OverlapSphereNonAlloc(center, radius, overlapBuffer, playerMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            IDamageable target = overlapBuffer[i].GetComponentInParent<IDamageable>();
            if (target == null || (UnityEngine.Object)target == this)
                continue;

            target.TakeHit(new DamageInfo
            {
                amount = damage,
                poiseDamage = poiseDamage,
                point = overlapBuffer[i].ClosestPoint(center),
                direction = transform.forward,
                source = gameObject,
                isCritical = false,
                impact = attackImpact,
            });
            return true;
        }

        return false;
    }

    // Blinded by Ash: it can't start an attack (each type's chase state checks this) and turns slowly.
    public bool IsBlind => Time.time < blindUntil;

    public bool CanStartAttack => IsBlind == false;

    public void Blind(float seconds) => blindUntil = Mathf.Max(blindUntil, Time.time + seconds);

    // Ashfall's stagger. Each type sends itself to its own stagger state; one that can't be staggered leaves this empty.
    public virtual void ForceStagger() { }

    private void OnHealthDepleted()
    {
        if (killed)
            return;

        killed = true;
        Killed?.Invoke(this);
    }

    // Through a level transition Kael can't be targeted: whoever was chasing him stands down.
    public virtual bool PlayerInAgressionRange() =>
        Kneel.Core.LevelTransition.Active == false && Vector3.Distance(transform.position, player.position) < aggressionRange;

    public bool PlayerInAttackRange() =>
        Kneel.Core.LevelTransition.Active == false && Vector3.Distance(transform.position, player.position) < attackRange;

    public Vector3 GetPatrolDestination()
    {
        if (patrolPoints == null || patrolPoints.Length == 0)
            return transform.position;

        currentPatrolIndex++;

        if (currentPatrolIndex >= patrolPoints.Length)
            currentPatrolIndex = 0;

        return patrolPoints[currentPatrolIndex].transform.position;
    }

    // A spawned enemy drops the prefab's own patrol ring and stands where it was put until it sees the player.
    public void ClearPatrol()
    {
        if (patrolPoints != null)
        {
            foreach (Transform t in patrolPoints)
            {
                if (t != null)
                    Destroy(t.gameObject);
            }
        }

        patrolPoints = Array.Empty<Transform>();
    }

    private void InitializePatrolPoints()
    {
        if (patrolPoints == null)
            return;

        foreach (Transform t in patrolPoints)
            t.parent = null;
    }

    public Quaternion FaceTarget(Vector3 target)
    {
        Vector3 toTarget = target - transform.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 0.0001f)
            return transform.rotation;

        Quaternion targetRotation = Quaternion.LookRotation(toTarget);

        Vector3 currentEulerAngles = transform.rotation.eulerAngles;

        float yRotation = Mathf.LerpAngle(
            currentEulerAngles.y,
            targetRotation.eulerAngles.y,
            turnSpeed * (IsBlind ? BlindTurnMultiplier : 1f) * Time.deltaTime
        );

        return Quaternion.Euler(currentEulerAngles.x, yRotation, currentEulerAngles.z);
    }

    private static bool HasParameter(Animator animator, string name)
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return false;
        foreach (AnimatorControllerParameter parameter in animator.parameters)
        {
            if (parameter.name == name)
                return true;
        }

        return false;
    }

    public bool IsFacing(Vector3 target)
    {
        Vector3 toTarget = target - transform.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 0.0001f)
            return true;

        return Vector3.Angle(transform.forward, toTarget) <= attackFacingAngle;
    }

    // White flash on being hit.
    public void Flash() => flash = 1f;

    // Feeds a controller's speed blend tree with how fast the agent really moves (m/s), so the feet match it.
    protected void UpdateSpeedParameter()
    {
        anim.SetFloat(SpeedId, agent.enabled ? agent.velocity.magnitude : 0f);
    }

    // Takes the whole body out of the world, weapons included, or puts it back.
    protected void SetPresent(bool present)
    {
        foreach (Renderer bodyRenderer in renderers)
            bodyRenderer.enabled = present;

        foreach (Collider bodyCollider in GetComponents<Collider>())
            bodyCollider.enabled = present;

        agent.enabled = present;
    }

    private Vector3 AttackCenter() => AttackCenter(attackReach);

    private Vector3 AttackCenter(float reach) =>
        transform.position + transform.forward * reach + Vector3.up * 0.9f;

    private void UpdateTint()
    {
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 8f);

        for (int i = 0; i < renderers.Length; i++)
        {
            Color color = Color.Lerp(baseColors[i], new Color(0.85f, 0.1f, 0.05f), telegraph * 0.8f);
            // Base colour multiplies the texture, so the flash has to go past white to brighten it.
            color = Color.Lerp(color, new Color(2.5f, 2.5f, 2.5f), flash);

            renderers[i].GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(BaseColorId, color);
            renderers[i].SetPropertyBlock(propertyBlock);
        }
    }
}
