using TMPro;
using UnityEngine;

namespace Kneel.Lore
{
    // How a found document looks (LoreDocumentView, the reader and the Journal), and the world-side sparkle over an unread fragment.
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
        // The glint over an unread fragment (additive).
        public Material glintMaterial;
        public Color glintColor = new Color(1f, 0.86f, 0.6f);
        public float glintInterval = 1.8f;
        public float glintSize = 0.24f;
        [Header("World: the drifting motes")]
        // Alpha-blended, not additive, so the specks, pool and column still show on a pale floor where added light
        // disappears. Falls back to the glint material when empty.
        public Material moteMaterial;
        // A steady stream of embers rising off every unread fragment, so it reads from the camera's height as
        // something to walk to. HDR so the level's bloom picks them up. Zero rate turns them off.
        public float moteRate = 9f;
        public float moteSize = 0.2f;
        public float moteRise = 0.45f;
        public float moteLifetime = 2.4f;
        public float moteBrightness = 2.4f;
        // A pool of warm light on the ground under it that slowly breathes: a different shape from the level's own
        // drifting ash, so it reads at a glance. Radius in metres, strength is the peak alpha (zero turns it off).
        public float poolRadius = 0.9f;
        public float poolStrength = 0.5f;
        public float poolPeriod = 2.4f;
        // A thin column of light standing on it, seen from any side: the part that reads from the far end of the
        // screen. Height and width in metres; strength is the peak alpha (zero turns it off).
        public float beamHeight = 1.7f;
        public float beamWidth = 0.35f;
        public float beamStrength = 0.45f;
        public float reach = 1.8f;
    }
}
