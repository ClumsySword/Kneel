using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Kneel.Core;
using UnityEditor;
using UnityEngine;

namespace Kneel.EditorTools
{
    // Scripted checks of the kindled shrines (ShrineRest + ShrineFire), in Play mode in any level with a shrine: the
    // nearest one is made cold, then noticed (ash under the aim dot), kindled through the real Interact path (no kneel:
    // a hold, a spark, the catch and its flare, full health, the flag), rested at again, and reloaded lit. The save is
    // an in-memory stand-in for the run, so the real save is never touched, and it's silent. Captures go to
    // Temp/Shrine_*.png with TakeShots; results to Temp/ShrinePlaytest.txt.
    public static class ShrinePlaytest
    {
        public const string ResultPath = "Temp/ShrinePlaytest.txt";
        public static bool TakeShots = true;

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
        private static Transform playerRoot;
        private static Vector3 aimAt;
        private static float savedVolume = 1f;
        private static ISaveService savedService;

        private static float Now => Time.unscaledTime;

        private class MemorySave : ISaveService
        {
            private SaveData data;
            public bool HasSave() => data != null;
            public SaveData Load() => data != null ? JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(data)) : null;
            public void Save(SaveData saved) => data = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(saved));
            public void DeleteSave() => data = null;
        }

        [MenuItem("Kneel/Shrines/Playtest")]
        public static void Begin()
        {
            if (Application.isPlaying == false)
            {
                Debug.LogWarning("Enter Play mode in a level with a shrine first.");
                return;
            }

            Lines.Clear();
            Errors.Clear();
            failures = 0;
            Application.runInBackground = true;
            Application.targetFrameRate = 90;
            Application.logMessageReceived += OnLog;
            savedVolume = AudioListener.volume;
            AudioListener.volume = 0f;
            savedService = SaveServices.Current;
            SaveServices.Current = new MemorySave();
            SaveServices.Current.Save(new SaveData { sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name });
            routines.Clear();
            routines.Push(Run());
            waitFor = null;
            waitUntil = 0f;
            EditorApplication.update += Tick;
        }

        private static IEnumerator Run()
        {
            combat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
            movement = combat.GetComponent<PlayerMovement>();
            playerRoot = combat.transform;
            foreach (Enemy enemy in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Exclude))
            {
                enemy.gameObject.SetActive(false);
            }

            ShrineRest shrine = UnityEngine.Object.FindObjectsByType<ShrineRest>(FindObjectsInactive.Exclude)
                .OrderBy(s => (s.transform.position - playerRoot.position).sqrMagnitude).FirstOrDefault();
            Check("a shrine in the level", shrine != null, "");
            if (shrine == null)
            {
                yield break;
            }

            ShrineFire fire = shrine.Fire;
            Check("the shrine found its art", fire != null && fire.HasArt, shrine.name);
            if (fire == null || fire.HasArt == false)
            {
                yield break;
            }

            Note("shrine " + shrine.flag + " at " + shrine.transform.position.ToString("F1") + " in " + shrine.gameObject.scene.name);
            var lights = ArtLights(fire);
            var warm = lights.FirstOrDefault(l => l.name == "WarmLight");
            var bases = (List<float>)typeof(ShrineFire).GetField("lightIntensity", Any).GetValue(fire);
            float warmBase = warm != null ? bases[lights.IndexOf(warm)] : 0f;
            var flame = Particles(fire, "Flame");
            var smoke = Particles(fire, "Smoke");
            var ash = Particles(fire, "Ash");
            var coalLight = fire.GetComponentsInChildren<Light>(true).FirstOrDefault(l => l.name == "CoalLight")
                ?? UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include).FirstOrDefault(l => l.name == "CoalLight" && l.transform.IsChildOf(ArtRoot(fire)));
            fire.SetLit(false);

            // --- Cold ---
            // Kael on the camera's side of it, so the shrine is up-screen of him in the captures (if there's ground).
            Vector3 centre = shrine.transform.position;
            Vector3 facing = Vector3.ProjectOnPlane(-Camera.main.transform.forward, Vector3.up).normalized;
            if (Physics.Raycast(centre + facing * 2f + Vector3.up * 3f, Vector3.down, 8f, LayerMask.GetMask("Default", "Ground"), QueryTriggerInteraction.Ignore) == false)
            {
                facing = Vector3.ProjectOnPlane(shrine.respawnFacing, Vector3.up).normalized;
            }

            Place(centre + facing * 4.5f, -facing);
            Vector3 aside = Vector3.Cross(Vector3.up, facing);
            aimAt = centre + facing * 4.5f + aside * 7f;
            // Long enough for flakes from a start beside it (a save's last shrine) to settle.
            yield return 5.5f;
            Check("cold: its lights are out", lights.All(l => l.enabled == false), lights.Count + " lights");
            Check("cold: no flame", flame != null && flame.isEmitting == false, "");
            Check("cold: a thread of smoke and a coal's light", smoke != null && smoke.isEmitting && coalLight != null && coalLight.enabled,
                "smoke " + (smoke != null && smoke.isEmitting) + ", coal light " + (coalLight != null && coalLight.enabled));
            Check("cold, unnoticed: no ash", ash != null && ash.particleCount == 0, (ash != null ? ash.particleCount + " flakes" : "-") + ", aim " + HallDistance(movement.AimPoint, centre).ToString("F1") + " m from it");
            Shot("Cold");

            // --- Noticed: the aim dot on it ---
            aimAt = centre;
            yield return 1.4f;
            Check("the aim dot on it sheds ash", ash != null && ash.particleCount >= 6, (ash != null ? ash.particleCount : 0) + " flakes, aim " + HallDistance(movement.AimPoint, centre).ToString("F1") + " m from it");
            Shot("Notice");
            aimAt = centre + facing * 4.5f + aside * 7f;
            yield return 4.5f;
            Check("looking away, the ash stops", ash != null && ash.particleCount <= 2, (ash != null ? ash.particleCount : 0) + " flakes");

            // --- Kindling ---
            Place(centre + facing * 2f, -facing);
            aimAt = centre;
            Health health = combat.GetComponent<Health>();
            health.ApplyDamage(health.Max * 0.5f);
            yield return 0.4f;
            var label = (TMPro.TextMeshProUGUI)typeof(ShrineRest).GetField("text", Any).GetValue(shrine);
            Check("in reach, it offers to kindle", shrine.InReach && label.enabled && label.text.Contains("Kindle"), "\"" + label.text + "\", shown " + label.enabled);
            float pressed = Time.time;
            typeof(ShrineRest).GetMethod("TryRest", Any).Invoke(shrine, null);
            yield return null;
            Check("he stands to it (no kneel)", combat.IsKneeling == false && combat.IsRestricted, combat.State + ", held " + combat.IsRestricted);
            yield return 0.35f;
            Check("a spark leaves the lantern", GameObject.Find("KindleSpark") != null, "");
            Shot("Spark");
            yield return (Func<bool>)(() => fire.CaughtAt >= pressed);
            float caught = Time.time - pressed;
            Check("the spark lands and the fire catches", fire.Lit && caught > 0.3f && caught < 1.2f, caught.ToString("F2") + " s after the press");
            Vector3 toFlame = Vector3.ProjectOnPlane(fire.FlamePoint - playerRoot.position, Vector3.up);
            Check("he turns to the brazier", Vector3.Angle(playerRoot.forward, toFlame) < 20f, Vector3.Angle(playerRoot.forward, toFlame).ToString("F0") + " deg off as it catches");
            float peak = 0f;
            float settle = Now + Resources.Load<ShrineFX>("ShrineFX").catchTime + 0.4f;
            bool shot = false;
            while (Now < settle)
            {
                if (warm != null)
                {
                    peak = Mathf.Max(peak, warm.intensity);
                }

                if (shot == false && Time.time - fire.CaughtAt > 0.3f)
                {
                    Shot("Catch");
                    shot = true;
                }

                yield return null;
            }

            Check("it flares as it catches", warm != null && peak > warmBase * 1.4f, "WarmLight peak " + peak.ToString("F1") + " against " + warmBase.ToString("F1"));
            Check("then settles to its burning level", warm != null && Mathf.Abs(warm.intensity - warmBase * 1.12f) < warmBase * 0.08f, warm != null ? warm.intensity.ToString("F2") + " (" + warmBase.ToString("F1") + " x 1.12 while he looks to it)" : "-");
            Check("lit: flame up, smoke and coal gone", flame.isEmitting && smoke.isEmitting == false && coalLight.enabled == false, "");
            Check("kindling heals him fully", Mathf.Approximately(health.Current, health.Max), health.Current.ToString("F0") + "/" + health.Max.ToString("F0"));
            Check("and saves the shrine", SaveFlags.Has(shrine.flag) && SaveServices.Current.Load().lastShrine == shrine.flag, "flag " + SaveFlags.Has(shrine.flag));
            Check("and is free again", combat.IsRestricted == false && movement.scriptedFacing == null, "held " + combat.IsRestricted);
            Check("now it offers rest", label.text.Contains("Rest"), "\"" + label.text + "\"");
            Shot("Lit");

            // --- Resting at it lit ---
            health.ApplyDamage(health.Max * 0.3f);
            pressed = Time.time;
            typeof(ShrineRest).GetMethod("TryRest", Any).Invoke(shrine, null);
            peak = 0f;
            float until = Now + 1.4f;
            while (Now < until)
            {
                peak = Mathf.Max(peak, warm != null ? warm.intensity : 0f);
                yield return null;
            }

            Check("resting at it lit heals him, standing", combat.IsKneeling == false && Mathf.Approximately(health.Current, health.Max), health.Current.ToString("F0"));
            Check("and the fire lifts", peak > warmBase * 1.25f, "peak " + peak.ToString("F1"));

            // --- Back to the level: lit from its flag ---
            fire.SetLit(SaveFlags.Has(shrine.flag));
            yield return 0.3f;
            Check("a reload finds it lit", fire.Lit && flame.isEmitting && lights.All(l => l.enabled), "");
        }

        private static float HallDistance(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

        private static Transform ArtRoot(ShrineFire fire) => (Transform)typeof(ShrineFire).GetField("art", Any).GetValue(fire);

        private static List<Light> ArtLights(ShrineFire fire) => (List<Light>)typeof(ShrineFire).GetField("lights", Any).GetValue(fire);

        private static ParticleSystem Particles(ShrineFire fire, string name) =>
            ArtRoot(fire).GetComponentsInChildren<ParticleSystem>(true).FirstOrDefault(p => p.name == name);

        private static void Place(Vector3 position, Vector3 facing)
        {
            if (Physics.Raycast(position + Vector3.up * 3f, Vector3.down, out RaycastHit ground, 8f, LayerMask.GetMask("Default", "Ground", "Obstacles"), QueryTriggerInteraction.Ignore))
            {
                position = ground.point + Vector3.up * 0.05f;
            }

            var controller = playerRoot.GetComponent<CharacterController>();
            controller.enabled = false;
            playerRoot.SetPositionAndRotation(position, Quaternion.LookRotation(facing));
            controller.enabled = true;
        }

        private static void Shot(string name)
        {
            if (TakeShots)
            {
                ScreenCapture.CaptureScreenshot("Temp/Shrine_" + name + ".png");
            }
        }

        // --- Harness ---

        private static void Tick()
        {
            if (EditorApplication.isPlaying == false)
            {
                Finish();
                return;
            }

            if (movement != null && Camera.main != null)
            {
                typeof(PlayerMovement).GetField("aimInput", Any).SetValue(movement, (Vector2)Camera.main.WorldToScreenPoint(aimAt));
                typeof(PlayerMovement).GetField("moveInput", Any).SetValue(movement, Vector2.zero);
            }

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
                    waitForDeadline = Now + 6f;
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
            if (savedService != null)
            {
                SaveServices.Current = savedService;
                savedService = null;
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
