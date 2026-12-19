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
    // Checks of the found documents, in Play mode in a level: "visible" looks at each one in the level's camera
    // (an object of its own, rendering, on screen, not hidden); "gallery" opens the reader on one of each kind of
    // sheet and captures it (Temp/Lore_<id>.png); "world" walks up to each of the open level's LoreFragments, reads it
    // through the real Interact handler, and checks that the world stops and starts again, that it's marked found,
    // and that every one stands on the NavMesh in reach of where Kael can stand. The save is an in-memory stand-in
    // for the run, and it's silent. Results go to Temp/LorePlaytest.txt.
    public static class LorePlaytest
    {
        public const string ResultPath = "Temp/LorePlaytest.txt";
        public static string Only = "";
        public static bool TakeShots = true;
        // For `visible`: switch every fragment's sparkle off, so two runs can be diffed to see what the sparkle adds.
        public static bool SparkleOff;
        // The gallery's documents: each sheet and hand.
        // For a watched run (the showcase): how long each page stays up, in seconds (0: just long enough to
        // check it), and a line describing what's on screen.
        public static float ReadHold = 0f;
        public static Action<string> Narrate;
        public static string[] Gallery = { "L1_02", "L1_04", "L1_05", "L1_06", "L1_07", "L2_02", "L2_04", "L3_01", "L5_02" };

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
        // Where Kael stood when the run began: the walks start here.
        private static Vector3 runStart;
        // The layers his body collides with, as the flood fill used them.
        private static int bodyMask = ~0;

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
            runStart = combat.transform.position;
            foreach (Enemy enemy in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Exclude))
                enemy.gameObject.SetActive(false);
            Check("the fragments load", LoreLibrary.All.Count == 34, LoreLibrary.All.Count + " fragments");
            if (Wants("gallery"))
                yield return GalleryRun();
            if (Wants("sheets"))
                yield return Sheets();
            if (Wants("visible"))
                yield return Visible();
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

        // Every fragment on its sheet: the text fits at a readable size, and no letter lands on a hole, a burnt edge or
        // anything else the sheet's art has taken away (the pixels under each letter are read from the PNG).
        private static IEnumerator Sheets()
        {
            Note("== sheets");
            LoreReader reader = LoreReader.Ensure();
            var pixels = new Dictionary<string, Texture2D>();
            foreach (LoreEntry entry in LoreLibrary.All)
            {
                reader.Show(entry);
                yield return 0.15f;
                LoreDocumentView view = Document(reader);
                view.Complete();
                var body = (TMPro.TMP_Text)typeof(LoreDocumentView).GetField("body", Any).GetValue(view);
                var sheet = (UnityEngine.UI.Image)typeof(LoreDocumentView).GetField("sheet", Any).GetValue(view);
                var sheetRect = (RectTransform)typeof(LoreDocumentView).GetField("sheetRect", Any).GetValue(view);
                body.ForceMeshUpdate();
                string path = AssetDatabase.GetAssetPath(sheet.sprite.texture);
                if (pixels.TryGetValue(path, out Texture2D texture) == false)
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    texture.LoadImage(File.ReadAllBytes(path));
                    pixels[path] = texture;
                }

                // The sheet's usual brightness, to tell a charred patch from paper.
                var lums = new List<float>();
                for (int i = 0; i < 400; i++)
                    lums.Add(texture.GetPixel((int)(texture.width * (0.2f + 0.6f * Hash(i * 2))), (int)(texture.height * (0.2f + 0.6f * Hash(i * 2 + 1)))).grayscale);
                lums.Sort();
                float typical = lums[lums.Count / 2];

                Rect rect = sheetRect.rect;
                int letters = 0, holes = 0, dark = 0;
                TMPro.TMP_TextInfo info = body.textInfo;
                for (int i = 0; i < info.characterCount; i++)
                {
                    TMPro.TMP_CharacterInfo c = info.characterInfo[i];
                    if (c.isVisible == false)
                        continue;
                    letters++;
                    Vector3 a = sheetRect.InverseTransformPoint(body.transform.TransformPoint(c.bottomLeft));
                    Vector3 b = sheetRect.InverseTransformPoint(body.transform.TransformPoint(c.topRight));
                    bool hole = false, burnt = false;
                    foreach (Vector2 p in new[] { new Vector2(a.x, a.y), new Vector2(b.x, b.y), new Vector2(a.x, b.y), new Vector2(b.x, a.y), new Vector2((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f) })
                    {
                        float u = (p.x - rect.xMin) / rect.width, v = (p.y - rect.yMin) / rect.height;
                        if (u < 0f || u > 1f || v < 0f || v > 1f)
                        {
                            hole = true;
                            break;
                        }

                        Color px = texture.GetPixelBilinear(u, v);
                        if (px.a < 0.9f)
                            hole = true;
                        else if (px.grayscale < typical * 0.6f)
                            burnt = true;
                    }

                    if (hole)
                        holes++;
                    else if (burnt)
                        dark++;
                }

                Check(entry.id + " on its sheet (" + entry.prop + ")", body.isTextTruncated == false && body.fontSize >= 22f && holes == 0 && dark <= letters / 30,
                    "font " + body.fontSize.ToString("F1") + (body.isTextTruncated ? ", TRUNCATED" : "") + ", " + holes + " of " + letters + " letters over a hole, " + dark + " over a dark patch (a crack, a char)");
                reader.Close();
                yield return 0.1f;
            }
        }

        private static float Hash(int n)
        {
            unchecked
            {
                uint h = (uint)n * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        // Whether each fragment can be seen in play: it has an object of its own (a prop, not just a glint and a
        // prompt), the object's material renders, it's a few pixels big at least, and nothing seen stands between the
        // camera and it. Kael stands where he would to read it, drawn out so he can't cover it; the picture
        // (Temp/Lore_Seen_<id>.png) shows the object, and the object's screen box is written beside each result as
        // "box x,y,w,h" in fractions of that picture (y from the top).
        private static IEnumerator Visible()
        {
            Note("== visible");
            var found = UnityEngine.Object.FindObjectsByType<LoreFragment>(FindObjectsInactive.Exclude).OrderBy(f => f.id).ToList();
            if (SparkleOff)
            {
                foreach (LoreFragment f in found)
                {
                    foreach (ParticleSystem ps in f.GetComponentsInChildren<ParticleSystem>(true))
                        ps.gameObject.SetActive(false);
                }
            }
            Camera cam = Camera.main;
            // Kael stands where he would to read it, but is drawn out of the picture so he can't cover it.
            Renderer[] body = combat.GetComponentsInChildren<Renderer>().Where(r => r is ParticleSystemRenderer == false && r.enabled).ToArray();
            foreach (LoreFragment fragment in found)
            {
                Vector3 at = fragment.transform.position;
                Vector3 stand = StandFor(fragment, cam, out _, out _);
                Place(stand, at);
                yield return 0.5f;
                // The follow camera eases to him: wait until it has held still for 30 frames.
                Vector3 last = cam.transform.position;
                int lastFrame = Time.frameCount, steady = 0;
                yield return (Func<bool>)(() =>
                {
                    if (Time.frameCount == lastFrame)
                        return false;
                    lastFrame = Time.frameCount;
                    steady = (cam.transform.position - last).sqrMagnitude < 1e-8f ? steady + 1 : 0;
                    last = cam.transform.position;
                    return steady >= 30;
                });
                yield return 0.1f;

                // Its own prop, or the level's object it's written on.
                Transform owner = fragment.transform;
                var renderers = fragment.GetComponentsInChildren<Renderer>().Where(r => r is ParticleSystemRenderer == false && r.enabled).ToList();
                if (renderers.Count == 0 && fragment.carrier != null)
                {
                    owner = fragment.carrier.transform;
                    renderers = owner.GetComponentsInChildren<Renderer>().Where(r => r is ParticleSystemRenderer == false && r.enabled).ToList();
                }
                string why = null;
                string box = "";
                if (renderers.Count == 0)
                {
                    why = "no object: only a glint and a prompt";
                    Vector3 v = cam.WorldToViewportPoint(at + Vector3.up * 0.2f);
                    box = $"box {v.x - 0.02f:F4},{1f - v.y - 0.03f:F4},0.0400,0.0600";
                }
                else
                {
                    Bounds b = renderers[0].bounds;
                    foreach (Renderer r in renderers)
                        b.Encapsulate(r.bounds);
                    if (renderers.Any(r => r.sharedMaterial == null || r.sharedMaterial.shader == null || r.sharedMaterial.shader.isSupported == false || r.sharedMaterial.shader.name.Contains("InternalError")))
                        why = "its material doesn't render";
                    // Viewport fractions (0-1, y from the bottom), and the size in pixels of a 1080p frame.
                    Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        Vector3 s = cam.WorldToViewportPoint(corner);
                        min = Vector2.Min(min, s);
                        max = Vector2.Max(max, s);
                    }

                    float width = (max.x - min.x) * 1920f, height = (max.y - min.y) * 1080f;
                    box = $"box {min.x:F4},{1f - max.y:F4},{max.x - min.x:F4},{max.y - min.y:F4}";
                    if (why == null && Mathf.Max(width, height) < 14f)
                        why = "only " + Mathf.Max(width, height).ToString("F0") + " px on screen";
                    Vector3 eye = cam.transform.position;
                    // A carrier can be big (a gibbet, a row of coffins): look at the spot the writing is, not the middle.
                    Vector3 to = (owner == fragment.transform ? b.center : at + Vector3.up * 0.3f) - eye;
                    if (why == null)
                    {
                        // Scenery that hides Kael from the camera turns see-through (OcclusionFade), so whatever
                        // stands on the line to him doesn't hide a fragment he's standing beside either.
                        Vector3 chest = combat.transform.position + Vector3.up;
                        var fades = new HashSet<Collider>(Physics.RaycastAll(eye, (chest - eye).normalized, (chest - eye).magnitude, ~0, QueryTriggerInteraction.Ignore).Select(h => h.collider));
                        foreach (RaycastHit hit in Physics.RaycastAll(eye, to.normalized, to.magnitude - 0.1f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                        {
                            Collider c = hit.collider;
                            if (c.transform.IsChildOf(owner) || c.gameObject.layer == 2 || c.GetComponentInParent<CharacterController>() != null)
                                continue;
                            if (c.gameObject.layer == LayerMask.NameToLayer(OcclusionFade.ProbeLayer) || fades.Contains(c))
                                continue;
                            if (c.GetComponentInChildren<Renderer>() == null && (c.transform.parent == null || c.transform.parent.GetComponent<Renderer>() == null))
                                continue;
                            why = "hidden behind " + c.name;
                            break;
                        }
                    }
                }

                foreach (Renderer r in body)
                    r.enabled = false;
                yield return 0.1f;
                Shot("Seen_" + fragment.id);
                // The capture is taken at the end of the frame: stay put until it has been.
                yield return 0.25f;
                foreach (Renderer r in body)
                    r.enabled = true;
                Check(fragment.id + " can be seen", why == null, (why ?? (owner == fragment.transform ? "an object of its own" : "written on " + owner.name)) + (box.Length > 0 ? "; " + box : "") + "; Kael at " + stand.ToString("F1"));
            }
        }

        // Where Kael can stand to read a fragment: the nearest NavMesh, or (in the throne room's nave and stair,
        // which have none) the floor beside it. For the picture, a step short of it on the camera's side (so the prop
        // shows past him), if that still stands on the NavMesh within reach.
        private static Vector3 StandFor(LoreFragment fragment, Camera cam, out bool reachable, out string how)
        {
            Vector3 at = fragment.transform.position;
            bool onNav = UnityEngine.AI.NavMesh.SamplePosition(at, out UnityEngine.AI.NavMeshHit hit, 1.6f, UnityEngine.AI.NavMesh.AllAreas);
            Vector3 stand = onNav ? hit.position : at;
            Vector3 toward = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (onNav && UnityEngine.AI.NavMesh.SamplePosition(at - toward * 1.3f, out UnityEngine.AI.NavMeshHit near, 0.5f, UnityEngine.AI.NavMesh.AllAreas)
                && Vector3.ProjectOnPlane(near.position - at, Vector3.up).magnitude < 1.6f)
                stand = near.position;
            reachable = onNav;
            how = onNav ? "navmesh " + Vector3.Distance(hit.position, at).ToString("F2") + " m off" : "";
            if (onNav == false && UnityEngine.AI.NavMesh.SamplePosition(at, out hit, 20f, UnityEngine.AI.NavMesh.AllAreas) == false)
            {
                // No NavMesh anywhere near: stand on the floor a step from it, away from the camera.
                Vector3 back = Vector3.ProjectOnPlane(at - cam.transform.position, Vector3.up).normalized;
                Vector3 probe = at + back * 0.9f + Vector3.up * 1.5f;
                reachable = Physics.Raycast(probe, Vector3.down, out RaycastHit floor, 3f, ~0, QueryTriggerInteraction.Ignore) && floor.normal.y > 0.7f;
                stand = reachable ? floor.point : at;
                how = "no navmesh here, floor " + reachable;
            }

            return stand;
        }

        // The flood fill with the level's progression gates open: each gate's collider is a child called "Blocker"
        // (OneTimeGate, the portcullis grid, L3's gates), and they open as the level goes on, so a part of the level
        // behind one is still somewhere he gets to. Boundary walls and everything else stay shut.
        private static IEnumerator Flood(List<Vector3> seeds, List<Vector3> wanted, float reach, List<Vector3> nodes, Action<string> report)
        {
            var gates = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude).Where(c => c.enabled && c.name == "Blocker").ToList();
            foreach (Collider gate in gates)
                gate.enabled = false;
            try
            {
                yield return FloodFill(seeds, wanted, reach, nodes, line => report(line + ", " + gates.Count + " gates taken as open"));
            }
            finally
            {
                foreach (Collider gate in gates)
                {
                    if (gate != null)
                        gate.enabled = true;
                }
            }
        }

        // Everywhere Kael's capsule can physically walk to from where the run began, found by flood fill in 0.5 m
        // steps: each step is a capsule sweep against every collider (the unseen boundary walls, closed gates and
        // props included), then a ground probe that must be a walkable slope within a step up or a short drop. No
        // NavMesh: the enemies' NavMesh differs from where the player can go (other agent types, carved gates, and
        // none at all in the throne room's nave). Stops early once every wanted spot has been reached.
        private static IEnumerator FloodFill(List<Vector3> seeds, List<Vector3> wanted, float reach, List<Vector3> nodes, Action<string> report)
        {
            const float cell = 0.5f, radius = 0.2f, height = 1.95f, stepUp = 0.3f, maxRise = 0.55f, maxDrop = 0.8f, bucket = 1.2f;
            // What his body collides with: the physics layer matrix for the Player layer (the FadeProbe meshes and
            // the like don't stop him), not the player or the enemies.
            int mask = 0;
            for (int layer = 0; layer < 32; layer++)
            {
                if (Physics.GetIgnoreLayerCollision(9, layer) == false && layer != 9 && layer != 8)
                    mask |= 1 << layer;
            }

            int solid = mask;
            bodyMask = mask;
            Vector3 up = Vector3.up;
            var seen = new HashSet<long>();
            var queue = new Queue<Vector3>();
            long Key(Vector3 p) => ((long)(Mathf.RoundToInt(p.x / cell) + 100000) << 40) ^ ((long)(Mathf.RoundToInt(p.z / cell) + 100000) << 20) ^ (long)(Mathf.FloorToInt(p.y / bucket) + 1000);

            foreach (Vector3 seed in seeds)
            {
                if (Physics.Raycast(seed + up * 0.6f, Vector3.down, out RaycastHit first, 3f, solid, QueryTriggerInteraction.Ignore) && seen.Add(Key(first.point)))
                    queue.Enqueue(first.point);
            }

            if (queue.Count == 0)
            {
                report("none of the " + seeds.Count + " starting places has a floor under it");
                yield break;
            }

            var open = new HashSet<int>(Enumerable.Range(0, wanted.Count));
            int expanded = 0;
            Vector3[] dirs = new Vector3[8];
            for (int i = 0; i < 8; i++)
                dirs[i] = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;

            while (queue.Count > 0 && open.Count > 0 && nodes.Count < 700000)
            {
                Vector3 p = queue.Dequeue();
                nodes.Add(p);
                foreach (int w in open.ToList())
                {
                    if (Flat(p, wanted[w]) <= reach && Mathf.Abs(p.y - wanted[w].y) < 2.5f)
                        open.Remove(w);
                }

                foreach (Vector3 d in dirs)
                {
                    float step = cell * (Mathf.Abs(d.x) > 0.1f && Mathf.Abs(d.z) > 0.1f ? 1.414f : 1f);
                    Vector3 low = p + up * (radius + stepUp), high = p + up * (height - radius);
                    // Only a wall-like hit stops him: a rising slope also meets the lifted capsule, and is floor (judged below).
                    bool wall = false;
                    foreach (RaycastHit hit in Physics.CapsuleCastAll(low, high, radius, d, step, mask, QueryTriggerInteraction.Ignore))
                    {
                        if (hit.normal.y < 0.7f)
                        {
                            wall = true;
                            break;
                        }
                    }

                    if (wall)
                        continue;
                    Vector3 target = p + d * step;
                    if (Physics.Raycast(target + up * (maxRise + 0.05f), Vector3.down, out RaycastHit ground, maxRise + 0.05f + maxDrop, solid, QueryTriggerInteraction.Ignore) == false)
                        continue;
                    if (ground.normal.y < 0.7f || ground.point.y - p.y > maxRise)
                        continue;
                    // Room to stand there.
                    Vector3 feet = ground.point;
                    if (Physics.CheckCapsule(feet + up * (radius + 0.05f), feet + up * (height - radius), radius * 0.9f, mask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (seen.Add(Key(feet)))
                        queue.Enqueue(feet);
                }

                if (++expanded % 2500 == 0)
                    yield return 0f;
            }

            report(nodes.Count + " places reached" + (queue.Count == 0 ? " (all of it)" : ""));
        }

        private static long CellKey(Vector3 p) => ((long)(Mathf.RoundToInt(p.x / 0.5f) + 100000) << 20) ^ (long)(Mathf.RoundToInt(p.z / 0.5f) + 100000);

        private static float Flat(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

        private static IEnumerator World()
        {
            Note("== world");
            var found = UnityEngine.Object.FindObjectsByType<LoreFragment>(FindObjectsInactive.Exclude).OrderBy(f => f.id).ToList();
            int level = LevelCatalog.IndexOf(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name) + 1;
            var expected = LoreLibrary.ForLevel(level).Select(e => e.id).ToList();
            Check("every fragment of the level is placed once", expected.All(id => found.Count(f => f.id == id) == 1) && found.Count == expected.Count,
                found.Count + " placed: " + string.Join(", ", found.Select(f => f.id)) + "; missing " + string.Join(", ", expected.Where(id => found.All(f => f.id != id))));
            LoreReader reader = LoreReader.Ensure();
            // Which of them his real body can walk up to, from where he starts.
            var nodes = new List<Vector3>();
            string flooded = "";
            float styleReach = Resources.Load<LoreStyle>("LoreStyle").reach;
            float WalkReach(LoreFragment f) => (f.reachOverride > 0f ? f.reachOverride : styleReach) - 0.1f;
            // Starting places: where Kael is, the shrines, the exit, and the enemies' posts. Gates that open as the
            // level goes on (blockers, curtains, the key grille) split it, and each part holds one of these; a spot
            // outside all of them is out of bounds.
            var seeds = new List<Vector3> { runStart };
            seeds.AddRange(UnityEngine.Object.FindObjectsByType<ShrineRest>(FindObjectsInactive.Include).Select(x => x.transform.position));
            seeds.AddRange(UnityEngine.Object.FindObjectsByType<Kneel.Core.LevelExit>(FindObjectsInactive.Include).Select(x => x.transform.position));
            seeds.AddRange(UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Include).Select(x => x.transform.position));
            yield return Flood(seeds, found.Select(f => f.transform.position).ToList(), found.Min(WalkReach), nodes, line => flooded = line);
            Note("flood fill from " + seeds.Count + " places (Kael at " + runStart.ToString("F0") + "): " + flooded);
            // Cells with a clear metre of floor all round them: where a fragment could be moved to, if it isn't reachable.
            var cells = new HashSet<long>(nodes.Select(n => CellKey(n)));
            var roomy = nodes.Where(n =>
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        if (cells.Contains(CellKey(n + new Vector3(dx * 0.5f, 0f, dz * 0.5f))) == false)
                            return false;
                    }
                }

                return true;
            }).ToList();
            foreach (LoreFragment fragment in found)
            {
                Vector3 target = fragment.transform.position;
                float best = float.MaxValue;
                Vector3 nearest = Vector3.zero;
                foreach (Vector3 n in nodes)
                {
                    if (Mathf.Abs(n.y - target.y) >= 2.5f)
                        continue;
                    float d = Flat(n, target);
                    if (d < best)
                    {
                        best = d;
                        nearest = n;
                    }
                }

                bool walks = best <= WalkReach(fragment);
                string blocker = "";
                if (walks == false)
                {
                    Vector3 spot = roomy.Where(n => Mathf.Abs(n.y - target.y) < 2.5f).OrderBy(n => Flat(n, target)).FirstOrDefault();
                    blocker = ", move it to about " + spot.ToString("F1");
                }

                if (walks == false && best < float.MaxValue)
                {
                    // What stands between the closest place he can reach and it.
                    Vector3 toward = Vector3.ProjectOnPlane(target - nearest, Vector3.up);
                    RaycastHit stop = Physics.CapsuleCastAll(nearest + Vector3.up * 0.5f, nearest + Vector3.up * 1.75f, 0.2f, toward.normalized, toward.magnitude, bodyMask, QueryTriggerInteraction.Ignore)
                        .Where(h => h.normal.y < 0.7f).OrderBy(h => h.distance).FirstOrDefault();
                    if (stop.collider != null)
                        blocker += ". Blocked by " + stop.collider.name + " (layer " + LayerMask.LayerToName(stop.collider.gameObject.layer) + ") " + stop.distance.ToString("F1") + " m on";
                    else
                        blocker += ". Nothing in the way, so the ground gives out (a drop, a slope, or no floor)";
                }

                Check(fragment.id + " can be walked to from the start", walks,
                    best == float.MaxValue ? "nothing walkable within 2.5 m of its height" : walks ? "he can stand " + best.ToString("F1") + " m from it"
                        : "the closest he can get is " + best.ToString("F1") + " m, at " + nearest.ToString("F0") + " (reach is " + (WalkReach(fragment) + 0.1f).ToString("F1") + ")" + blocker);
            }

            foreach (LoreFragment fragment in found)
            {
                Vector3 at = fragment.transform.position;
                Vector3 stand = StandFor(fragment, Camera.main, out bool reachable, out string how);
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
            // Statics outlive Play mode here: a switch left on would hide the sparkle from every later run.
            SparkleOff = false;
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
