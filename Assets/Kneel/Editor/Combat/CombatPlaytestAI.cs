using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace Kneel.EditorTools
{
    // The enemy side of CombatPlaytest: the Ashen Footman's parry ("parry") and the turn-taking of groups ("group",
    // "brute", "archers"). Groups are spawned from the prefabs round Kael on open ground (a Brute's spot if the level
    // has one), with every other enemy switched off. Kael stands still with devPassThrough on, so their blows don't
    // interrupt the count.
    public static partial class CombatPlaytest
    {
        private static readonly Dictionary<string, string> Prefabs = new Dictionary<string, string>
        {
            { "Footman", "Assets/Kneel/Enemies/AshenFootman/AshenFootman.prefab" },
            { "Archer", "Assets/Kneel/Enemies/HollowArcher/HollowArcher.prefab" },
            { "Brute", "Assets/Kneel/Enemies/BlightedBrute/BlightedBrute.prefab" },
            { "Fool", "Assets/Kneel/Enemies/TheFool/TheFool.prefab" },
        };

        // --- The Footman's parry ---

        private static IEnumerator Parry()
        {
            Note("== parry");
            footman = UnityEngine.Object.FindObjectsByType<AshenFootman>(FindObjectsInactive.Exclude)
                .OrderBy(f => (f.transform.position - playerRoot.position).sqrMagnitude).FirstOrDefault();
            if (footman == null)
            {
                Check("a Footman to fight", false, "none in the level");
                yield break;
            }

            stamina.devInfinite = true;
            combat.devPassThrough = true;
            footman.Frozen = false;
            footman.health.SetMax(1000f, true);
            if (combat.State == PlayerCombat.CombatState.Sheathed)
            {
                Press("OnDrawPressed");
            }

            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed);

            int damaged = 0;
            Action<float> onDamaged = amount => damaged++;
            footman.health.OnDamaged += onDamaged;
            Action<AttackDefinition> onStarted = a => Note("    swing " + a.stateName + " at " + Describe() + ", his wind-up " + WindupElapsed().ToString("F2"));
            combat.AttackStarted += onStarted;
            Action<GameObject> onDeflected = by => Note("    deflected; he " + footman.stateMachine.currentState.GetType().Name);
            combat.Deflected += onDeflected;
            int outcomes = 0;
            Action<GameObject> onOutcome = by => outcomes++;
            combat.Deflected += onOutcome;
            Action<AttackDefinition, Vector3> onLandedCount = (a, p) => outcomes++;
            combat.AttackLanded += onLandedCount;
            Action<AttackDefinition, Vector3> onLanded = (a, p) => Note("    landed; he " + footman.stateMachine.currentState.GetType().Name + ", wind-up " + WindupElapsed().ToString("F2"));
            combat.AttackLanded += onLanded;

            // 1. A plain swing at him, not winding up: turned aside, Kael reels, and he answers. His reach is cut while
            // Kael lines up, so he can't start a swing of his own first.
            float reach = footman.attackRange;
            footman.attackRange = 0.05f;
            PlaceBy(footman, 1.35f);
            aimAt = footman.transform.position;
            yield return (Func<bool>)(() => footman.IsAttacking == false && IsStaggered(footman) == false);
            yield return 0.3f;
            PlaceBy(footman, 1.35f);
            aimAt = footman.transform.position;
            yield return null;
            float before = footman.health.Current;
            float pressed = Now;
            float lastDeflect = combat.LastDeflectedTime;
            Press("OnStrikePressed");
            yield return (Func<bool>)(() => combat.LastDeflectedTime > lastDeflect || Now - pressed > 1f);
            footman.attackRange = reach;
            bool deflected = combat.LastDeflectedTime > lastDeflect;
            bool reeled = combat.State == PlayerCombat.CombatState.HitStun;
            Check("a plain swing is parried", deflected && Mathf.Approximately(footman.health.Current, before), "deflected " + deflected + ", health " + before.ToString("F0") + " -> " + footman.health.Current.ToString("F0"));
            Check("Kael reels from it", reeled, "state " + combat.State);
            float parriedAt = Now;
            yield return (Func<bool>)(() => footman.IsAttacking || Now - parriedAt > 1.5f);
            Check("he ripostes", footman.IsAttacking, (Now - parriedAt).ToString("F2") + " s after the parry");

            // 2. A swing that lands in his wind-up gets through (and, doubled on his poise, staggers him).
            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed);
            PlaceBy(footman, 1.35f);
            yield return (Func<bool>)(() => footman.IsAttacking && WindupElapsed() < 0.12f);
            before = footman.health.Current;
            PlaceBy(footman, 1.35f);
            int seen = outcomes;
            pressed = Now;
            Press("OnStrikePressed");
            yield return (Func<bool>)(() => outcomes > seen || Now - pressed > 2f);
            yield return null;
            Check("a swing in his wind-up lands", footman.health.Current < before, before.ToString("F0") + " -> " + footman.health.Current.ToString("F0") + ", staggered " + IsStaggered(footman));
            yield return (Func<bool>)(() => IsStaggered(footman) == false && footman.IsAttacking == false && combat.State == PlayerCombat.CombatState.Armed);

            // 3. From behind: he turns and parries that too.
            footman.attackRange = 0.05f;
            yield return 0.3f;
            Vector3 behind = footman.transform.position - footman.transform.forward * 1.3f;
            PlaceAtFacing(behind, footman.transform.position);
            aimAt = footman.transform.position;
            yield return null;
            before = footman.health.Current;
            lastDeflect = combat.LastDeflectedTime;
            pressed = Now;
            Press("OnStrikePressed");
            yield return (Func<bool>)(() => combat.LastDeflectedTime > lastDeflect || Now - pressed > 1.2f);
            yield return null;
            Vector3 toKael = playerRoot.position - footman.transform.position;
            toKael.y = 0f;
            footman.attackRange = reach;
            Check("a swing from behind is parried", Mathf.Approximately(footman.health.Current, before) && combat.LastDeflectedTime > lastDeflect,
                "health " + before.ToString("F0") + " -> " + footman.health.Current.ToString("F0") + ", he turned to " + Vector3.Angle(footman.transform.forward, toKael).ToString("F0") + " deg off Kael");

            // 4. A bash breaks him open, and the next swing lands (critical).
            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed && footman.IsAttacking == false);
            yield return 4.2f; // past any earlier bash's immunity
            PlaceBy(footman, 1.2f);
            typeof(PlayerCombat).GetField("blockHeld", Any).SetValue(combat, true);
            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed);
            Press("OnStrikePressed");
            yield return 0.45f;
            typeof(PlayerCombat).GetField("blockHeld", Any).SetValue(combat, false);
            bool staggered = IsStaggered(footman);
            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed && combat.IsBlocking == false);
            before = footman.health.Current;
            PlaceBy(footman, 1.3f);
            seen = outcomes;
            pressed = Now;
            Press("OnStrikePressed");
            yield return (Func<bool>)(() => outcomes > seen || Now - pressed > 2f);
            yield return null;
            Check("a bash staggers him and the follow-up lands", staggered && footman.health.Current < before, "staggered " + staggered + ", health " + before.ToString("F0") + " -> " + footman.health.Current.ToString("F0"));

            // 5. The Ashen Sword's fire gets past him.
            yield return (Func<bool>)(() => IsStaggered(footman) == false && footman.IsAttacking == false && combat.State == PlayerCombat.CombatState.Armed);
            footman.attackRange = 0.05f;
            yield return 0.3f;
            PlaceBy(footman, 1.3f);
            aimAt = footman.transform.position;
            yield return null;
            before = footman.health.Current;
            var ash = playerRoot.GetComponentInChildren<PlayerAsh>();
            var burning = typeof(PlayerAsh).GetField("ashenSwordUntil", Any);
            burning.SetValue(ash, Time.time + 5f);
            yield return null;
            seen = outcomes;
            pressed = Now;
            Press("OnStrikePressed");
            yield return (Func<bool>)(() => outcomes > seen || Now - pressed > 2f);
            yield return null;
            burning.SetValue(ash, -999f);
            footman.attackRange = reach;
            Check("the burning blade gets past his parry", footman.health.Current < before, before.ToString("F0") + " -> " + footman.health.Current.ToString("F0"));

            Note("    hits that took health: " + damaged);
            footman.health.OnDamaged -= onDamaged;
            combat.AttackStarted -= onStarted;
            combat.Deflected -= onDeflected;
            combat.Deflected -= onOutcome;
            combat.AttackLanded -= onLandedCount;
            combat.AttackLanded -= onLanded;
            footman.Frozen = true;
            combat.devPassThrough = false;
            stamina.devInfinite = false;
        }

        private static string Describe()
        {
            Vector3 d = footman.transform.position - playerRoot.position;
            d.y = 0f;
            return d.magnitude.ToString("F2") + " m, he " + footman.stateMachine.currentState.GetType().Name + ", Kael facing " + Vector3.Angle(playerRoot.forward, d).ToString("F0") + " deg off him";
        }

        private static float WindupElapsed()
        {
            EnemyState state = footman.stateMachine.currentState;
            var field = state.GetType().GetField("elapsed", Any);
            return field != null ? (float)field.GetValue(state) : 99f;
        }

        private static void PlaceAtFacing(Vector3 position, Vector3 lookAt)
        {
            var controller = playerRoot.GetComponent<CharacterController>();
            controller.enabled = false;
            playerRoot.position = position;
            Vector3 look = lookAt - position;
            look.y = 0f;
            playerRoot.rotation = Quaternion.LookRotation(look);
            controller.enabled = true;
        }

        // --- Groups ---

        private static IEnumerator Group(string label, string[] kinds, float seconds)
        {
            Note("== group: " + label);
            stamina.devInfinite = true;
            combat.devPassThrough = true;

            // Agent types as the level bakes them, from its own instances (switched off from here on).
            var agentTypes = new Dictionary<Type, int>();
            Vector3 centre = playerRoot.position;
            BlightedBrute openFloor = null;
            foreach (Enemy enemy in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Include))
            {
                if (enemy.gameObject.scene.IsValid() == false)
                {
                    continue;
                }

                agentTypes[enemy.GetType()] = enemy.GetComponent<NavMeshAgent>().agentTypeID;
                if (enemy is BlightedBrute brute && spawned.Contains(enemy) == false
                    && (openFloor == null || (brute.transform.parent != null && brute.transform.parent.name.Contains("E2"))))
                {
                    openFloor = brute;
                }

                enemy.gameObject.SetActive(false);
            }

            if (openFloor != null)
            {
                centre = openFloor.transform.position;
            }

            PlaceAtFacing(centre, centre + Vector3.forward);
            if (combat.State == PlayerCombat.CombatState.Sheathed)
            {
                Press("OnDrawPressed");
            }

            var group = new List<Enemy>();
            for (int i = 0; i < kinds.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs[kinds[i]]);
                Type type = prefab.GetComponent<Enemy>().GetType();
                int agentType = agentTypes.TryGetValue(type, out int id) ? id : prefab.GetComponent<NavMeshAgent>().agentTypeID;
                var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = NavMesh.AllAreas };
                NavMeshHit hit = default;
                bool found = false;
                foreach (float radius in kinds[i] == "Archer" ? new[] { 9f, 8f, 10f, 7f } : new[] { 7f, 6f, 8f, 5f })
                {
                    for (int tryAngle = 0; tryAngle < 8 && found == false; tryAngle++)
                    {
                        float angle = 360f * i / kinds.Length + 20f + (tryAngle % 2 == 0 ? 1 : -1) * 12f * ((tryAngle + 1) / 2);
                        Vector3 wanted = centre + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
                        found = NavMesh.SamplePosition(wanted, out hit, 1f, filter)
                            && NavMesh.CalculatePath(hit.position, centre, filter, new NavMeshPath());
                    }

                    if (found)
                    {
                        break;
                    }
                }

                if (found == false)
                {
                    Vector3 wanted = centre;
                    Note("  no NavMesh for a " + kinds[i] + " at " + wanted);
                    continue;
                }

                // Made under a switched-off holder, so the agent gets the level's type before it wakes.
                var holder = new GameObject("PlaytestHolder");
                holder.SetActive(false);
                GameObject body = UnityEngine.Object.Instantiate(prefab, hit.position, Quaternion.LookRotation(centre - hit.position), holder.transform);
                body.GetComponent<NavMeshAgent>().agentTypeID = agentType;
                body.transform.SetParent(null, true);
                UnityEngine.Object.Destroy(holder);
                Enemy enemy = body.GetComponent<Enemy>();
                group.Add(enemy);
                spawned.Add(enemy);
            }

            yield return 0.5f;
            bool archers = group.All(e => e.rangedEngagement);
            float budget = archers ? EngagementDirector.RangedBudget : EngagementDirector.MeleeBudget;
            bool crowd = group.Sum(e => e.engageWeight) > budget + 0.01f;
            int maxAttacking = 0;
            float maxWeight = 0f;
            float maxBudgetUsed = 0f;
            var attackers = new HashSet<Enemy>();
            var holding = new HashSet<Enemy>();
            var lastHeld = new HashSet<Enemy>();
            int dropped = 0;
            var holdDistances = new List<float>();
            var holdFacing = new List<float>();
            var holdTravel = new Dictionary<Enemy, float>();
            var holdBearing = new Dictionary<Enemy, float>();
            int holdFrames = 0;
            Enemy felled = null;
            float felledAt = 0f, steppedInAfter = -1f;
            float start = Now;
            float until = Now + seconds;
            float nextShot = Now + 2f;
            int shotCount = 0;
            groupIndex++;
            while (Now < until)
            {
                Enemy nearest = group.Where(e => e != null && e.isActiveAndEnabled).OrderBy(e => (e.transform.position - playerRoot.position).sqrMagnitude).FirstOrDefault();
                if (nearest != null)
                {
                    aimAt = nearest.transform.position;
                }

                int attacking = 0;
                float weight = 0f;
                var held = new HashSet<Enemy>();
                foreach (Enemy enemy in group)
                {
                    if (enemy == null || enemy.isActiveAndEnabled == false || enemy.stateMachine.currentState == null)
                    {
                        continue;
                    }

                    if (EngagementDirector.HasTurn(enemy))
                    {
                        held.Add(enemy);
                    }

                    EnemyState state = enemy.stateMachine.currentState;
                    string name = state.GetType().Name;
                    if (name.StartsWith("AttackState"))
                    {
                        attacking++;
                        weight += enemy.engageWeight;
                        attackers.Add(enemy);
                    }
                    else if (state is HoldState)
                    {
                        holdFrames++;
                        holding.Add(enemy);
                        Vector3 d = enemy.transform.position - playerRoot.position;
                        d.y = 0f;
                        holdDistances.Add(d.magnitude);
                        holdFacing.Add(Vector3.Angle(enemy.transform.forward, -d));
                        float bearing = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                        if (holdBearing.TryGetValue(enemy, out float before))
                        {
                            holdTravel[enemy] = (holdTravel.TryGetValue(enemy, out float t) ? t : 0f) + Mathf.Abs(Mathf.DeltaAngle(before, bearing));
                        }

                        holdBearing[enemy] = bearing;
                    }
                }

                // A fighter that lost its share while still alive and hunting stepped out of the fight.
                foreach (Enemy enemy in lastHeld)
                {
                    if (held.Contains(enemy) == false && enemy != null && enemy != felled && enemy.isActiveAndEnabled && CombatPresence.IsHunting(enemy))
                    {
                        dropped++;
                    }
                }

                lastHeld = held;

                // Halfway, one fighter falls: a circler should take its place.
                if (crowd && felled == null && Now - start > seconds * 0.5f)
                {
                    felled = group.FirstOrDefault(e => e != null && EngagementDirector.HasTurn(e) && e.engageWeight <= 1f);
                    if (felled != null)
                    {
                        felledAt = Now;
                        felled.gameObject.SetActive(false);
                    }
                }

                if (felled != null && steppedInAfter < 0f && holding.Any(e => e != null && e.isActiveAndEnabled && EngagementDirector.HasTurn(e)))
                {
                    steppedInAfter = Now - felledAt;
                }

                // A look at the crowd every 2.5 s (Temp/Group_<n>_<k>.png).
                if (Now >= nextShot)
                {
                    nextShot = Now + 2.5f;
                    ScreenCapture.CaptureScreenshot("Temp/Group_" + groupIndex + "_" + shotCount++ + ".png");
                }

                maxAttacking = Mathf.Max(maxAttacking, attacking);
                maxWeight = Mathf.Max(maxWeight, weight);
                maxBudgetUsed = Mathf.Max(maxBudgetUsed, EngagementDirector.Used(archers));
                yield return null;
            }

            Check("never more fighting than the budget", maxBudgetUsed <= budget + 1.01f && maxWeight <= budget + 1.01f,
                "most swinging at once " + maxAttacking + " (weight " + maxWeight + "), shares held " + maxBudgetUsed + ", budget " + budget + " (+1 for a forced one)");
            Check("a fighter keeps fighting (nobody steps out)", dropped == 0, dropped + " shares given up by enemies still alive and hunting");
            if (crowd == false)
            {
                Check("with room for all, nobody circles", holdFrames == 0 && attackers.Count == group.Count,
                    holdFrames + " frames circling; " + attackers.Count + " of " + group.Count + " attacked");
            }
            else if (archers == false)
            {
                float mean = holdDistances.Count > 0 ? holdDistances.Average() : 0f;
                float facing = holdFacing.Count > 0 ? holdFacing.Average() : 180f;
                float travel = holdTravel.Count > 0 ? holdTravel.Values.Max() : 0f;
                Check("the extra ones circle back on the ring", holding.Count > 0 && mean > 3.2f,
                    holding.Count + " circled; mean " + mean.ToString("F1") + " m over " + holdDistances.Count + " samples, closest " + (holdDistances.Count > 0 ? holdDistances.Min().ToString("F1") : "-"));
                Check("facing Kael as they go round", facing < 25f && travel > 45f,
                    "mean " + facing.ToString("F0") + " deg off him; most travel round him " + travel.ToString("F0") + " deg");
                Check("a circler steps in when a fighter falls", felled != null && steppedInAfter >= 0f && steppedInAfter < 3f,
                    felled == null ? "nobody felled" : "after " + (steppedInAfter < 0f ? "never" : steppedInAfter.ToString("F1") + " s"));
            }

            foreach (Enemy enemy in group)
            {
                if (enemy != null)
                {
                    EngagementDirector.Release(enemy);
                    UnityEngine.Object.Destroy(enemy.gameObject);
                }
            }

            yield return 0.3f;
            combat.devPassThrough = false;
            stamina.devInfinite = false;
        }

        private static readonly HashSet<Enemy> spawned = new HashSet<Enemy>();
        private static int groupIndex;
    }
}
