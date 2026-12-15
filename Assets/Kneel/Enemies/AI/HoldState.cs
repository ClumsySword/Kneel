using UnityEngine;
using UnityEngine.AI;

// Circling (EngagementDirector): a melee enemy that can't get a share of the fight because enough are already on Kael
// keeps a ring about holdRadius round him and walks it sideways, always facing him, the way crowds hold back in Elden
// Ring or Phantom Blade Zero. It drifts a little in and out, stops now and then to watch, and turns back when its way
// round is blocked by another enemy or the edge of the NavMesh. Too far out, it walks in to the ring; too close, it
// backs off. It steps in as soon as a share frees up, and at once (ForceTurn) when Kael walks right up to it, hits it,
// or drinks a potion near it. If Kael leaves its aggression range it goes back to the type's idle.
//
// The animator bool is the type's Circle (a 2D tree of directional walks fed CircleX / CircleZ, the agent's local
// velocity in m/s; EnemyRig.CircleTree). A controller without one falls back to its Move tree, facing where it walks.
public class HoldState : EnemyState
{
    private static readonly int CircleXId = Animator.StringToHash("CircleX");
    private static readonly int CircleZId = Animator.StringToHash("CircleZ");

    // How close Kael has to come before a circler stops circling.
    private const float CorneredMargin = 0.4f;

    // Drinking within this distance draws it in.
    private const float PotionPunishRange = 7f;

    // Another enemy within this bearing ahead, at about the same distance from Kael, turns it round.
    private const float CrowdAngle = 32f;

    // How far ahead along the ring it aims each step (m).
    private const float Lookahead = 1.4f;

    // Beyond the ring by this much it walks in at its chase speed, facing its path.
    private const float FarMargin = 4f;

    private readonly bool strafes;
    private float direction = 1f;
    private float nextTurnAround;
    private float pauseUntil;
    private float nextPause;
    private float driftPhase;
    private float lastTurnAround;

    public HoldState(Enemy enemyBase, EnemyStateMachine stateMachine, string animBoolName, bool strafes)
        : base(enemyBase, stateMachine, animBoolName)
    {
        this.strafes = strafes;
    }

    public override void Enter()
    {
        base.Enter();
        enemyBase.agent.updateRotation = false;
        enemyBase.agent.isStopped = false;
        direction = QuieterSide();
        nextTurnAround = Time.time + Random.Range(2.5f, 5f);
        nextPause = Time.time + Random.Range(1.5f, 4f);
        pauseUntil = 0f;
        lastTurnAround = -10f;
        driftPhase = Random.Range(0f, Mathf.PI * 2f);
    }

    public override void Update()
    {
        base.Update();

        if (enemyBase.PlayerInAgressionRange() == false)
        {
            EngagementDirector.Release(enemyBase);
            enemyBase.agent.isStopped = true;
            stateMachine.ChangeState(enemyBase.RestState);
            return;
        }

        Vector3 player = enemyBase.player.position;
        Vector3 away = enemyBase.transform.position - player;
        away.y = 0f;
        float distance = away.magnitude;

        if (distance < enemyBase.attackRange + CorneredMargin || PlayerDrinkingNear(distance))
        {
            EngagementDirector.ForceTurn(enemyBase);
        }

        if (EngagementDirector.Request(enemyBase))
        {
            stateMachine.ChangeState(enemyBase.EngageState);
            return;
        }

        if (away.sqrMagnitude < 0.01f)
        {
            away = -enemyBase.player.forward;
        }

        float radius = enemyBase.holdRadius + 0.6f * Mathf.Sin(Time.time * 0.7f + driftPhase);
        bool far = distance > radius + FarMargin;
        Vector3 goal;
        if (far)
        {
            // Walk in to the ring first.
            goal = player + away.normalized * radius;
            enemyBase.agent.speed = enemyBase.chaseSpeed;
        }
        else
        {
            UpdateDirection(away, distance);
            enemyBase.agent.speed = enemyBase.circleSpeed;
            bool paused = Time.time < pauseUntil;
            if (paused == false && Time.time >= nextPause)
            {
                pauseUntil = Time.time + Random.Range(0.6f, 1.4f);
                nextPause = pauseUntil + Random.Range(2.5f, 5f);
                paused = true;
            }

            // Round the ring from where it is, at the drifting radius.
            float step = paused ? 0f : direction * Lookahead / Mathf.Max(radius, 1f) * Mathf.Rad2Deg;
            Vector3 along = Quaternion.Euler(0f, step, 0f) * away.normalized;
            goal = player + along * radius;
            if (paused && Mathf.Abs(distance - radius) < 0.5f)
            {
                goal = enemyBase.transform.position;
            }
        }

        var filter = new NavMeshQueryFilter { agentTypeID = enemyBase.agent.agentTypeID, areaMask = enemyBase.agent.areaMask };
        if (enemyBase.agent.isOnNavMesh && NavMesh.SamplePosition(goal, out NavMeshHit hit, 1.5f, filter))
        {
            enemyBase.agent.isStopped = false;
            enemyBase.agent.destination = hit.position;
        }
        else
        {
            // Off the NavMesh that way: go round the other way.
            enemyBase.agent.isStopped = true;
            TurnAround();
        }

        if (strafes == false || far)
        {
            Vector3 heading = enemyBase.agent.velocity.sqrMagnitude > 0.04f ? enemyBase.transform.position + enemyBase.agent.velocity : player;
            enemyBase.transform.rotation = enemyBase.FaceTarget(strafes ? GetNextPathPoint() : heading);
        }
        else
        {
            enemyBase.transform.rotation = enemyBase.FaceTarget(player);
        }

        if (strafes)
        {
            Vector3 local = enemyBase.transform.InverseTransformDirection(enemyBase.agent.velocity);
            enemyBase.anim.SetFloat(CircleXId, local.x, 0.15f, Time.deltaTime);
            enemyBase.anim.SetFloat(CircleZId, local.z, 0.15f, Time.deltaTime);
        }
    }

    public override void Exit()
    {
        base.Exit();
        enemyBase.agent.updateRotation = true;
        enemyBase.agent.speed = enemyBase.chaseSpeed;
        if (strafes)
        {
            enemyBase.anim.SetFloat(CircleXId, 0f);
            enemyBase.anim.SetFloat(CircleZId, 0f);
        }
    }

    // Turns round now and then, and when another enemy is in the way ahead on the ring.
    private void UpdateDirection(Vector3 away, float distance)
    {
        if (Time.time >= nextTurnAround)
        {
            TurnAround();
            return;
        }

        float bearing = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
        foreach (Enemy other in CombatPresence.Enemies)
        {
            if (other == null || other == enemyBase || CombatPresence.IsHunting(other) == false)
            {
                continue;
            }

            Vector3 theirs = other.transform.position - enemyBase.player.position;
            theirs.y = 0f;
            if (Mathf.Abs(theirs.magnitude - distance) > 2.5f)
            {
                continue;
            }

            // Ahead of it, going this way round (clockwise is a positive angle seen from above).
            float delta = Mathf.DeltaAngle(bearing, Mathf.Atan2(theirs.x, theirs.z) * Mathf.Rad2Deg);
            if (delta * direction > 0f && Mathf.Abs(delta) < CrowdAngle)
            {
                TurnAround();
                return;
            }
        }
    }

    private void TurnAround()
    {
        // Not more than once a second, or two crowding each other would twitch.
        if (Time.time - lastTurnAround < 1f)
        {
            return;
        }

        lastTurnAround = Time.time;
        direction = -direction;
        nextTurnAround = Time.time + Random.Range(2.5f, 5f);
    }

    // The way round with fewer enemies close to its bearing.
    private float QuieterSide()
    {
        Vector3 player = enemyBase.player.position;
        Vector3 away = enemyBase.transform.position - player;
        float bearing = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
        float weight = 0f;
        foreach (Enemy other in CombatPresence.Enemies)
        {
            if (other == null || other == enemyBase || CombatPresence.IsHunting(other) == false)
            {
                continue;
            }

            Vector3 theirs = other.transform.position - player;
            float delta = Mathf.DeltaAngle(bearing, Mathf.Atan2(theirs.x, theirs.z) * Mathf.Rad2Deg);
            if (Mathf.Abs(delta) < 90f)
            {
                weight += Mathf.Sign(delta) * (90f - Mathf.Abs(delta));
            }
        }

        if (Mathf.Abs(weight) < 1f)
        {
            return Random.value < 0.5f ? -1f : 1f;
        }

        return weight > 0f ? -1f : 1f;
    }

    private bool PlayerDrinkingNear(float distance)
    {
        if (distance > PotionPunishRange)
        {
            return false;
        }

        PlayerCombat combat = enemyBase.player.GetComponent<PlayerCombat>();
        return combat != null && combat.State == PlayerCombat.CombatState.Drinking;
    }
}
