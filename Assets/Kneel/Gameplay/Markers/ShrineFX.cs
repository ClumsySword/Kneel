using UnityEngine;

// Materials and timing for the shrines' fire (ShrineFire). One asset, Resources/ShrineFX, shared by every shrine,
// since the shrines are placed in scenes their owners keep and ShrineFire is added to them at runtime.
[CreateAssetMenu(menuName = "Kneel/Shrine FX", fileName = "ShrineFX")]
public class ShrineFX : ScriptableObject
{
    [Header("Materials")]
    // Alpha-blended flakes: the cold shrine shedding ash.
    public Material ashMaterial;
    // Alpha-blended: the thread of smoke off the dead brazier.
    public Material smokeMaterial;
    // Additive: coals, cinders, the spark and the ember ring.
    public Material emberMaterial;

    [Header("Cold")]
    // The coals' light in the dead brazier: small and dull, so the shrine is findable in the dark but plainly out.
    public Color coalColor = new Color(1f, 0.3f, 0.1f);
    public float coalIntensity = 0.35f;
    public float coalRange = 1.1f;

    [Header("Notice")]
    // The shrine sheds ash (cold) or its flame lifts (lit) while the aim dot is this close to it...
    public float hoverRadius = 2.4f;
    // ...and Kael is this close, or whenever he's within reach to rest.
    public float noticeRadius = 14f;
    // Flakes a second at full notice.
    public float ashRate = 18f;
    public float cinderRate = 4f;

    [Header("Kindling")]
    // Kael stands at the shrine this long while it catches (he can't act; he turns to it).
    public float kindleHold = 1.3f;
    // Resting at a shrine that's already lit.
    public float restHold = 0.7f;
    // The spark's flight from his lantern to the brazier.
    public float sparkFlight = 0.5f;
    public float sparkArc = 1.1f;
    // How long the fire takes to settle after catching, and how far over its burning level it flares first.
    public float catchTime = 1.8f;
    public float catchFlare = 1.9f;
    // A rest at a lit shrine flares it this much.
    public float restFlare = 1.35f;
    public int ringEmbers = 70;
    public float ringSpeed = 4.5f;
}
