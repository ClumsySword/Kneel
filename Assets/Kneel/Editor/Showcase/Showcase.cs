using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kneel.Core;
using Kneel.Lore;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Kneel.EditorTools
{
    // A watched run of the 2026-12-15 brief, end to end, with a caption over the Game view saying what's on
    // screen: the roster per level, combat stamina, the shield bash, the Footman's parry, crowds (three and five
    // Footmen, a Brute with two Footmen, two Archers: fighters keep fighting, the extra ones circle), a cold shrine kindled, then the lore: every document in the
    // reader (LoreHold seconds each), the pause menu's Journal, and the level's own fragments read where they lie.
    // Each part is the real playtest (CombatPlaytest, ShrinePlaytest, LorePlaytest), driving the real input
    // handlers; the level reloads between parts so each starts clean. Silent, and the save is never written.
    //
    // Play mode in L3 (it has Footmen, Archers, the Brute, a shrine and seven fragments): Kneel/Showcase/Run.
    // Results, part by part, in Temp/Showcase.txt; captures every few seconds in Temp/Showcase/.
    public static class Showcase
    {
        public const string ResultPath = "Temp/Showcase.txt";
        public const string ShotFolder = "Temp/Showcase";
        public static float LoreHold = 5f;
        public static float ShotEvery = 3f;

        private static readonly List<string> Lines = new List<string>();
        private static readonly Stack<IEnumerator> routines = new Stack<IEnumerator>();
        private static float waitUntil;
        private static Func<bool> waitFor;
        private static float waitForDeadline;
        private static float nextShot;
        private static int shotIndex;
        private static string sceneName;
        private static TMP_Text title;
        private static TMP_Text subtitle;
        private static TMP_Text detail;
        private static GameObject captionRoot;

        private static float Now => Time.unscaledTime;

        [MenuItem("Kneel/Showcase/Run")]
        public static void Begin()
        {
            if (Application.isPlaying == false)
            {
                Debug.LogWarning("Enter Play mode in L3 first.");
                return;
            }

            Lines.Clear();
            sceneName = SceneManager.GetActiveScene().name;
            if (Directory.Exists(ShotFolder))
                Directory.Delete(ShotFolder, true);
            Directory.CreateDirectory(ShotFolder);
            shotIndex = 0;
            BuildCaption();
            routines.Clear();
            routines.Push(Run());
            waitFor = null;
            waitUntil = 0f;
            nextShot = Now + 1f;
            EditorApplication.update += Tick;
        }

        private static IEnumerator Run()
        {
            yield return Section("THE BRIEF, END TO END", "Kneel  ·  2026-12-15", RosterText(), 9f, null, null);

            yield return Section("STAMINA, IN FIGHTS ONLY", "Out of combat Kael sprints as long as he likes",
                "In a fight, swings, blocks and rolls spend stamina and the lantern dims as it runs low; sprinting spends nothing outside one.",
                0f, () => Combat("stamina"), CombatPlaytest.ResultPath);
            yield return Section("THE SHIELD BASH", "No damage, and no chain of staggers",
                "A bash staggers, but the same enemy can't be bash-staggered again for 4 s: no more stagger-locking him to death.",
                0f, () => Combat("bash"), CombatPlaytest.ResultPath);
            yield return Section("THE ASHEN FOOTMAN PARRIES EVERYTHING", "From every side, every blow",
                "Openings: his wind-up, a bash that staggers him (then hits are critical), or Ash (the burning blade, Ashfall).",
                0f, () => Combat("parry"), CombatPlaytest.ResultPath);
            yield return Section("CROWDS", "Three Footmen all fight; then five, and two circle",
                "Once an enemy has decided to fight, it keeps fighting. Only past three on Kael do the rest circle, facing him, until one falls.",
                0f, () => Combat("group"), CombatPlaytest.ResultPath);
            yield return Section("CROWDS", "A Brute and two Footmen: the one without room circles",
                "Three on Kael is the limit (a Brute counts as two). The rest walk a ring round him, facing him, and step in when one falls.",
                0f, () => Combat("brute"), CombatPlaytest.ResultPath);
            yield return Section("CROWDS", "Two Archers",
                "Both shoot; archers keep their distance.",
                0f, () => Combat("archers"), CombatPlaytest.ResultPath);

            yield return Section("SHRINES", "Cold until Kael kindles them from his lantern",
                "Ash and cinders shed when the cursor or Kael comes near. Kindling heals him to full and saves; no kneeling.",
                0f, () => ShrinePlaytest.Begin(), ShrinePlaytest.ResultPath);

            LorePlaytest.ReadHold = LoreHold;
            LorePlaytest.TakeShots = false;
            LorePlaytest.Narrate = line => SetDetail(line);
            LorePlaytest.Gallery = LoreLibrary.All.OrderBy(e => e.level).ThenBy(e => e.order).Select(e => e.id).ToArray();
            yield return Section("LORE", "Every document, as it was written",
                "", 0f, () => Lore("gallery"), LorePlaytest.ResultPath);
            yield return Section("LORE", "The Journal",
                "", 0f, () => Lore("journal"), LorePlaytest.ResultPath);
            yield return Section("LORE", "Where they lie in the Fallow",
                "", 0f, () => Lore("world"), LorePlaytest.ResultPath);
            LorePlaytest.ReadHold = 0f;
            LorePlaytest.TakeShots = true;
            LorePlaytest.Narrate = null;
            LorePlaytest.Gallery = new[] { "L1_02", "L1_04", "L1_06", "L1_07", "L2_02", "L2_04", "L3_01", "L5_02" };

            bool all = Lines.Where(l => l.StartsWith("## ")).All(l => l.Contains(": PASS") || l.Contains(": shown"));
            SetCaption("THAT'S EVERYTHING", all ? "Every part passed" : "Some parts failed: see Temp/Showcase.txt", "");
            yield return 6f;
        }

        // One part: reloads the level (bar the first), shows the caption, starts the playtest and waits for its
        // result file.
        private static IEnumerator Section(string head, string sub, string text, float hold, Action start, string result)
        {
            if (start != null)
            {
                SceneManager.LoadScene(sceneName);
                yield return (Func<bool>)(() => SceneManager.GetActiveScene().isLoaded && UnityEngine.Object.FindAnyObjectByType<PlayerCombat>() != null);
                yield return 2.5f;
            }

            SetCaption(head, sub, text);
            if (start == null)
            {
                yield return hold;
                Lines.Add("## " + head + " · " + sub + ": shown");
                yield break;
            }

            if (File.Exists(result))
                File.Delete(result);
            yield return 1.5f;
            start();
            float began = Now;
            yield return (Func<bool>)(() => File.Exists(result));
            string[] got = File.Exists(result) ? File.ReadAllLines(result) : new[] { "NO RESULT (timed out)" };
            Lines.Add("## " + head + " · " + sub + ": " + got[0] + "  (" + (Now - began).ToString("F0") + " s)");
            Lines.AddRange(got.Skip(1).Select(l => "   " + l));
            yield return 1.5f;
        }

        private static void Combat(string only)
        {
            CombatPlaytest.Only = only;
            CombatPlaytest.Begin();
        }

        private static void Lore(string only)
        {
            LorePlaytest.Only = only;
            LorePlaytest.Begin();
        }

        // Which enemies each level places (instances in the scene, and inside the prefabs it places).
        private static string RosterText()
        {
            var kinds = new Dictionary<string, string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Kneel/Enemies" }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (prefab == null)
                    continue;
                string kind = prefab.GetComponent<AshenFootman>() != null ? "Footman" : prefab.GetComponent<HollowArcher>() != null ? "Archer"
                    : prefab.GetComponent<BlightedBrute>() != null ? "Brute" : prefab.GetComponent<TheFool>() != null ? "Fool" : null;
                if (kind != null)
                    kinds[guid] = kind;
            }

            var lines = new List<string>();
            string[] order = { "Footman", "Archer", "Brute", "Fool" };
            for (int i = 0; i < LevelCatalog.Levels.Count; i++)
            {
                string path = AssetDatabase.FindAssets(LevelCatalog.Levels[i].Scene + " t:Scene").Select(AssetDatabase.GUIDToAssetPath)
                    .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == LevelCatalog.Levels[i].Scene);
                if (path == null)
                    continue;
                var counts = new Dictionary<string, int>();
                foreach (string guid in SourcePrefabs(File.ReadAllText(path)))
                {
                    foreach (string kind in KindsIn(guid, kinds))
                        counts[kind] = counts.TryGetValue(kind, out int n) ? n + 1 : 1;
                }

                string list = string.Join("   ", order.Where(counts.ContainsKey).Select(k => k + " ×" + counts[k]));
                lines.Add($"{LevelCatalog.Levels[i].Numeral}  {LevelCatalog.Levels[i].Name}:   {(list.Length > 0 ? list : "the Master")}");
            }

            return "Each level brings in one new enemy.\n" + string.Join("\n", lines);
        }

        private static IEnumerable<string> SourcePrefabs(string yaml)
        {
            foreach (Match m in Regex.Matches(yaml, @"m_SourcePrefab: \{fileID: \d+, guid: ([0-9a-f]{32})"))
                yield return m.Groups[1].Value;
        }

        // The enemy a placed prefab is, or the enemies inside it (a gibbet with its Footman).
        private static IEnumerable<string> KindsIn(string guid, Dictionary<string, string> kinds)
        {
            if (kinds.TryGetValue(guid, out string kind))
            {
                yield return kind;
                yield break;
            }

            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path) || path.EndsWith(".prefab") == false || path.StartsWith("Assets/Kneel") == false)
                yield break;
            foreach (string inner in SourcePrefabs(File.ReadAllText(path)))
            {
                if (kinds.TryGetValue(inner, out string innerKind))
                    yield return innerKind;
            }
        }

        // --- Caption ---

        private static void BuildCaption()
        {
            if (captionRoot != null)
                UnityEngine.Object.Destroy(captionRoot);
            captionRoot = new GameObject("ShowcaseCaption", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            UnityEngine.Object.DontDestroyOnLoad(captionRoot);
            var canvas = captionRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 600;
            var scaler = captionRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var band = new GameObject("Band", typeof(RectTransform)).AddComponent<Image>();
            band.transform.SetParent(captionRoot.transform, false);
            band.color = new Color(0f, 0f, 0f, 0.72f);
            band.raycastTarget = false;
            var r = band.rectTransform;
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.sizeDelta = new Vector2(0f, 150f);

            var style = Resources.Load<LoreStyle>("LoreStyle");
            title = Label("Title", 34f, new Vector2(0f, -16f), 48f, style != null ? style.titleFont : null, new Color(0.96f, 0.82f, 0.6f));
            title.characterSpacing = 10f;
            subtitle = Label("Subtitle", 26f, new Vector2(0f, -62f), 36f, style != null ? style.bodyFont : null, new Color(0.92f, 0.89f, 0.83f));
            detail = Label("Detail", 21f, new Vector2(0f, -100f), 40f, style != null ? style.bodyFont : null, new Color(0.75f, 0.72f, 0.67f));
            detail.fontStyle = FontStyles.Italic;
        }

        private static TMP_Text Label(string name, float size, Vector2 position, float height, TMP_FontAsset font, Color colour)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(captionRoot.transform, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (font != null)
                text.font = font;
            text.fontSize = size;
            text.color = colour;
            text.alignment = TextAlignmentOptions.Top;
            text.raycastTarget = false;
            var r = text.rectTransform;
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = position;
            r.sizeDelta = new Vector2(-160f, height);
            return text;
        }

        private static void SetCaption(string head, string sub, string text)
        {
            title.text = head;
            subtitle.text = sub;
            SetDetail(text);
        }

        private static void SetDetail(string text)
        {
            // The roster runs to six lines: let the band grow for it.
            int lines = string.IsNullOrEmpty(text) ? 0 : text.Split('\n').Length;
            detail.text = text;
            detail.rectTransform.sizeDelta = new Vector2(-160f, Mathf.Max(40f, lines * 30f));
            ((RectTransform)captionRoot.transform.GetChild(0)).sizeDelta = new Vector2(0f, 110f + Mathf.Max(1, lines) * 30f);
        }

        // --- Harness ---

        private static void Tick()
        {
            if (EditorApplication.isPlaying == false)
            {
                Finish();
                return;
            }

            if (Now >= nextShot)
            {
                ScreenCapture.CaptureScreenshot($"{ShotFolder}/{shotIndex++:000}.png");
                nextShot = Now + ShotEvery;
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
                    Lines.Add("EXCEPTION " + exception);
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
                    // A part can run for minutes (34 pages × the hold).
                    waitForDeadline = Now + 600f;
                }

                return;
            }

            Finish();
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            if (captionRoot != null)
                UnityEngine.Object.Destroy(captionRoot);
            bool all = Lines.Where(l => l.StartsWith("## ")).All(l => l.Contains(": PASS") || l.Contains(": shown"));
            Lines.Insert(0, all ? "PASS" : "FAIL");
            File.WriteAllLines(ResultPath, Lines);
        }
    }
}
