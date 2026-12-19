using System;
using System.Collections.Generic;
using System.Linq;
using Kneel.Core;
using UnityEngine;

namespace Kneel.Lore
{
    // One found document (Obsidian 02-Design/Story/Lore Fragments.md is the source; Kneel/Lore/Import Fragments
    // From Vault copies it into Resources/LoreFragments.json, keeping each fragment's `place`).
    [Serializable]
    public class LoreEntry
    {
        public string id;
        public int level;
        public int order;
        public string title;
        // What it is in the story: inscription, journal, order, letter, epitaph...
        public string form;
        // What it is in the world, and so what it's written on: book, page, sealed_letter, corpse_note, scroll,
        // carving, gravestone, plinth, banner.
        public string prop;
        // How it's written: ink, scrawl, print, carved.
        public string hand;
        public string author;
        public string body;
        // "plain" or "hidden": where it's placed, not how it reads.
        public string visibility;
        // The reader's "found at" line.
        public string place;

        public bool IsCut => hand == "carved" || prop == "carving" || prop == "gravestone" || prop == "plinth";
    }

    // The fragments, and which ones Kael has found (SaveFlags "Lore.<id>", so the dev tools' flag sandbox and the
    // tests' stand-in saves cover them like every other story flag).
    public static class LoreLibrary
    {
        public const string FlagPrefix = "Lore.";

        [Serializable]
        private class File
        {
            public LoreEntry[] fragments;
        }

        private static LoreEntry[] all;
        private static Dictionary<string, LoreEntry> byId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            all = null;
            byId = null;
        }

        public static IReadOnlyList<LoreEntry> All
        {
            get
            {
                Load();
                return all;
            }
        }

        public static LoreEntry Get(string id)
        {
            Load();
            return id != null && byId.TryGetValue(id, out LoreEntry entry) ? entry : null;
        }

        public static IEnumerable<LoreEntry> ForLevel(int level) => All.Where(e => e.level == level).OrderBy(e => e.order);

        public static bool IsFound(string id) => SaveFlags.Has(FlagPrefix + id);

        public static void MarkFound(string id) => SaveFlags.Set(FlagPrefix + id);

        public static int FoundCount(int level) => ForLevel(level).Count(e => IsFound(e.id));

        private static void Load()
        {
            if (all != null)
                return;
            var asset = Resources.Load<TextAsset>("LoreFragments");
            all = asset != null ? JsonUtility.FromJson<File>(asset.text).fragments ?? new LoreEntry[0] : new LoreEntry[0];
            byId = all.ToDictionary(e => e.id);
        }
    }
}
