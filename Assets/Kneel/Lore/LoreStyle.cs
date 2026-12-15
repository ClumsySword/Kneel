using TMPro;
using UnityEngine;

namespace Kneel.Lore
{
    // How a found document looks (LoreDocumentView, the reader and the Journal), and the world-side glint.
    // One asset, Resources/LoreStyle.
    [CreateAssetMenu(menuName = "Kneel/Lore Style", fileName = "LoreStyle")]
    public class LoreStyle : ScriptableObject
    {
        [Header("Type")]
        public TMP_FontAsset bodyFont;
        public TMP_FontAsset titleFont;

        [Header("Sheets")]
        // Letters and loose pages.
        public Sprite parchment;
        public Sprite bookPage;
        // A note taken off a body: smaller, stained, scorched.
        public Sprite fieldNote;
        public Sprite scroll;
        // Carvings, gravestones, plinths.
        public Sprite stone;
        // The regiment's banner.
        public Sprite cloth;

        [Header("Ink")]
        public Color ink = new Color(0.17f, 0.11f, 0.07f);
        public Color cutStone = new Color(0.84f, 0.81f, 0.74f);
        public Color thread = new Color(0.86f, 0.72f, 0.42f);
        // Characters a second as the ink comes up, and how many characters each one takes to darken.
        public float revealRate = 95f;
        public float revealSoftness = 14f;

        [Header("World")]
        // The faint glint over an unread fragment.
        public Material glintMaterial;
        public Color glintColor = new Color(1f, 0.86f, 0.6f);
        public float glintInterval = 3.2f;
        public float reach = 1.8f;
    }
}
