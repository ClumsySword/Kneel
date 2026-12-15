using System.Collections.Generic;
using UnityEngine;

// Who gets to fight Kael right now (owner, 2026-12-15: enemies shouldn't all rush him; the ones without a turn hold
// back and wait for him to finish the one he's on). Melee enemies close in and attack only while they hold a share
// of MeleeBudget (Enemy.engageWeight: a Footman 1, the Brute and the Fool 2); archers shoot only while they hold one
// of RangedBudget's. The rest wait in HoldState, spaced round him.
//
// Turns pass on: an enemy that has had its turn TurnLength seconds yields it after its next swing (Enemy.TurnDone)
// if someone is waiting, and the one that has waited longest is next (one that doesn't fit yet holds the line, so a
// Brute isn't starved by Footmen). Some things jump the queue (Enemy.ForceTurn): being hit
// while waiting, Kael walking right up to a waiter, or Kael drinking a potion near one. That can go one over the
// budget, never more.
public static class EngagementDirector
{
    public static float MeleeBudget = 2f;
    public static float RangedBudget = 1f;
    public static float TurnLength = 6f;

    // A waiter not asking again within this long has stopped waiting.
    private const float WaitFresh = 0.5f;

    private class Turn
    {
        public float since;
        public bool forced;
    }

    private static readonly Dictionary<Enemy, Turn> turns = new Dictionary<Enemy, Turn>();
    private static readonly Dictionary<Enemy, float> waiting = new Dictionary<Enemy, float>();
    // When each waiter joined the queue.
    private static readonly Dictionary<Enemy, float> waitingSince = new Dictionary<Enemy, float>();
    // An enemy that just handed its turn on waits this long before asking again, or the nearest (it) would take it back.
    private static readonly Dictionary<Enemy, float> restUntil = new Dictionary<Enemy, float>();
    public static float YieldRest = 2.5f;
    private static readonly List<Enemy> scratch = new List<Enemy>();
    private static int cleanedFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        turns.Clear();
        waiting.Clear();
        waitingSince.Clear();
        restUntil.Clear();
        YieldRest = 2.5f;
        cleanedFrame = -1;
        MeleeBudget = 2f;
        RangedBudget = 1f;
        TurnLength = 6f;
    }

    public static bool HasTurn(Enemy enemy) => turns.ContainsKey(enemy);

    public static bool IsWaiting(Enemy enemy) => waiting.TryGetValue(enemy, out float at) && Time.time - at < WaitFresh;

    public static int WaitingCount(bool ranged)
    {
        Clean();
        int count = 0;
        foreach (var pair in waiting)
        {
            if (pair.Key != null && pair.Key.rangedEngagement == ranged && Time.time - pair.Value < WaitFresh)
            {
                count++;
            }
        }

        return count;
    }

    // How much of the budget is taken (for tests and the F1 overlay).
    public static float Used(bool ranged)
    {
        Clean();
        float used = 0f;
        foreach (var pair in turns)
        {
            if (pair.Key.rangedEngagement == ranged)
            {
                used += pair.Key.engageWeight;
            }
        }

        return used;
    }

    // Asks for a turn; true if it has one (now or already). Call it every frame the enemy wants to engage.
    public static bool Request(Enemy enemy)
    {
        Clean();
        if (turns.ContainsKey(enemy))
        {
            return true;
        }

        if (restUntil.TryGetValue(enemy, out float until) && Time.time < until)
        {
            return false;
        }

        if (IsWaiting(enemy) == false)
        {
            waitingSince[enemy] = Time.time;
        }

        waiting[enemy] = Time.time;

        float budget = enemy.rangedEngagement ? RangedBudget : MeleeBudget;
        float used = Used(enemy.rangedEngagement);
        // Nobody fighting: anyone may (a Brute alone takes his whole weight even when it's over the budget).
        bool fits = used <= 0f || used + enemy.engageWeight <= budget + 0.001f;
        if (fits == false || IsNextInLine(enemy) == false)
        {
            return false;
        }

        Grant(enemy, false);
        return true;
    }

    // Jumps the queue (hit while waiting, cornered, a potion drunk in front of it). At most one over the budget.
    public static bool ForceTurn(Enemy enemy, bool evenResting = false)
    {
        Clean();
        if (turns.ContainsKey(enemy))
        {
            return true;
        }

        if (evenResting == false && restUntil.TryGetValue(enemy, out float until) && Time.time < until)
        {
            return false;
        }

        foreach (var pair in turns)
        {
            if (pair.Value.forced && pair.Key.rangedEngagement == enemy.rangedEngagement)
            {
                return false;
            }
        }

        Grant(enemy, true);
        return true;
    }

    // Gives the turn back, so the next waiter can come in.
    public static void Release(Enemy enemy)
    {
        turns.Remove(enemy);
        waiting.Remove(enemy);
        waitingSince.Remove(enemy);
    }

    // After a swing: an enemy that has had its turn long enough hands it on if someone is waiting for one.
    public static void TurnDone(Enemy enemy)
    {
        if (turns.TryGetValue(enemy, out Turn turn) == false)
        {
            return;
        }

        // Archers hand on after every shot; melee after TurnLength.
        bool overdue = turn.forced || enemy.rangedEngagement || Time.time - turn.since >= TurnLength;
        if (overdue && WaitingCount(enemy.rangedEngagement) > 0)
        {
            turns.Remove(enemy);
            restUntil[enemy] = Time.time + YieldRest;
        }
    }

    private static void Grant(Enemy enemy, bool forced)
    {
        turns[enemy] = new Turn { since = Time.time, forced = forced };
        waiting.Remove(enemy);
        waitingSince.Remove(enemy);
    }

    // The fresh waiter of the same kind that has waited longest goes next (the nearer one on a tie).
    private static bool IsNextInLine(Enemy enemy)
    {
        float mySince = waitingSince.TryGetValue(enemy, out float since) ? since : Time.time;
        float mine = (enemy.transform.position - enemy.player.position).sqrMagnitude;
        foreach (var pair in waiting)
        {
            Enemy other = pair.Key;
            if (other == enemy || other == null || other.rangedEngagement != enemy.rangedEngagement || Time.time - pair.Value >= WaitFresh)
            {
                continue;
            }

            float theirSince = waitingSince.TryGetValue(other, out float t) ? t : Time.time;
            if (theirSince < mySince - 0.01f)
            {
                return false;
            }

            if (Mathf.Abs(theirSince - mySince) <= 0.01f && (other.transform.position - other.player.position).sqrMagnitude < mine - 0.01f)
            {
                return false;
            }
        }

        return true;
    }

    // Drops the dead, the disabled and the ones no longer hunting.
    private static void Clean()
    {
        if (cleanedFrame == Time.frameCount)
        {
            return;
        }

        cleanedFrame = Time.frameCount;
        scratch.Clear();
        foreach (Enemy enemy in turns.Keys)
        {
            if (enemy == null || CombatPresence.IsHunting(enemy) == false)
            {
                scratch.Add(enemy);
            }
        }

        foreach (Enemy enemy in waiting.Keys)
        {
            if (enemy == null || Time.time - waiting[enemy] > 5f)
            {
                scratch.Add(enemy);
            }
        }

        foreach (Enemy enemy in scratch)
        {
            turns.Remove(enemy);
            waiting.Remove(enemy);
            waitingSince.Remove(enemy);
            restUntil.Remove(enemy);
        }
    }
}
