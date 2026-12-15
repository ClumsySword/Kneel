using System.Collections.Generic;
using UnityEngine;

// Whether Kael is in a fight. Stamina only counts in one (owner, 2026-12-15: out of combat he sprints freely).
// A fight is a living enemy within Range that is past idling, patrolling or lying dormant (the rule LevelAudio's
// combat music uses), or a blow given or taken; it lasts Hold seconds after the last of those.
public static class CombatPresence
{
    public const float Range = 25f;
    public const float Hold = 3f;

    private static readonly List<Enemy> enemies = new List<Enemy>();
    private static float lastFight = -999f;
    private static int checkedFrame = -1;
    private static bool inCombat;

    // Every enabled enemy, for the checks here and for EngagementDirector.
    public static IReadOnlyList<Enemy> Enemies => enemies;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        enemies.Clear();
        lastFight = -999f;
        checkedFrame = -1;
        inCombat = false;
    }

    public static void Register(Enemy enemy)
    {
        if (enemies.Contains(enemy) == false)
        {
            enemies.Add(enemy);
        }
    }

    public static void Unregister(Enemy enemy) => enemies.Remove(enemy);

    // A blow landed either way: the fight is on, whatever the enemies' states say.
    public static void NoteBlow() => lastFight = Time.time;

    public static bool PlayerInCombat(Vector3 playerPosition)
    {
        if (checkedFrame == Time.frameCount)
        {
            return inCombat;
        }

        checkedFrame = Time.frameCount;
        foreach (Enemy enemy in enemies)
        {
            if (enemy != null && IsHunting(enemy) && (enemy.transform.position - playerPosition).sqrMagnitude < Range * Range)
            {
                lastFight = Time.time;
                break;
            }
        }

        inCombat = Time.time - lastFight < Hold;
        return inCombat;
    }

    public static bool IsHunting(Enemy enemy)
    {
        if (enemy.isActiveAndEnabled == false || enemy.Frozen || (enemy.health != null && enemy.health.Current <= 0f))
        {
            return false;
        }

        EnemyState state = enemy.stateMachine?.currentState;
        if (state == null)
        {
            return false;
        }

        string name = state.GetType().Name;
        return name.StartsWith("Idle") == false && name.StartsWith("Move") == false && name.StartsWith("Dormant") == false
            && name.StartsWith("Dead") == false;
    }
}
