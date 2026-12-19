using System.Collections.Generic;
using System.Linq;
using System.Text;
using Kneel.Lore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Kneel.EditorTools
{
    // Places the found documents (Resources/LoreFragments.json) in the five levels: one `_Lore` root per level
    // scene, holding a `Lore_<id>` object per fragment (a LoreFragment, and the Synty prop it's written in or on,
    // if the level has no thing of its own to carry it). Each is set by an anchor in the level (a landmark, a floor,
    // a body) and an offset from it, then dropped onto whatever is below. Rerunning replaces the `_Lore` root and
    // nothing else, so the scenes' hand edits are safe.
    //
    // Kneel/Lore/Place Fragments In Open Level, or In All Levels. The report (Temp/LorePlacer.txt) gives each one's
    // ground, its distance to the NavMesh (reach is 1.8 m) and to the nearest shrine (kept over 3.5 m, so the two
    // prompts never fight).
    public static class LorePlacer
    {
        private const string RootName = "_Lore";
        private const string ReportPath = "Temp/LorePlacer.txt";

        private static readonly string[] Scenes =
        {
            "Assets/Kneel/Scenes/Levels/L1_BrokenLine_Playable.unity",
            "Assets/Kneel/Scenes/Levels/L2_HollowVillage.unity",
            "Assets/Kneel/Scenes/Levels/L3_FallowFields.unity",
            "Assets/Kneel/Scenes/Levels/L4_BurningGate.unity",
            "Assets/Kneel/Scenes/Levels/L5_ThroneRoom.unity",
        };

        private static readonly Dictionary<string, string> Props = new Dictionary<string, string>
        {
            { "book", "Assets/SyntyStudios/PolygonAdventure/Prefabs/Props/SM_Prop_Book_01.prefab" },
            { "book2", "Assets/SyntyStudios/PolygonAdventure/Prefabs/Props/SM_Prop_Book_02.prefab" },
            { "book3", "Assets/SyntyStudios/PolygonAdventure/Prefabs/Props/SM_Prop_Book_03.prefab" },
            { "scroll", "Assets/SyntyStudios/PolygonAdventure/Prefabs/Props/SM_Prop_Scroll_01.prefab" },
            { "scroll2", "Assets/SyntyStudios/PolygonAdventure/Prefabs/Props/SM_Prop_Scroll_02.prefab" },
            { "paper", "Assets/SyntyStudios/PolygonCity/Prefabs/Props/SM_Prop_Paper_01.prefab" },
            { "paper3", "Assets/SyntyStudios/PolygonCity/Prefabs/Props/SM_Prop_Paper_03.prefab" },
            // Crumpled: notes off bodies, sealed letters.
            { "crumpled", "Assets/SyntyStudios/PolygonCity/Prefabs/Props/SM_Prop_Paper_05.prefab" },
            { "grave", "Assets/SyntyStudios/PolygonKnights/Prefabs/Props/SM_Prop_Gravestone_01.prefab" },
            { "grave2", "Assets/SyntyStudios/PolygonKnights/Prefabs/Props/SM_Prop_Gravestone_02.prefab" },
            { "statuebase", "Assets/SyntyStudios/PolygonKnights/Prefabs/Props/SM_Prop_Statue_Base_01.prefab" },
            { "roadsign", "Assets/SyntyStudios/PolygonAdventure/Prefabs/Props/SM_Prop_RoadSign_01.prefab" },
            // What a carving or a scratched mark is cut into when the level has nothing of its own there.
            { "plinth", "Assets/SyntyStudios/PolygonKnights/Prefabs/Props/SM_Prop_Plinth_01.prefab" },
            { "plank", "Assets/SyntyStudios/PolygonPrototype/Prefabs/Props/SM_Prop_WoodPlank_01.prefab" },
        };

        // The small ones are made a little bigger, so they read from the camera's height (a 40 cm paper is about
        // 40 px on a 1080p screen, and a crumpled one next to a stone is lost).
        private static readonly Dictionary<string, float> PropScale = new Dictionary<string, float>
        {
            { "paper", 1.3f }, { "paper3", 1.3f }, { "crumpled", 1.4f },
            { "scroll", 1.6f }, { "scroll2", 1.6f },
            { "book", 1.2f }, { "book2", 1.2f }, { "book3", 1.2f },
        };

        // How far a prop's underside stands above the surface: flat papers are a single plane, which z-fights with
        // the floor at 0, so they float 2.5 cm; the rest sit 4 mm in.
        private const float FlatLift = 0.025f;
        private const float SolidLift = 0.004f;

        // Props big enough to walk into keep their colliders (on Obstacles); the small ones lose theirs.
        private static readonly HashSet<string> Solid = new HashSet<string> { "grave", "grave2", "statuebase", "roadsign" };

        private struct Spot
        {
            public string id;
            // A transform's exact name in the level (the first found); null for world space. "@name" anchors on the
            // middle of its renderers, at their foot (for geometry baked in world space, whose transform is at the
            // origin).
            public string anchor;
            public Vector3 offset;
            public string prop;
            public float yaw;
            // Height of the prompt and glint above the spot.
            public float prompt;
            // Overrides the style's 1.8 m reach (0 keeps it).
            public float reach;
            // Brought onto the walkable ground (the NavMesh's nearest point) when the spot is off it.
            public bool snap;
            // Overrides the prop's scale (0 keeps PropScale's, or 1).
            public float scale;
            // The anchor itself is what the writing is on (no prop): the fragment names it as its carrier.
            public bool carrier;

            public Spot(string id, string anchor, Vector3 offset, string prop, float yaw = 0f, float prompt = 0.6f, float reach = 0f, bool snap = false, float scale = 0f, bool carrier = false)
            {
                this.scale = scale;
                this.carrier = carrier;
                this.snap = snap;
                this.id = id;
                this.anchor = anchor;
                this.offset = offset;
                this.prop = prop;
                this.yaw = yaw;
                this.prompt = prompt;
                this.reach = reach;
            }
        }

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        // Hidden ones sit off the line Kael walks (behind things, in corners, under the wreck); plain ones in the
        // open, where he can't miss them, beside whatever explains them.
        private static readonly Spot[][] Table =
        {
            // L1: the monastery, then the battlefield up the north road.
            new[]
            {
                // Cut into the back of the altar the relic sits on, away from where he wakes.
                new Spot("L1_01", "@L1_Mon_Altar_Stone", V(0f, 0f, -2.25f), "plinth", 0f, 0.9f, 0f, false, 0.45f),
                // The porter's book, dropped in the passage by the outer door.
                new Spot("L1_02", "@OuterDoor", V(4f, 0f, -3.2f), "book3", 35f),
                // Piers' orders, on the guard who held the inner door.
                new Spot("L1_03", "L1_Mon_Guard", V(1.1f, 0f, 0.4f), "paper", -20f),
                // The Second Foot's colours, fallen outside the monastery.
                new Spot("L1_04", "L1_Lore_FallenBanner", V(0f, 0f, 0f), null, 0f, 0.7f, 0f, false, 0f, true),
                // The company roll, behind an overturned cart off the road.
                new Spot("L1_05", null, V(4.6f, 0f, 182.4f), "crumpled", 70f),
                // The scouts' stone, in the lee of the fallen watchtower.
                new Spot("L1_06", null, V(-0.4f, 0f, 332.7f), "grave2", 160f, 1.0f),
                // Tobin's report, in the ditch beside the north road near its end.
                new Spot("L1_07", null, V(1.5f, 0f, 361.7f), "crumpled", 10f),
            },
            // L2: Wenlow.
            new[]
            {
                // Children's heights, marked on the scorched doorframe.
                new Spot("L2_01", "L2_Lore_ScorchedDoorframe", V(0f, 0f, -4f), null, 0f, 1.3f, 0f, false, 0f, true),
                // The moot's notice, left at the dry well.
                new Spot("L2_02", "Lore_Well", V(0f, 0f, 0f), "paper3", 25f),
                // The letter kept for a carter, behind a house near the edge of the village.
                new Spot("L2_03", "Lot_9_L2_RuinedHouse_B", V(-2f, 0f, -5f), "crumpled", 120f),
                // Bet's lines, by the fallen church's door.
                new Spot("L2_04", null, V(17.3f, 4f, -11.8f), "paper", 60f),
                // The forge's ledger, in a burned house.
                new Spot("L2_05", null, V(-11f, 0f, -49.5f), "book", 15f),
                // Prayers on the back of the crossroads post.
                new Spot("L2_06", "FB_CrossroadsNorth", V(2f, 0f, -4.6f), "roadsign", 200f, 1.2f),
                // The reeve's count, on a body in the alley the debris shut.
                new Spot("L2_07", null, V(-29.1f, 1f, 38f), "crumpled", -40f),
            },
            // L3: the Fallow.
            new[]
            {
                // The writ, in the farmer's room.
                new Spot("L3_01", "Farmer", V(1.2f, 0f, -1.4f), "scroll2", 80f, 0.6f, 0f, true),
                // Sjt. Hesket's orders, at the edge of the mass grave.
                new Spot("L3_02", "GraveCart", V(2.2f, 0f, -3f), "crumpled", 30f),
                // The rag tied to the boundary oak.
                new Spot("L3_03", "BoundaryOak", V(2.4f, 0f, 2.6f), "paper", 40f),
                // The mill's ledger, on the stair up to the door.
                new Spot("L3_04", "MillStair", V(-1.6f, 4f, 5.2f), "book2", 100f),
                // Hamo Wright's stone, at the far edge of the Fallow.
                new Spot("L3_05", "F11 E2 The Fallow", V(9f, 0f, -9f), "grave", 200f, 1.0f),
                // Do not come: dropped on the causeway.
                new Spot("L3_06", "F32 Causeway", V(-0.8f, 0f, -4f), "crumpled", 75f),
                // The sacking on the yard gibbet.
                new Spot("L3_07", "Gibbet_Yard_West", V(0f, 0f, -1.6f), null, 0f, 1.6f, 0f, false, 0f, true),
            },
            // L4: the stronghold.
            new[]
            {
                // Chalk on the coffin lids at the lookout.
                new Spot("L4_01", "Coffins_Lookout", V(1.9f, 0f, 1.4f), null, 0f, 0.9f, 0f, false, 0f, true),
                // The mark the company formed on, cut in the mustering yard.
                new Spot("L4_02", "Rack_Muster_2", V(2.6f, 0f, 0f), "plinth", 0f, 0.8f, 0f, false, 0.4f),
                // Scratched in the last cell.
                new Spot("L4_03", "F05c Cells", V(-5.2f, 0f, 3.6f), "plank", 20f, 0.5f, 0f, true, 0.5f),
                // The tribunal's roll, at the foot of the gallows.
                new Spot("L4_04", "Gallows", V(0f, 0f, -7.6f), "scroll", 20f, 0.6f, 0f, true),
                // The scout's book, in the gatehouse's east tower.
                new Spot("L4_05", null, V(47f, 0f, -22.5f), "book3", 140f, 0.6f),
                // The letter from below ground, in the crypt.
                new Spot("L4_06", "Crypt", V(0f, 0f, 0f), "paper", 10f),
                // The infirmary register, on a pew in the garth.
                new Spot("L4_07", "Pew_Garth_1", V(0f, 0f, 0f), "book", 95f),
                // The standing order, on the upper court among the kneeling.
                new Spot("L4_08", "Court_Kneeler_2", V(-1.5f, 0f, -2f), "paper3", -15f),
            },
            // L5: the throne room.
            new[]
            {
                // The order of the household, left in the nave.
                new Spot("L5_01", null, V(48.5f, 0f, 300f), "scroll2", 30f),
                // What is left of the statue, at the stair.
                new Spot("L5_02", null, V(43.5f, 0f, 364f), "statuebase", 20f, 1.3f, 2.4f),
                // The confessor's book, in the Master's chapel.
                new Spot("L5_03", null, V(37f, 0f, 306.5f), "book3", 60f),
                // In the cupbearer's sleeve, behind the burned tapestry.
                new Spot("L5_04", "D2_Tapestry", V(-0.8f, 0f, -2.4f), "crumpled", 90f),
                // The north gate's book, at the foot of the stair.
                new Spot("L5_05", null, V(64.5f, 0f, 363f), "book", 200f),
            },
        };

        [MenuItem("Kneel/Lore/Place Fragments In Open Level")]
        public static void PlaceInOpenLevel()
        {
            Scene scene = SceneManager.GetActiveScene();
            int level = System.Array.IndexOf(Scenes, scene.path);
            if (level < 0)
            {
                Debug.LogWarning("Open one of the five level scenes first.");
                return;
            }

            var report = new StringBuilder();
            Place(scene, level, report);
            System.IO.File.WriteAllText(ReportPath, report.ToString());
            Debug.Log(report.ToString());
        }

        [MenuItem("Kneel/Lore/Place Fragments In All Levels")]
        public static void PlaceInAllLevels()
        {
            if (Application.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            string open = SceneManager.GetActiveScene().path;
            var report = new StringBuilder();
            for (int i = 0; i < Scenes.Length; i++)
            {
                Scene scene = EditorSceneManager.OpenScene(Scenes[i]);
                Place(scene, i, report);
                EditorSceneManager.SaveScene(scene);
            }

            if (string.IsNullOrEmpty(open) == false)
                EditorSceneManager.OpenScene(open);
            System.IO.File.WriteAllText(ReportPath, report.ToString());
            Debug.Log(report.ToString());
        }

        private static void Place(Scene scene, int level, StringBuilder report)
        {
            report.AppendLine("== L" + (level + 1) + "  " + scene.path);
            foreach (GameObject old in scene.GetRootGameObjects().Where(g => g.name == RootName).ToList())
                Object.DestroyImmediate(old);
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            Vector3[] shrines = Object.FindObjectsByType<ShrineRest>(FindObjectsInactive.Include)
                .Where(s => s.gameObject.scene == scene).Select(s => s.transform.position).ToArray();

            foreach (Spot spot in Table[level])
            {
                LoreEntry entry = LoreLibrary.Get(spot.id);
                if (entry == null)
                {
                    report.AppendLine("  " + spot.id + ": NOT IN THE FRAGMENTS");
                    continue;
                }

                bool bounds = spot.anchor != null && spot.anchor.StartsWith("@");
                Transform anchor = spot.anchor != null ? Find(scene, bounds ? spot.anchor.Substring(1) : spot.anchor) : null;
                if (spot.anchor != null && anchor == null)
                {
                    report.AppendLine("  " + spot.id + ": NO ANCHOR '" + spot.anchor + "'");
                    continue;
                }

                Vector3 position = (anchor != null ? bounds ? Foot(anchor) : anchor.position : Vector3.zero) + spot.offset;
                string ground = Ground(ref position, root.transform);
                if (spot.snap && NavMesh.SamplePosition(position, out NavMeshHit near, 8f, NavMesh.AllAreas)
                    && Vector3.ProjectOnPlane(near.position - position, Vector3.up).magnitude > 1f)
                {
                    position = near.position + Vector3.ProjectOnPlane(position - near.position, Vector3.up).normalized * 0.6f;
                    ground = Ground(ref position, root.transform) + " (snapped)";
                }

                var go = new GameObject("Lore_" + spot.id);
                go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, spot.yaw, 0f));
                var fragment = go.AddComponent<LoreFragment>();
                fragment.id = spot.id;
                fragment.promptOffset = new Vector3(0f, spot.prompt, 0f);
                fragment.reachOverride = spot.reach;
                if (spot.prop != null)
                    AddProp(go.transform, spot.prop, spot.scale > 0f ? spot.scale : PropScale.TryGetValue(spot.prop, out float scale) ? scale : 1f);
                else if (spot.carrier && anchor != null)
                    fragment.carrier = anchor.gameObject;

                bool onNav = NavMesh.SamplePosition(position, out NavMeshHit hit, 3f, NavMesh.AllAreas);
                float navFlat = onNav ? Vector3.ProjectOnPlane(hit.position - position, Vector3.up).magnitude : -1f;
                float shrine = shrines.Length > 0 ? shrines.Min(s => Vector3.Distance(s, position)) : 999f;
                string warn = (onNav && navFlat > 1.4f ? "  << FAR FROM NAVMESH" : "") + (shrine < 3.5f ? "  << NEAR A SHRINE" : "");
                report.AppendLine($"  {spot.id} {entry.visibility,-6} {(spot.prop ?? "-"),-10} at {position:F1} ground {ground}, navmesh {(onNav ? navFlat.ToString("F2") + " m" : "none")}, shrine {shrine:F1} m{warn}");
            }

            EditorSceneManager.MarkSceneDirty(scene);
        }

        // The first transform in the scene with this exact name.
        private static Transform Find(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == name)
                        return t;
                }
            }

            return null;
        }

        private static Vector3 Foot(Transform t)
        {
            Renderer[] renderers = t.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
                return t.position;
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers)
                b.Encapsulate(r.bounds);
            return new Vector3(b.center.x, b.min.y, b.center.z);
        }

        // Drops the spot onto the first solid surface below a point a little above it (not the lore itself, and not
        // invisible boundary caps).
        private static string Ground(ref Vector3 position, Transform lore)
        {
            Vector3 from = position + Vector3.up * 1.6f;
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToArray();
            foreach (RaycastHit h in hits)
            {
                if (h.collider.transform.IsChildOf(lore) || h.collider.gameObject.layer == 2 || h.collider.GetComponentInParent<CharacterController>() != null)
                    continue;
                // Unseen helpers (camera blockers, caps) unless they're the walkable floor itself.
                bool seen = h.collider.GetComponentInChildren<Renderer>() != null || (h.collider.transform.parent != null && h.collider.transform.parent.GetComponent<Renderer>() != null);
                if (seen == false && h.collider.gameObject.layer != LayerMask.NameToLayer("Ground"))
                    continue;
                position.y = h.point.y;
                return h.collider.name + " (" + LayerMask.LayerToName(h.collider.gameObject.layer) + ")";
            }

            return "NONE";
        }

        private static void AddProp(Transform parent, string key, float scale)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Props[key]);
            var prop = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            prop.transform.localPosition = Vector3.zero;
            prop.transform.localRotation = Quaternion.identity;
            prop.transform.localScale = Vector3.one * scale;
            PrefabUtility.UnpackPrefabInstance(prop, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            bool solid = Solid.Contains(key);
            foreach (Collider c in prop.GetComponentsInChildren<Collider>())
            {
                if (solid)
                    c.gameObject.layer = LayerMask.NameToLayer("Obstacles");
                else
                    Object.DestroyImmediate(c);
            }

            foreach (Renderer r in prop.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = solid ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;

            // Lay it on the surface by its underside, not its pivot: the crumpled paper's mesh hangs 4-17 cm below
            // its origin (it sank into the ground), and a flat paper is one plane that z-fights with the floor.
            Renderer[] renderers = prop.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                Bounds b = renderers[0].bounds;
                foreach (Renderer r in renderers)
                    b.Encapsulate(r.bounds);
                float lift = b.size.y < 0.03f ? FlatLift : SolidLift;
                prop.transform.position += Vector3.up * (parent.position.y + lift - b.min.y);
            }
        }
    }
}
