using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Kneel.Core;
using Kneel.Lore;
using UnityEditor;
using UnityEngine;

namespace Kneel.EditorTools
{
    // Checks of the found documents, in Play mode in a level: "gallery" opens the reader on one of each kind of
    // sheet and captures it (Temp/Lore_<id>.png); "world" walks up to each of the open level's LoreFragments, reads it
    // through the real Interact handler, and checks that the world stops and starts again, that it's marked found,
    // and that every one stands on the NavMesh in reach of where Kael can stand. The save is an in-memory stand-in
    // for the run, and it's silent. Results go to Temp/LorePlaytest.txt.
    public static class LorePlaytest
    {
        public const string ResultPath = "Temp/LorePlaytest.txt";
        public static string Only = "";
        public static bool TakeShots = true;
        // The gallery's documents: each sheet and hand.
        // For a watched run (the showcase): how long each page stays up, in seconds (0: just long enough to
        // check it), and a line describing what's on screen.
        public static float ReadHold = 0f;
        public static Action<string> Narrate;
        public static string[] Gallery = { "L1_02", "L1_04", "L1_06", "L1_07", "L2_02", "L2_04", "L3_01", "L5_02" };

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly List<string> Lines = new List<string>();
        private static readonly List<string> Errors = new List<string>();
        private static readonly Stack<IEnumerator> routines = new Stack<IEnumerator>();
        private static float waitUntil;
        private static Func<bool> waitFor;
        private static float waitForDeadline;
        private static int failures;
        private static float savedVolume = 1f;
        private static ISaveService savedService;
        private static PlayerCombat combat;
        private static PlayerMovement movement;

        private static float Now => Time.unscaledTime;

        private class MemorySave : ISaveService
        {
            private SaveData data;
            public bool HasSave() => data != null;
            public SaveData Load() => data != null ? JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(data)) : null;
            public void Save(SaveData saved) => data = JsonUtility.FromJson<SaveData>(JsonUtility.ToJson(saved));
            public void DeleteSave() => data = null;
        }

        [MenuItem("Kneel/Lore/Playtest")]
        public static void Begin()
        {
            if (Application.isPlaying == false)
            {
                Debug.LogWarning("Enter Play mode in a level first.");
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

        private static bool Wants(string group) => string.IsNullOrEmpty(Only) || Only.Split(',').Contains(group);

        private static IEnumerator Run()
        {
            combat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
            movement = combat.GetComponent<PlayerMovement>();
            foreach (Enemy enemy in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Exclude))
                enemy.gameObject.SetActive(false);
            Check("the fragments load", LoreLibrary.All.Count == 34, LoreLibrary.All.Count + " fragments");
            if (Wants("gallery"))
                yield return GalleryRun();
            if (Wants("world"))
                yield return World();
            if (Wants("journal"))
                yield return Journal();
        }

        private static IEnumerator GalleryRun()
        {
            Note("== gallery");
            LoreReader reader = LoreReader.Ensure();
            foreach (string id in Gallery)
            {
                LoreEntry entry = LoreLibrary.Get(id);
                Narrate?.Invoke($"{Array.IndexOf(Gallery, id) + 1} / {Gallery.Length}   ·   {entry.title}   ·   level {entry.level}, {(entry.visibility == "hidden" ? "hidden" : "in plain view")}");
                reader.Show(entry);
                float shown = Now;
                yield return 0.6f;
                Check(id + ": the world stops", Time.timeScale == 0f && LoreReader.IsOpen, "timeScale " + Time.timeScale);
                Shot(id + "_ink");
                if (ReadHold > 0f)
                {
                    yield return Hold(reader, shown);
                }
                else
                {
                    // Long enough for the longest to finish on its own.
                    yield return (Func<bool>)(() => Document(reader).Revealing == false);
                    yield return 0.4f;
                }

                Shot(id);
                var body = (TMPro.TMP_Text)typeof(LoreDocumentView).GetField("body", Any).GetValue(Document(reader));
                body.ForceMeshUpdate();
                Check(id + ": fits its sheet, readable", body.isTextTruncated == false && body.fontSize >= 22f,
                    "font " + body.fontSize.ToString("F1") + (body.isTextTruncated ? ", TRUNCATED" : ""));
                reader.Close();
                yield return 0.4f;
                Check(id + ": and starts again", Time.timeScale == 1f && LoreReader.IsOpen == false, "timeScale " + Time.timeScale);
            }
        }

        private static IEnumerator World()
        {
            Note("== world");
            var found = UnityEngine.Object.FindObjectsByType<LoreFragment>(FindObjectsInactive.Exclude).OrderBy(f => f.id).ToList();
            int level = LevelCatalog.IndexOf(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name) + 1;
            var expected = LoreLibrary.ForLevel(level).Select(e => e.id).ToList();
            Check("every fragment of the level is placed once", expected.All(id => found.Count(f => f.id == id) == 1) && found.Count == expected.Count,
                found.Count + " placed: " + string.Join(", ", found.Select(f => f.id)) + "; missing " + string.Join(", ", expected.Where(id => found.All(f => f.id != id))));
            LoreReader reader = LoreReader.Ensure();
            foreach (LoreFragment fragment in found)
            {
                // Where he can stand to read it: the nearest NavMesh, or (in the throne room's nave and stair,
                // which have none) the floor beside it.
                Vector3 at = fragment.transform.position;
                bool onNav = UnityEngine.AI.NavMesh.SamplePosition(at, out UnityEngine.AI.NavMeshHit hit, 1.6f, UnityEngine.AI.NavMesh.AllAreas);
                Vector3 stand = onNav ? hit.position : at;
                // For the picture, a step short of it on the camera's side (so the prop shows past him), if that
                // still stands on the NavMesh within reach.
                Vector3 toward = Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized;
                if (onNav && UnityEngine.AI.NavMesh.SamplePosition(at - toward * 1.3f, out UnityEngine.AI.NavMeshHit near, 0.5f, UnityEngine.AI.NavMesh.AllAreas)
                    && Vector3.ProjectOnPlane(near.position - at, Vector3.up).magnitude < 1.6f)
                    stand = near.position;
                bool reachable = onNav;
                string how = onNav ? "navmesh " + Vector3.Distance(hit.position, at).ToString("F2") + " m off" : "";
                if (onNav == false && UnityEngine.AI.NavMesh.SamplePosition(at, out hit, 20f, UnityEngine.AI.NavMesh.AllAreas) == false)
                {
                    // No NavMesh anywhere near: stand on the floor a step from it, away from the camera.
                    Vector3 back = Vector3.ProjectOnPlane(at - Camera.main.transform.position, Vector3.up).normalized;
                    Vector3 probe = at + back * 0.9f + Vector3.up * 1.5f;
                    reachable = Physics.Raycast(probe, Vector3.down, out RaycastHit floor, 3f, ~0, QueryTriggerInteraction.Ignore) && floor.normal.y > 0.7f;
                    stand = reachable ? floor.point : at;
                    how = "no navmesh here, floor " + reachable;
                }

                LoreEntry placed = LoreLibrary.Get(fragment.id);
                Narrate?.Invoke($"Placed in the level   ·   {placed.title}   ·   {placed.place}");
                Place(stand, at);
                yield return ReadHold > 0f ? 2.2f : 1.2f;
                Shot("View_" + fragment.id);
                yield return 0.1f;
                float flat = Vector3.ProjectOnPlane(fragment.transform.position - combat.transform.position, Vector3.up).magnitude;
                bool wasFound = fragment.Found;
                typeof(LoreReader).GetMethod("OnInteract", Any).Invoke(reader, null);
                float readAt = Now;
                yield return 0.5f;
                if (ReadHold > 0f && LoreReader.IsOpen)
                    yield return Hold(reader, readAt);
                bool opened = LoreReader.IsOpen && Document(reader).Entry != null && Document(reader).Entry.id == fragment.id;
                Check(fragment.id + " reads from where he can stand", reachable && opened && fragment.Found && wasFound == false,
                    how + ", stood " + flat.ToString("F2") + " m away, opened " + opened + ", found " + fragment.Found);
                if (opened)
                    reader.Close();
                yield return 0.3f;
            }
        }

        // The pause menu's Journal with a few found: counts per level, the found titles, the page beside them.
        private static IEnumerator Journal()
        {
            Note("== journal");
            string[] found = { "L1_02", "L1_04", "L1_06", "L2_04", "L5_02" };
            foreach (string id in found)
                LoreLibrary.MarkFound(id);
            var menu = Kneel.UI.PauseMenu.Current;
            typeof(Kneel.UI.PauseMenu).GetMethod("Open", Any).Invoke(menu, null);
            yield return 0.6f;
            var journal = (Kneel.UI.JournalPanel)typeof(Kneel.UI.PauseMenu).GetField("journal", Any).GetValue(menu);
            Check("the pause menu has a Journal", journal != null, "");
            if (journal == null)
                yield break;
            typeof(Kneel.UI.PauseMenu).GetMethod("OpenPanel", Any).Invoke(menu, new object[] { journal });
            yield return 0.9f;
            var rows = journal.GetComponentsInChildren<Kneel.UI.MenuItemView>().Where(v => v.name.StartsWith("Entry_")).ToList();
            var headers = journal.GetComponentsInChildren<TMPro.TMP_Text>().Where(t => t.name.StartsWith("Header_")).Select(t => t.text).ToList();
            Check("it lists what was found", rows.Count == found.Length, rows.Count + " rows: " + string.Join(", ", rows.Select(r => r.name)));
            Check("with each level's count", headers.Count == 5 && headers[0].Contains("3 / ") && headers[1].Contains("1 / "), string.Join(" | ", headers));
            var view = journal.GetComponentInChildren<LoreDocumentView>();
            Check("and the first page beside it", view != null && view.Entry != null && view.Entry.id == "L1_02", view != null && view.Entry != null ? view.Entry.id : "none");
            Narrate?.Invoke("The Journal   ·   pause menu   ·   each level's count, every page found");
            Shot("Journal_1");
            yield return 0.1f;
            yield return ReadHold > 0f ? ReadHold : 0.1f;
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(rows[rows.Count - 1].gameObject);
            yield return 0.5f;
            if (ReadHold > 0f)
                yield return ReadHold;
            Check("selecting another shows it", view != null && view.Entry != null && view.Entry.id == "L5_02", view != null && view.Entry != null ? view.Entry.id : "none");
            Shot("Journal_2");
            journal.Back();
            yield return 0.6f;
            typeof(Kneel.UI.PauseMenu).GetMethod("Resume", Any).Invoke(menu, null);
            yield return 0.6f;
            Check("and the game resumes", Time.timeScale == 1f && Kneel.UI.PauseMenu.IsPaused == false, "timeScale " + Time.timeScale);
        }

        // Keeps a page up ReadHold seconds from when it opened, finishing its ink by 70% of that so the whole
        // page shows for the rest.
        private static IEnumerator Hold(LoreReader reader, float shown)
        {
            yield return (Func<bool>)(() => Now - shown >= ReadHold * 0.7f || Document(reader).Revealing == false);
            Document(reader).Complete();
            yield return (Func<bool>)(() => Now - shown >= ReadHold);
        }

        private static LoreDocumentView Document(LoreReader reader) => (LoreDocumentView)typeof(LoreReader).GetField("document", Any).GetValue(reader);

        private static void Place(Vector3 position, Vector3 lookAt)
        {
            Transform root = combat.transform;
            var controller = root.GetComponent<CharacterController>();
            controller.enabled = false;
            Vector3 look = Vector3.ProjectOnPlane(lookAt - position, Vector3.up);
            root.SetPositionAndRotation(position + Vector3.up * 0.05f, look.sqrMagnitude > 0.001f ? Quaternion.LookRotation(look) : root.rotation);
            controller.enabled = true;
        }

        private static void Shot(string name)
        {
            if (TakeShots)
                ScreenCapture.CaptureScreenshot("Temp/Lore_" + name + ".png");
        }

        // --- Harness ---

        private static void Tick()
        {
            if (EditorApplication.isPlaying == false)
            {
                Finish();
                return;
            }

            if (Now < waitUntil)
                return;
            if (waitFor != null)
            {
                if (waitFor() == false && Now < waitForDeadline)
                    return;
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
                    waitUntil = Now + seconds;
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
            if (LoreReader.IsOpen)
                LoreReader.Instance.Close();
            if (savedService != null)
            {
                SaveServices.Current = savedService;
                savedService = null;
            }

            Note("console errors: " + Errors.Count);
            foreach (string error in Errors.Distinct().Take(10))
                Note("  " + error);
            Lines.Insert(0, failures == 0 && Errors.Count == 0 ? "PASS" : "FAIL (" + failures + " checks, " + Errors.Count + " errors)");
            File.WriteAllLines(ResultPath, Lines);
        }

        private static void Check(string what, bool passed, string detail)
        {
            Note((passed ? "ok   " : "FAIL ") + what + (detail.Length > 0 ? ": " + detail : ""));
            if (passed == false)
                failures++;
        }

        private static void Note(string line) => Lines.Add(line);

        private static void OnLog(string message, string stack, LogType type)
        {
            // The run switches the enemies off; a gibbet's ambush still pokes its Footman's agent.
            if (message.Contains("can only be called on an active agent"))
                return;
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                Errors.Add(message);
        }
    }
}
