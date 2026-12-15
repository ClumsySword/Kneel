using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// A shrine's fire (owner, 2026-12-15): every shrine starts cold, and Kael kindles it from his lantern instead of
// kneeling at it. Cold, the brazier is a few dull coals and a thread of smoke, and the statue sheds ash while the aim
// dot is on it or he's close enough to touch it. Kindled, a spark leaves his lantern, crosses to the brazier, and the
// shrine's own fire (the prefab's flame, embers, motes and lights) catches, flares and settles, with a ring of embers
// thrown off its base. A kindled shrine stays lit (its SaveFlags flag) and flares again when he rests there.
//
// ShrineRest adds this at runtime, so the shrines' scenes need nothing. The art is the L1_CheckpointShrine prefab:
// under ShrineRest itself (L1-L4), or standing apart from its marker (L5), where the nearest one is taken with the
// shrine groups that hold it (L3_Shrine's column).
public class ShrineFire : MonoBehaviour
{
    private ShrineFX fx;
    private Transform art;
    private Transform flamePoint;
    private Vector3 statueTop;
    private Bounds statueBounds;

    private readonly List<Light> lights = new List<Light>();
    private readonly List<float> lightIntensity = new List<float>();
    private readonly List<ParticleSystem> fires = new List<ParticleSystem>();
    private readonly List<float> fireSize = new List<float>();

    private ParticleSystem smoke;
    private ParticleSystem coals;
    private ParticleSystem ash;
    private ParticleSystem cinders;
    private ParticleSystem ring;
    private ParticleSystem burst;
    private Light coalLight;

    // 0..1: how much the shrine is noticing Kael (the aim dot on it, or him in reach).
    private float notice;
    // While the fire catches or flares, lights follow this instead of their burning level.
    private float flareStart = -999f;
    private float flareLength = 1f;
    private float flarePeak = 1f;
    private bool catching;

    public bool Lit { get; private set; }

    public bool HasArt => art != null;

    // When the spark reaches the brazier (or the rest flare starts), in Time.time.
    public float CaughtAt { get; private set; } = -999f;

    public Vector3 FlamePoint => flamePoint != null ? flamePoint.position : transform.position + Vector3.up * 1.6f;

    public static ShrineFire Attach(ShrineRest rest)
    {
        var fire = rest.gameObject.AddComponent<ShrineFire>();
        fire.fx = Resources.Load<ShrineFX>("ShrineFX");
        fire.art = FindArt(rest.transform);
        if (fire.fx == null || fire.art == null)
        {
            Debug.LogWarning("ShrineFire: " + (fire.fx == null ? "no Resources/ShrineFX" : "no shrine art near " + rest.name) + "; the shrine stays as it is.", rest);
            return fire;
        }

        fire.Collect();
        fire.Build();
        return fire;
    }

    private static Transform FindArt(Transform rest)
    {
        if (FindDeep(rest, "BrazierFlame") != null)
            return rest;

        Transform best = null;
        float bestDistance = 5f;
        foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (t.name != "L1_CheckpointShrine")
                continue;
            float d = Vector3.ProjectOnPlane(t.position - rest.position, Vector3.up).magnitude;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = t;
            }
        }

        while (best != null && best.parent != null && best.parent.name.Contains("Shrine"))
            best = best.parent;
        return best;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;
        return null;
    }

    private void Collect()
    {
        foreach (Light light in art.GetComponentsInChildren<Light>(true))
        {
            lights.Add(light);
            lightIntensity.Add(light.intensity);
        }

        foreach (ParticleSystem ps in art.GetComponentsInChildren<ParticleSystem>(true))
        {
            fires.Add(ps);
            fireSize.Add(ps.main.startSizeMultiplier);
        }

        flamePoint = FindDeep(art, "BrazierFlame");
        Transform statue = FindDeep(art, "Statue");
        Renderer statueRenderer = statue != null ? statue.GetComponent<Renderer>() : null;
        statueBounds = statueRenderer != null ? statueRenderer.bounds : new Bounds(art.position + Vector3.up * 1.8f, new Vector3(0.8f, 2.4f, 0.8f));
        statueTop = statueBounds.center + Vector3.up * statueBounds.extents.y * 0.45f;
    }

    // --- Cold, lit, kindling ---

    // Puts the fire straight into one state (loading the level).
    public void SetLit(bool lit)
    {
        Lit = lit;
        catching = false;
        flareStart = -999f;
        if (art == null)
            return;

        for (int i = 0; i < fires.Count; i++)
        {
            ParticleSystem.MainModule main = fires[i].main;
            main.startSizeMultiplier = fireSize[i];
            if (lit)
                fires[i].Play(true);
            else
                fires[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        for (int i = 0; i < lights.Count; i++)
        {
            lights[i].enabled = lit;
            lights[i].intensity = lightIntensity[i];
        }

        SetCold(lit == false);
    }

    private void SetCold(bool cold)
    {
        if (cold)
        {
            smoke.Play();
            coals.Play();
        }
        else
        {
            smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            coals.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        coalLight.enabled = cold;
    }

    // The spark leaves Kael's lantern; the fire catches when it lands.
    public void Kindle(PlayerCombat kael)
    {
        if (art == null || Lit)
            return;
        Lit = true;
        StartCoroutine(KindleRoutine(kael));
    }

    // Resting at a lit shrine: a smaller spark, and the fire lifts and settles.
    public void Flare(PlayerCombat kael)
    {
        if (art == null)
            return;
        StartCoroutine(FlareRoutine(kael));
    }

    private IEnumerator KindleRoutine(PlayerCombat kael)
    {
        PlayerLantern lantern = kael != null ? kael.GetComponentInChildren<PlayerLantern>() : null;
        Vector3 from = lantern != null ? lantern.FlamePosition : (kael != null ? kael.transform.position + Vector3.up * 1f : FlamePoint);
        if (lantern != null)
            lantern.Kindle(FlamePoint, fx.sparkFlight + 0.4f);

        // Hold a beat on the lantern before it lets go.
        yield return new WaitForSeconds(0.15f);
        yield return Spark(lantern, from, fx.sparkFlight, 1f);

        CaughtAt = Time.time;
        catching = true;
        flareStart = Time.time;
        flareLength = fx.catchTime;
        flarePeak = fx.catchFlare;
        SetCold(false);
        for (int i = 0; i < fires.Count; i++)
            fires[i].Play(true);
        for (int i = 0; i < lights.Count; i++)
        {
            lights[i].enabled = true;
            lights[i].intensity = 0f;
        }

        burst.transform.position = FlamePoint;
        burst.Emit(36);
        ring.Emit(fx.ringEmbers);
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.ShrineRest, FlamePoint);
        Camera.main?.GetComponent<PlayerCamera>()?.AddShake(0.12f, 0.25f);

        yield return new WaitForSeconds(fx.catchTime);
        catching = false;
    }

    private IEnumerator FlareRoutine(PlayerCombat kael)
    {
        PlayerLantern lantern = kael != null ? kael.GetComponentInChildren<PlayerLantern>() : null;
        if (lantern != null)
        {
            lantern.Kindle(FlamePoint, 0.6f);
            yield return Spark(lantern, lantern.FlamePosition, fx.sparkFlight * 0.8f, 0.6f);
        }

        CaughtAt = Time.time;
        flareStart = Time.time;
        flareLength = 1.2f;
        flarePeak = fx.restFlare;
        burst.transform.position = FlamePoint;
        burst.Emit(18);
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.ShrineRest, FlamePoint);
    }

    // A single spark flying an arc from the lantern to the brazier, trailing cinders and carrying a pinpoint of light.
    private IEnumerator Spark(PlayerLantern lantern, Vector3 from, float seconds, float size)
    {
        var spark = new GameObject("KindleSpark");
        spark.transform.position = from;
        ParticleSystem trail = NewSystem(spark.transform, "Trail", fx.emberMaterial);
        ParticleSystem.MainModule main = trail.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.25f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f * size, 0.06f * size);
        main.gravityModifier = 0.15f;
        ParticleSystem.EmissionModule emission = trail.emission;
        emission.rateOverDistance = 55f;
        ParticleSystem.ShapeModule shape = trail.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.02f;
        FadeOut(trail, new Color(1f, 0.85f, 0.55f), new Color(0.9f, 0.25f, 0.05f));
        trail.Play();

        var light = spark.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.66f, 0.35f);
        light.intensity = 1.6f * size;
        light.range = 1.6f;
        light.shadows = LightShadows.None;

        Vector3 to = FlamePoint + Vector3.up * 0.1f;
        Vector3 control = (from + to) * 0.5f + Vector3.up * fx.sparkArc;
        float t = 0f;
        while (t < 1f)
        {
            t = Mathf.Min(1f, t + Time.deltaTime / Mathf.Max(0.05f, seconds));
            // Eases in: it leaves the lantern slowly and falls into the brazier.
            float k = t * t * (2f - t) * 0.6f + t * t * 0.4f;
            Vector3 a = Vector3.Lerp(from, control, k);
            Vector3 b = Vector3.Lerp(control, to, k);
            spark.transform.position = Vector3.Lerp(a, b, k);
            light.intensity = 1.6f * size * (0.8f + 0.2f * Mathf.PerlinNoise(Time.time * 18f, 3f));
            yield return null;
        }

        emission.rateOverDistance = 0f;
        light.enabled = false;
        Destroy(spark, 0.6f);
    }

    // --- Each frame: noticing Kael, and the lights through a catch or a flare ---

    private ShrineRest rest;
    private PlayerMovement movement;

    private void Start()
    {
        rest = GetComponent<ShrineRest>();
    }

    private void Update()
    {
        if (art == null)
            return;

        if (movement == null)
            movement = FindAnyObjectByType<PlayerMovement>();
        bool noticed = false;
        if (movement != null)
        {
            Vector3 centre = statueBounds.center;
            float toKael = Vector3.ProjectOnPlane(movement.transform.position - centre, Vector3.up).magnitude;
            float toAim = Vector3.ProjectOnPlane(movement.AimPoint - centre, Vector3.up).magnitude;
            noticed = (rest != null && rest.InReach) || (toKael < fx.noticeRadius && toAim < fx.hoverRadius);
        }

        notice = Mathf.MoveTowards(notice, noticed ? 1f : 0f, Time.deltaTime / (noticed ? 0.35f : 0.8f));

        bool cold = Lit == false;
        ParticleSystem.EmissionModule ashEmission = ash.emission;
        ashEmission.rateOverTime = cold ? fx.ashRate * notice : 0f;
        ParticleSystem.EmissionModule cinderEmission = cinders.emission;
        cinderEmission.rateOverTime = cold ? fx.cinderRate * notice : 0f;
        if (cold)
        {
            // The coals wake a little under his eye: a slow breath, never a glow.
            float breath = 0.5f + 0.5f * Mathf.Sin(Time.time * 2.6f);
            coalLight.intensity = fx.coalIntensity * (1f + notice * (0.6f + 0.8f * breath));
            return;
        }

        float flare = 1f;
        float since = Time.time - flareStart;
        float ramp = 1f;
        if (since >= 0f && since < flareLength)
        {
            float k = since / flareLength;
            // Up fast, over the top, then down to its burning level.
            flare = 1f + (flarePeak - 1f) * Mathf.Sin(Mathf.PI * Mathf.Min(1f, k * 1.25f)) * (1f - k * 0.2f);
            if (catching)
                ramp = Mathf.SmoothStep(0f, 1f, since / 0.3f);
        }

        // A lit shrine lifts a touch when he looks to it.
        flare *= 1f + 0.12f * notice;
        for (int i = 0; i < lights.Count; i++)
            lights[i].intensity = lightIntensity[i] * flare * ramp;

        float sizeScale = catching ? Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, since / 0.6f)) : 1f;
        for (int i = 0; i < fires.Count; i++)
        {
            ParticleSystem.MainModule main = fires[i].main;
            main.startSizeMultiplier = fireSize[i] * sizeScale * Mathf.Lerp(1f, flare, 0.35f);
        }
    }

    // --- The particles ShrineFire adds ---

    private void Build()
    {
        Transform holder = new GameObject("ShrineFire").transform;
        holder.SetParent(art, false);
        holder.position = FlamePoint;

        // The thread of smoke off the dead brazier.
        smoke = NewSystem(holder, "Smoke", fx.smokeMaterial);
        smoke.transform.position = FlamePoint + Vector3.up * 0.05f;
        var main = smoke.main;
        main.maxParticles = 40;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 6.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.12f, 0.25f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.42f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var emission = smoke.emission;
        emission.rateOverTime = 2.2f;
        var shape = smoke.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 5f;
        shape.radius = 0.06f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        var size = smoke.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 3.6f)));
        var colour = smoke.colorOverLifetime;
        colour.enabled = true;
        colour.color = Gradient(new Color(0.36f, 0.34f, 0.33f), new Color(0.3f, 0.29f, 0.29f), 0f, 0.38f, 0.2f, 0f);
        var velocity = smoke.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.03f);
        var noise = smoke.noise;
        noise.enabled = true;
        noise.strength = 0.12f;
        noise.frequency = 0.45f;
        noise.scrollSpeed = 0.2f;

        // A few dull coals spitting in the bowl.
        coals = NewSystem(holder, "Coals", fx.emberMaterial);
        coals.transform.position = FlamePoint;
        main = coals.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.04f, 0.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.04f);
        main.gravityModifier = -0.02f;
        emission = coals.emission;
        emission.rateOverTime = 1.4f;
        shape = coals.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.12f;
        FadeOut(coals, new Color(1f, 0.35f, 0.1f), new Color(0.5f, 0.08f, 0.02f));

        var coalObject = new GameObject("CoalLight");
        coalObject.transform.SetParent(holder, false);
        coalObject.transform.position = FlamePoint + Vector3.up * 0.05f;
        coalLight = coalObject.AddComponent<Light>();
        coalLight.type = LightType.Point;
        coalLight.color = fx.coalColor;
        coalLight.intensity = fx.coalIntensity;
        coalLight.range = fx.coalRange;
        coalLight.shadows = LightShadows.None;

        // Ash off the statue's head and shoulders, drifting down.
        ash = NewSystem(holder, "Ash", fx.ashMaterial);
        ash.transform.position = statueTop;
        main = ash.main;
        main.maxParticles = 160;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.6f, 4f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.12f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.82f, 0.79f, 0.75f), new Color(0.55f, 0.52f, 0.5f));
        main.gravityModifier = 0.025f;
        emission = ash.emission;
        emission.rateOverTime = 0f;
        shape = ash.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(statueBounds.size.x * 0.7f, statueBounds.size.y * 0.35f, statueBounds.size.z * 0.7f);
        colour = ash.colorOverLifetime;
        colour.enabled = true;
        colour.color = Gradient(Color.white, Color.white, 0f, 1f, 0.9f, 0f);
        var drift = ash.velocityOverLifetime;
        drift.enabled = true;
        drift.radial = new ParticleSystem.MinMaxCurve(0.05f, 0.18f);
        noise = ash.noise;
        noise.enabled = true;
        noise.strength = 0.3f;
        noise.frequency = 0.6f;
        var rotation = ash.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-2f, 2f);
        ash.Play();

        // A few warm flecks shed with it, cooling as they fall.
        cinders = NewSystem(holder, "Cinders", fx.emberMaterial);
        cinders.transform.position = statueTop;
        main = cinders.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 1.8f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.05f);
        main.gravityModifier = 0.03f;
        emission = cinders.emission;
        emission.rateOverTime = 0f;
        shape = cinders.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(statueBounds.size.x * 0.6f, statueBounds.size.y * 0.3f, statueBounds.size.z * 0.6f);
        FadeOut(cinders, new Color(1f, 0.6f, 0.25f), new Color(0.4f, 0.06f, 0.02f));
        noise = cinders.noise;
        noise.enabled = true;
        noise.strength = 0.2f;
        noise.frequency = 0.7f;
        cinders.Play();

        // The ring of embers thrown off the shrine's base as it catches, skidding out across the ground.
        ring = NewSystem(holder, "EmberRing", fx.emberMaterial);
        ring.transform.position = new Vector3(statueBounds.center.x, art.position.y + 0.15f, statueBounds.center.z);
        main = ring.main;
        main.maxParticles = 200;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(fx.ringSpeed * 0.7f, fx.ringSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.055f);
        main.gravityModifier = 0.2f;
        emission = ring.emission;
        emission.rateOverTime = 0f;
        shape = ring.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.9f;
        shape.radiusThickness = 0f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        var limit = ring.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 0.3f;
        limit.dampen = 0.08f;
        FadeOut(ring, new Color(1f, 0.75f, 0.4f), new Color(0.6f, 0.1f, 0.02f));

        // Sparks thrown up out of the brazier.
        burst = NewSystem(holder, "Burst", fx.emberMaterial);
        burst.transform.position = FlamePoint;
        main = burst.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.05f);
        main.gravityModifier = 0.35f;
        emission = burst.emission;
        emission.rateOverTime = 0f;
        shape = burst.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 28f;
        shape.radius = 0.1f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        limit = burst.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 0.6f;
        limit.dampen = 0.05f;
        FadeOut(burst, new Color(1f, 0.8f, 0.45f), new Color(0.6f, 0.12f, 0.02f));
    }

    private static ParticleSystem NewSystem(Transform parent, string name, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    private static void FadeOut(ParticleSystem ps, Color start, Color end)
    {
        var colour = ps.colorOverLifetime;
        colour.enabled = true;
        colour.color = Gradient(start, end, 1f, 1f, 0.8f, 0f);
    }

    // Two colours, four alpha keys at 0, 0.15, 0.7 and 1. Over a white start colour (the gradient is the colour).
    private static ParticleSystem.MinMaxGradient Gradient(Color from, Color to, float a0, float a1, float a2, float a3)
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(from, 0f), new GradientColorKey(to, 1f) },
            new[] { new GradientAlphaKey(a0, 0f), new GradientAlphaKey(a1, 0.15f), new GradientAlphaKey(a2, 0.7f), new GradientAlphaKey(a3, 1f) });
        return new ParticleSystem.MinMaxGradient(gradient);
    }
}
