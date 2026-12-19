using UnityEngine;

public class ChaseState_AshenFootman : EnemyState
{
    private AshenFootman ashenFootman;
    private float lastTimeUpdatedDestination;

    public ChaseState_AshenFootman(
        Enemy enemyBase,
        EnemyStateMachine stateMachine,
        string animBoolName
    )
        : base(enemyBase, stateMachine, animBoolName)
    {
        ashenFootman = enemyBase as AshenFootman;
    }

    public override void Enter()
    {
        base.Enter();
        ashenFootman.agent.speed = ashenFootman.chaseSpeed;
        ashenFootman.agent.isStopped = false;
    }

    public override void Update()
    {
        base.Update();

        // A leashed footman gives up at the edge of its ground.
        if (ashenFootman.PlayerInLeash == false)
        {
            ashenFootman.agent.isStopped = true;
            stateMachine.ChangeState(ashenFootman.idleState);
            return;
        }

        // No turn to fight yet: wait on the ring (HoldState).
        if (ashenFootman.MayEngage() == false)
        {
            stateMachine.ChangeState(ashenFootman.holdState);
            return;
        }

        // In range: stop and turn to the player, and only start the attack once facing them.
        if (ashenFootman.PlayerInAttackRange())
        {
            ashenFootman.agent.isStopped = true;
            ashenFootman.agent.velocity = Vector3.zero;
            ashenFootman.transform.rotation = ashenFootman.FaceTarget(ashenFootman.player.position);
            if (ashenFootman.IsFacing(ashenFootman.player.position) && ashenFootman.CanStartAttack)
                stateMachine.ChangeState(ashenFootman.NextAttack());
            return;
        }

        ashenFootman.agent.isStopped = false;
        ashenFootman.transform.rotation = ashenFootman.FaceTarget(GetNextPathPoint());

        if (CanUpdateDestination())
        {
            ashenFootman.agent.destination = ashenFootman.player.position;
        }
    }

    public override void Exit()
    {
        base.Exit();
    }

    private bool CanUpdateDestination()
    {
        if (Time.time > lastTimeUpdatedDestination + .25f)
        {
            lastTimeUpdatedDestination = Time.time;
            return true;
        }
        return false;
    }
}
