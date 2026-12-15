using UnityEngine;
using UnityEngine.AI;

// Waiting for a turn (EngagementDirector): a melee enemy that hasn't got one keeps a ring holdRadius round Kael,
// spread from the others waiting, and stands facing him on it. Too far out or too close in, it walks to its place
// (facing where it walks, on its own Move tree, so the feet don't slide), then turns to watch him again. It comes in
// as soon as it's given a turn, and jumps the queue (ForceTurn) when Kael walks right up to it, hits it, or drinks a
// potion near it. If Kael leaves its aggression range it goes back to the type's idle.
//
// Shared by every melee type: the animator bool is the type's Move (all four controllers have a Speed tree there).
public class HoldState : EnemyState
{
    // How close Kael has to come before a waiter stops waiting.
    private const float CorneredMargin = 0.4f;

    // Bearings closer than this to another waiter's push apart.
    private const float SpreadAngle = 40f;

    // Drinking within this distance draws it in.
    private const float PotionPunishRange = 7f;

    private Vector3 holdPoint;
    private bool hasPoint;
    private float nextReplan;

    public HoldState(Enemy enemyBase, EnemyStateMachine stateMachine, string animBoolName)
        : base(enemyBase, stateMachine, animBoolName)
    {
    }

    public override void Enter()
    {
        base.Enter();
        enemyBase.agent.speed = enemyBase.moveSpeed > 0f ? enemyBase.moveSpeed : 1.2f;
        enemyBase.agent.isStopped = true;
        hasPoint = false;
        nextReplan = 0f;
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

        Vector3 toPlayer = enemyBase.player.position - enemyBase.transform.position;
        toPlayer.y = 0f;
        float distance = toPlayer.magnitude;

        if (distance < enemyBase.attackRange + CorneredMargin || PlayerDrinkingNear(distance))
        {
            EngagementDirector.ForceTurn(enemyBase);
        }

        if (EngagementDirector.Request(enemyBase))
        {
            stateMachine.ChangeState(enemyBase.EngageState);
            return;
        }

        if (Time.time >= nextReplan)
        {
            nextReplan = Time.time + 0.4f;
            hasPoint = PlanHoldPoint(out holdPoint);
            if (hasPoint && enemyBase.agent.isOnNavMesh)
            {
                enemyBase.agent.destination = holdPoint;
            }
        }

        Vector3 toPoint = holdPoint - enemyBase.transform.position;
        toPoint.y = 0f;
        bool walking = hasPoint && toPoint.magnitude > 0.9f;
        if (walking)
        {
            enemyBase.agent.isStopped = false;
            enemyBase.transform.rotation = enemyBase.FaceTarget(GetNextPathPoint());
            return;
        }

        enemyBase.agent.isStopped = true;
        enemyBase.agent.velocity = Vector3.zero;
        enemyBase.transform.rotation = enemyBase.FaceTarget(enemyBase.player.position);
    }

    public override void Exit()
    {
        base.Exit();
        enemyBase.agent.speed = enemyBase.chaseSpeed;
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

    // Its place on the ring: its own bearing from Kael, pushed away from other enemies' bearings so they spread out
    // round him instead of queueing in a line. Kept where it stands while it's already in its band and clear.
    private bool PlanHoldPoint(out Vector3 point)
    {
        Vector3 player = enemyBase.player.position;
        Vector3 away = enemyBase.transform.position - player;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f)
        {
            away = -enemyBase.player.forward;
        }

        float bearing = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
        float push = 0f;
        foreach (Enemy other in CombatPresence.Enemies)
        {
            if (other == null || other == enemyBase || CombatPresence.IsHunting(other) == false)
            {
                continue;
            }

            Vector3 theirs = other.transform.position - player;
            theirs.y = 0f;
            if (theirs.magnitude > enemyBase.holdRadius + 3f)
            {
                continue;
            }

            float delta = Mathf.DeltaAngle(Mathf.Atan2(theirs.x, theirs.z) * Mathf.Rad2Deg, bearing);
            if (Mathf.Abs(delta) < SpreadAngle)
            {
                // The one with a turn gets a wider berth: don't stand behind the fight.
                float weight = EngagementDirector.HasTurn(other) ? 1.5f : 1f;
                push += (delta >= 0f ? 1f : -1f) * (SpreadAngle - Mathf.Abs(delta)) * weight;
            }
        }

        bearing += Mathf.Clamp(push, -70f, 70f);
        float radius = enemyBase.holdRadius;
        float current = away.magnitude;
        // Already in the band and not crowding anyone: stay put.
        if (Mathf.Abs(push) < 1f && current > radius - 1f && current < radius + 1.5f)
        {
            point = enemyBase.transform.position;
            return true;
        }

        Vector3 direction = Quaternion.Euler(0f, bearing, 0f) * Vector3.forward;
        Vector3 wanted = player + direction * radius;
        var filter = new NavMeshQueryFilter { agentTypeID = enemyBase.agent.agentTypeID, areaMask = enemyBase.agent.areaMask };
        if (NavMesh.SamplePosition(wanted, out NavMeshHit hit, 2f, filter))
        {
            point = hit.position;
            return true;
        }

        point = enemyBase.transform.position;
        return false;
    }
}
