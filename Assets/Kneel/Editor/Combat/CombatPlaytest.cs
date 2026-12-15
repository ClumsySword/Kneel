using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Kneel.EditorTools
{
    // Scripted checks of the player-side combat rules, run in Play mode in a level with Ashen Footmen (L1):
    // stamina (free out of a fight, spent in one, refused when empty, winded sprint, the lantern's tell) and the
    // shield bash (no damage, and repeated bashes can't hold an enemy in a stagger), the Footman's parry, and the
    // turn-taking of groups (CombatPlaytestAI). Input goes through the real
    // handlers as CLAUDE.md describes. `Only` runs one group ("stamina", "bash"); empty runs all. Results go to
    // Temp/CombatPlaytest.txt. Nothing is saved; the player's health is raised for the run.
    public static partial class CombatPlaytest
    {
        public const string ResultPath = "Temp/CombatPlaytest.txt";
        public static string Only = "";

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly List<string> Lines = new List<string>();
        private static readonly List<string> Errors = new List<string>();
        private static readonly Stack<IEnumerator> routines = new Stack<IEnumerator>();
        private static float waitUntil;
        private static Func<bool> waitFor;
        private static float waitForDeadline;
        private static int failures;

        private static PlayerCombat combat;
        private static PlayerMovement movement;
        private static PlayerStamina stamina;
        private static Transform playerRoot;
        private static AshenFootman footman;
        private static Vector3 playerMove;
        private static bool sprint;
        private static bool forceCombat;
        private static Vector3 aimAt;

        private static float savedVolume = 1f;

        private static float Now => Time.unscaledTime;

        [MenuItem("Kneel/Combat/Playtest")]
        public static void Begin()
        {
            if (Application.isPlaying == false)
            {
                Debug.LogWarning("Enter Play mode in a level with Footmen first.");
                return;
            }

            Lines.Clear();
            Errors.Clear();
            failures = 0;
            Application.runInBackground = true;
            Application.targetFrameRate = 90;
            Application.logMessageReceived += OnLog;
            // Silent (the owner works at the machine while tests run).
            savedVolume = AudioListener.volume;
            AudioListener.volume = 0f;
            routines.Clear();
            routines.Push(Run());
            waitFor = null;
            waitUntil = 0f;
            EditorApplication.update += Tick;
        }

        private static bool Wants(string group) => string.IsNullOrEmpty(Only) || Only.Split(',').Contains(group);

        private static IEnumerator Run()
        {
            combat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
            movement = combat.GetComponent<PlayerMovement>();
            stamina = combat.Stamina;
            playerRoot = combat.transform;
            ((PlayerControls)typeof(PlayerCombat).GetField("controls", Any).GetValue(combat)).Disable();
            ((PlayerControls)typeof(PlayerMovement).GetField("controls", Any).GetValue(movement)).Disable();
            combat.GetComponent<Health>().SetMax(100000f, true);

            // Everyone holds still; the bash group wakes the one it fights.
            foreach (Enemy enemy in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Exclude))
            {
                enemy.Frozen = true;
            }

            footman = UnityEngine.Object.FindObjectsByType<AshenFootman>(FindObjectsInactive.Exclude)
                .OrderBy(f => (f.transform.position - playerRoot.position).sqrMagnitude).FirstOrDefault();
            aimAt = playerRoot.position + playerRoot.forward * 5f;
            yield return 1f;

            if (Wants("stamina"))
            {
                yield return Stamina();
            }

            if (Wants("bash"))
            {
                yield return Bash();
            }

            if (Wants("parry"))
            {
                yield return Parry();
            }

            if (Wants("group"))
            {
                yield return Group("three Footmen: all fight", new[] { "Footman", "Footman", "Footman" }, 16f);
                yield return Group("five Footmen: three fight, two circle", new[] { "Footman", "Footman", "Footman", "Footman", "Footman" }, 26f);
            }

            if (Wants("brute"))
            {
                yield return Group("a Brute and two Footmen: one circles", new[] { "Brute", "Footman", "Footman" }, 26f);
            }

            if (Wants("archers"))
            {
                yield return Group("two Archers", new[] { "Archer", "Archer" }, 16f);
            }
        }

        // --- Stamina ---

        private static IEnumerator Stamina()
        {
            Note("== stamina");
            Settle();
            yield return 4f;
            Check("out of a fight", stamina.InCombat == false, "InCombat " + stamina.InCombat);

            // Out of a fight: a long sprint and a string of rolls cost nothing.
            sprint = true;
            playerMove = playerRoot.forward;
            int sprintFrames = 0, frames = 0;
            float until = Now + 2.5f;
            while (Now < until)
            {
                frames++;
                if (movement.IsSprinting)
                {
                    sprintFrames++;
                }

                yield return null;
            }

            sprint = false;
            playerMove = Vector3.zero;
            Check("sprints freely out of a fight", sprintFrames > frames * 0.8f && stamina.Current >= stamina.Max, sprintFrames + "/" + frames + " frames, stamina " + stamina.Current.ToString("F0"));

            int rolls = 0;
            for (int i = 0; i < 7; i++)
            {
                if (TryRoll())
                {
                    rolls++;
                }

                yield return (Func<bool>)(() => combat.State != PlayerCombat.CombatState.Dodging);
                yield return 0.05f;
            }

            Check("seven rolls out of a fight", rolls == 7 && stamina.Current >= stamina.Max, rolls + " rolls, stamina " + stamina.Current.ToString("F0"));

            // In a fight: rolls spend it until one is refused.
            forceCombat = true;
            yield return 0.2f;
            Check("in a fight", stamina.InCombat, "");
            float normalLight = LanternIntensity();
            rolls = 0;
            bool refused = false;
            var spent = new List<string>();
            for (int i = 0; i < 9 && refused == false; i++)
            {
                float before = stamina.Current;
                bool rolled = TryRoll();
                if (rolled)
                {
                    rolls++;
                    spent.Add(before.ToString("F0"));
                }
                else
                {
                    refused = true;
                }

                yield return (Func<bool>)(() => combat.State != PlayerCombat.CombatState.Dodging);
                yield return null;
            }

            Check("rolls refused once spent", refused && rolls >= 5 && rolls <= 6, rolls + " rolls before the refusal (stamina before each: " + string.Join(", ", spent) + ")");
            float tiredLight = LanternIntensity();
            Check("lantern dims when spent", tiredLight < normalLight * 0.6f, normalLight.ToString("F2") + " -> " + tiredLight.ToString("F2"));

            // Winded: holding sprint does nothing until it's back to staminaWindedUntil.
            sprint = true;
            playerMove = -playerRoot.forward;
            yield return 0.3f;
            Check("no sprint while winded", movement.IsSprinting == false && stamina.Winded, "winded " + stamina.Winded + ", stamina " + stamina.Current.ToString("F0"));
            sprint = false;
            playerMove = Vector3.zero;
            yield return (Func<bool>)(() => stamina.Winded == false);
            Check("gets his breath back", stamina.Winded == false, "stamina " + stamina.Current.ToString("F0"));
            yield return (Func<bool>)(() => stamina.Current >= stamina.Max);

            // Sprinting in a fight drains it.
            float start = stamina.Current;
            sprint = true;
            playerMove = playerRoot.forward;
            yield return 2f;
            sprint = false;
            playerMove = Vector3.zero;
            float drained = start - stamina.Current;
            Check("sprint drains in a fight", drained > 15f && drained < 35f, drained.ToString("F1") + " over 2 s");

            forceCombat = false;
            yield return CombatPresence.Hold + 0.5f;
            Check("refills out of a fight", stamina.InCombat == false && stamina.Current >= stamina.Max, "stamina " + stamina.Current.ToString("F0"));
        }

        private static bool TryRoll()
        {
            float before = stamina.Current;
            typeof(PlayerCombat).GetField("dodgeRequestTime", Any).SetValue(combat, Time.time);
            typeof(PlayerCombat).GetMethod("TryBufferedDodge", Any).Invoke(combat, null);
            return combat.State == PlayerCombat.CombatState.Dodging;
        }

        private static float LanternIntensity()
        {
            PlayerLantern lantern = combat.GetComponentInChildren<PlayerLantern>();
            Light light = lantern != null ? (Light)typeof(PlayerLantern).GetField("lanternLight", Any).GetValue(lantern) : null;
            return light != null ? light.intensity : 0f;
        }

        // --- Shield bash ---

        private static IEnumerator Bash()
        {
            Note("== bash");
            if (footman == null)
            {
                Check("a Footman to bash", false, "none in the level");
                yield break;
            }

            stamina.devInfinite = true;
            Settle();
            if (combat.State == PlayerCombat.CombatState.Sheathed)
            {
                Press("OnDrawPressed");
            }

            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed);

            footman.Frozen = false;
            PlaceBy(footman, 1.3f);
            aimAt = footman.transform.position;
            yield return 0.6f;

            Health health = footman.health;
            float startHealth = health.Current;
            int staggers = 0;
            bool wasStaggered = false;
            var bashTimes = new List<float>();
            float t0 = Now;

            typeof(PlayerCombat).GetField("blockHeld", Any).SetValue(combat, true);
            float nextBash = Now;
            while (Now - t0 < 3.4f)
            {
                PlaceBy(footman, 1.2f);
                aimAt = footman.transform.position;
                if (Now >= nextBash && combat.State == PlayerCombat.CombatState.Armed)
                {
                    Press("OnStrikePressed");
                    bashTimes.Add(Now - t0);
                    nextBash = Now + 0.8f;
                }

                bool staggered = IsStaggered(footman);
                if (staggered && wasStaggered == false)
                {
                    staggers++;
                }

                wasStaggered = staggered;
                yield return null;
            }

            Check("bash does no damage", Mathf.Approximately(health.Current, startHealth), startHealth.ToString("F0") + " -> " + health.Current.ToString("F0"));
            Check("one stagger from a string of bashes", staggers == 1, staggers + " staggers from " + bashTimes.Count + " bashes at " + string.Join(", ", bashTimes.Select(t => t.ToString("F1"))));

            // Once the immunity has run out, a bash breaks the guard again.
            typeof(PlayerCombat).GetField("blockHeld", Any).SetValue(combat, false);
            yield return (Func<bool>)(() => IsStaggered(footman) == false);
            float sinceLast = bashTimes.Count > 0 ? Now - t0 - bashTimes[bashTimes.Count - 1] : 99f;
            yield return Mathf.Max(0f, 4.3f - sinceLast);
            typeof(PlayerCombat).GetField("blockHeld", Any).SetValue(combat, true);
            yield return (Func<bool>)(() => combat.State == PlayerCombat.CombatState.Armed);
            PlaceBy(footman, 1.2f);
            Press("OnStrikePressed");
            bool again = false;
            float until = Now + 1f;
            while (Now < until)
            {
                PlaceBy(footman, 1.2f);
                again |= IsStaggered(footman);
                yield return null;
            }

            typeof(PlayerCombat).GetField("blockHeld", Any).SetValue(combat, false);
            Check("bash staggers again after the immunity", again, "");
            footman.Frozen = true;
            stamina.devInfinite = false;
        }

        private static bool IsStaggered(Enemy enemy)
        {
            EnemyState state = enemy.stateMachine?.currentState;
            return state != null && state.GetType().Name.Contains("Stagger");
        }

        // --- Driving ---

        private static void Settle()
        {
            playerMove = Vector3.zero;
            sprint = false;
            forceCombat = false;
        }

        private static void DriveInput()
        {
            if (combat == null || movement == null)
            {
                return;
            }

            if (forceCombat)
            {
                CombatPresence.NoteBlow();
            }

            if (Camera.main != null)
            {
                typeof(PlayerMovement).GetField("aimInput", Any).SetValue(movement, (Vector2)Camera.main.WorldToScreenPoint(aimAt));
                Quaternion yaw = Quaternion.Euler(0f, Camera.main.transform.eulerAngles.y, 0f);
                Vector3 local = Quaternion.Inverse(yaw) * playerMove;
                typeof(PlayerMovement).GetField("moveInput", Any).SetValue(movement, new Vector2(local.x, local.z));
            }

            typeof(PlayerMovement).GetField("sprintHeld", Any).SetValue(movement, sprint);
        }

        private static void Press(string handler) => typeof(PlayerCombat).GetMethod(handler, Any).Invoke(combat, null);

        // In front of `enemy`, `distance` out, facing him.
        private static void PlaceBy(Enemy enemy, float distance)
        {
            Transform body = enemy.transform;
            Vector3 position = body.position + body.forward * distance;
            var controller = playerRoot.GetComponent<CharacterController>();
            controller.enabled = false;
            position.y = body.position.y;
            playerRoot.position = position;
            playerRoot.rotation = Quaternion.LookRotation(-body.forward);
            controller.enabled = true;
        }

        // --- Harness ---

        private static void Tick()
        {
            if (EditorApplication.isPlaying == false)
            {
                Finish();
                return;
            }

            DriveInput();
            if (Now < waitUntil)
            {
                return;
            }

            if (waitFor != null)
            {
                if (waitFor() == false && Now < waitForDeadline)
                {
                    return;
                }

                waitFor = null;
            }

            while (routines.Count > 0)
            {
                IEnumerator top = routines.Peek();
                bool more;
                try
                {
                    more = top.MoveNext();
                }
                catch (Exception exception)
                {
                    Note("EXCEPTION " + exception);
                    failures++;
                    routines.Clear();
                    break;
                }

                if (more == false)
                {
                    routines.Pop();
                    continue;
                }

                if (top.Current is IEnumerator nested)
                {
                    routines.Push(nested);
                    continue;
                }

                if (top.Current is float seconds)
                {
                    waitUntil = Now + seconds;
                }
                else if (top.Current is Func<bool> condition)
                {
                    waitFor = condition;
                    waitForDeadline = Now + 12f;
                }

                return;
            }

            Finish();
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            Application.targetFrameRate = -1;
            AudioListener.volume = savedVolume;
            if (stamina != null)
            {
                stamina.devInfinite = false;
            }

            Note("console errors: " + Errors.Count);
            foreach (string error in Errors.Distinct().Take(10))
            {
                Note("  " + error);
            }

            Lines.Insert(0, failures == 0 && Errors.Count == 0 ? "PASS" : "FAIL (" + failures + " checks, " + Errors.Count + " errors)");
            File.WriteAllLines(ResultPath, Lines);
        }

        private static void Check(string what, bool passed, string detail)
        {
            Note((passed ? "ok   " : "FAIL ") + what + (detail.Length > 0 ? ": " + detail : ""));
            if (passed == false)
            {
                failures++;
            }
        }

        private static void Note(string line) => Lines.Add(line);

        private static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                Errors.Add(message);
            }
        }
    }
}
