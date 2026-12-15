using UnityEngine;

// A ring of glowing ember on the floor (owner, 2026-11-15: "a ring of glowing ember, like how the ember of the cursor is
// glowing"; then: "not a circle of dots ... a circle with the lines drawing up, in the same style as the ember from the
// cursor"). Two lines draw round from the side facing him and meet opposite as the strike lands, so the ring is also the
// timer. Each line is a hot ember core in a soft glow band, both flickering like the cursor's ember, with its sparks
// and embers (its material) rising off the drawn part. Where the Commands' fire will strike (it follows Kael, then
// locks) and each strike of the Gather's rain. At the lock it burns hotter; Release lets it go out.
//
// It is also the Command's dodge cue, readable with the sound off (owner, 2026-12-15: "a better visual cue ... so you can
// dodge it without sound"). The last second before the lock is a countdown: the ring pulses faster and brighter, a
// second ring closes in from its edge and reaches the centre as it locks, and the floor inside fills with light. The
// lock itself is unmistakable: the ring flashes white-hot, a shockwave runs out from it, the whole circle floods, and a
// pillar of fire-light stands over it (the Commands only) until the bolt lands. The strike comes `lockLead` later.
public class EmberRing : MonoBehaviour
{
    private const int Points = 64;
    private const float CoreWidth = 0.09f;
    private const float GlowWidth = 0.5f;

    // The countdown before the lock, the closing ring, the shockwave and the pillar's height.
    private const float Warn = 1f;
    private const float ShockTime = 0.28f;
    private const float PillarHeight = 14f;
    private const int CircleSegments = 56;
    private static readonly Color FlashColour = new Color(1f, 0.93f, 0.75f);

    // The cursor ember's colours: its core (1, 0.55, 0.18) and its halo (1, 0.3, 0.06).
    private static readonly Color CoreColour = new Color(1f, 0.55f, 0.18f);
    private static readonly Color HotColour = new Color(1f, 0.72f, 0.38f);
    private static readonly Color GlowColour = new Color(1f, 0.3f, 0.06f);

    private static Material coreMaterial;
    private static Material glowMaterial;
    private static Material discMaterial;
    private static Material pillarMaterial;
    private static Mesh flatQuad;
    private static Mesh pillarMesh;

    private readonly LineRenderer[] cores = new LineRenderer[2];
    private readonly LineRenderer[] glows = new LineRenderer[2];
    private ParticleSystem sparks;
    private ParticleSystem embers;
    private float radius;
    private float started;
    private float duration;
    private Vector3 startDirection = Vector3.forward;
    private float lockedAt = -1f;
    private float released = -1f;
    private float seed;
    private float[] wander;
    private float lockTime;
    private float pulsePhase;
    private LineRenderer inner;
    private LineRenderer shock;
    private Material disc;
    private Material pillar;
    private Light flare;

    public bool Locked => lockedAt >= 0f;

    public Vector3 Origin => transform.position;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        coreMaterial = null;
        glowMaterial = null;
        discMaterial = null;
        pillarMaterial = null;
        flatQuad = null;
        pillarMesh = null;
    }

    // A ring of `radius` at `at`, drawing round from the side facing `from` over `duration` seconds. The owner locks it
    // `lockLead` seconds before the strike; the countdown cues run up to that moment. `pillar`: the column of light that
    // stands over it from the lock (the Commands, not each strike of the rain).
    public static EmberRing Spawn(Material emberMaterial, Vector3 at, Vector3 from, float radius, float duration, float lockLead = 0.3f, bool pillar = true)
    {
        var go = new GameObject("EmberRing");
        go.transform.position = Floor(at);
        var ring = go.AddComponent<EmberRing>();
        ring.radius = radius;
        ring.started = Time.time;
        ring.duration = Mathf.Max(duration, 0.1f);
        ring.lockTime = ring.started + ring.duration - Mathf.Clamp(lockLead, 0.05f, ring.duration);
        ring.seed = Random.value * 100f;
        Vector3 toward = from - at;
        toward.y = 0f;
        if (toward.sqrMagnitude > 0.01f)
            ring.startDirection = toward.normalized;

        // A little unevenness round the ring, as a burning line has.
        ring.wander = new float[Points + 1];
        for (int i = 0; i <= Points; i++)
            ring.wander[i] = (Mathf.PerlinNoise(ring.seed, i * 0.35f) - 0.5f) * 0.08f;

        EnsureMaterials();
        for (int side = 0; side < 2; side++)
        {
            ring.glows[side] = Line(go.transform, "Glow", glowMaterial, GlowWidth);
            ring.cores[side] = Line(go.transform, "Core", coreMaterial, CoreWidth);
        }

        ring.inner = ClosedLine(go.transform, "Closing", coreMaterial, 0.075f);
        ring.shock = ClosedLine(go.transform, "Shockwave", coreMaterial, 0.16f);
        ring.disc = Disc(go.transform, radius);
        if (pillar)
            ring.pillar = Pillar(go.transform, radius);

        float around = Mathf.PI * 2f * radius;
        ring.sparks = Rising(go.transform, "Sparks", emberMaterial, radius, new Color(1f, 0.45f, 0.12f, 1f), new Vector2(0.025f, 0.045f), new Vector2(0.7f, 1.2f), around * 4f, 0.4f, 0.9f);
        ring.embers = Rising(go.transform, "Embers", emberMaterial, radius, new Color(1f, 0.3f, 0.05f, 1f), new Vector2(0.014f, 0.022f), new Vector2(1.4f, 2.2f), around * 2.5f, 0.3f, 0.7f);
        ring.LateUpdate();
        return ring;
    }

    private static void EnsureMaterials()
    {
        if (coreMaterial != null && glowMaterial != null)
            return;
        // A soft band across the line's width (v): bright down the middle, fading to nothing at both edges.
        var band = new Texture2D(4, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 64; y++)
        {
            float v = (y + 0.5f) / 64f * 2f - 1f;
            float a = Mathf.Exp(-v * v * 4.5f) * Mathf.Clamp01((1f - Mathf.Abs(v)) * 6f);
            for (int x = 0; x < 4; x++)
                band.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }

        band.Apply();
        coreMaterial = Additive(band, Color.white);
        glowMaterial = Additive(band, Color.white);
    }

    private static Material Additive(Texture2D texture, Color colour)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
        m.SetInt("_ZWrite", 0);
        m.renderQueue = 3001;
        m.SetTexture("_BaseMap", texture);
        m.SetColor("_BaseColor", colour);
        return m;
    }

    private static LineRenderer Line(Transform parent, string name, Material material, float width)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.rotation = Quaternion.LookRotation(Vector3.down);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.alignment = LineAlignment.TransformZ;
        line.textureMode = LineTextureMode.Stretch;
        line.widthMultiplier = width;
        line.numCapVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = material;
        // The drawing end tapers like a line still burning its way round.
        line.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.9f, 1f), new Keyframe(1f, 0.35f));
        line.positionCount = 0;
        return line;
    }

    // The cursor ember's sparks or embers, rising off the ring and staying where they rose.
    private static ParticleSystem Rising(Transform parent, string name, Material material, float radius, Color colour, Vector2 size, Vector2 life, float rate, float rise, float riseMax)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.05f;
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startColor = colour;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.CeilToInt(rate * life.y * 2.5f) + 8;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius;
        shape.radiusThickness = 0f;
        shape.arc = 360f;
        ParticleSystem.VelocityOverLifetimeModule velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        velocity.y = new ParticleSystem.MinMaxCurve(rise, riseMax);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.25f;
        noise.frequency = 0.8f;
        ParticleSystem.ColorOverLifetimeModule fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        ps.Play();
        return ps;
    }

    // A closed circle of constant width (the closing ring, the shockwave); empty until it's drawn.
    private static LineRenderer ClosedLine(Transform parent, string name, Material material, float width)
    {
        LineRenderer line = Line(parent, name, material, width);
        line.loop = true;
        line.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
        return line;
    }

    private static void DrawCircle(LineRenderer line, Vector3 centre, float r)
    {
        line.positionCount = CircleSegments;
        for (int i = 0; i < CircleSegments; i++)
        {
            float a = i / (float)CircleSegments * Mathf.PI * 2f;
            line.SetPosition(i, centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r);
        }
    }

    // A soft disc of light on the floor, filling the circle the fire will strike.
    private static Material Disc(Transform parent, float radius)
    {
        if (discMaterial == null)
        {
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    float dx = (x + 0.5f) / 32f - 1f, dy = (y + 0.5f) / 32f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    // Brighter toward the edge than the middle, so the circle reads as a lit area, with a clean rim.
                    float a = Mathf.Lerp(0.55f, 1f, d) * Mathf.Clamp01((1f - d) * 7f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            tex.Apply();
            discMaterial = Additive(tex, Color.white);
        }

        if (flatQuad == null)
        {
            flatQuad = new Mesh { name = "RingFlatQuad" };
            flatQuad.vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f) };
            flatQuad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            flatQuad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            flatQuad.RecalculateBounds();
        }

        var go = new GameObject("Disc");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.035f;
        go.transform.localScale = new Vector3(radius, 1f, radius);
        go.AddComponent<MeshFilter>().sharedMesh = flatQuad;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var instance = new Material(discMaterial);
        renderer.sharedMaterial = instance;
        instance.SetColor("_BaseColor", Color.black);
        return instance;
    }

    // A tall open cylinder of fire-light over the ring, brightest at the floor and gone by the top.
    private static Material Pillar(Transform parent, float radius)
    {
        if (pillarMaterial == null)
        {
            var tex = new Texture2D(2, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++)
            {
                float v = (y + 0.5f) / 64f;
                float a = Mathf.Pow(1f - v, 1.7f);
                for (int x = 0; x < 2; x++)
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }

            tex.Apply();
            pillarMaterial = Additive(tex, Color.white);
            pillarMaterial.SetFloat("_Cull", 0f);
        }

        if (pillarMesh == null)
        {
            const int n = 28;
            var verts = new Vector3[(n + 1) * 2];
            var uvs = new Vector2[(n + 1) * 2];
            var tris = new int[n * 6];
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                verts[i * 2] = dir;
                verts[i * 2 + 1] = dir + Vector3.up;
                uvs[i * 2] = new Vector2(i / (float)n, 0f);
                uvs[i * 2 + 1] = new Vector2(i / (float)n, 1f);
                if (i < n)
                {
                    int b = i * 2;
                    int t = i * 6;
                    tris[t] = b; tris[t + 1] = b + 1; tris[t + 2] = b + 2;
                    tris[t + 3] = b + 2; tris[t + 4] = b + 1; tris[t + 5] = b + 3;
                }
            }

            pillarMesh = new Mesh { name = "RingPillar", vertices = verts, uv = uvs, triangles = tris };
            pillarMesh.RecalculateBounds();
        }

        var go = new GameObject("Pillar");
        go.transform.SetParent(parent, false);
        go.transform.localScale = new Vector3(radius, PillarHeight, radius);
        go.AddComponent<MeshFilter>().sharedMesh = pillarMesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var instance = new Material(pillarMaterial);
        renderer.sharedMaterial = instance;
        instance.SetColor("_BaseColor", Color.black);
        return instance;
    }

    private static Vector3 Floor(Vector3 at)
    {
        if (Physics.Raycast(at + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 5f, LayerMask.GetMask("Default", "Ground"), QueryTriggerInteraction.Ignore))
            return hit.point;
        return at;
    }

    // The countdown's disc and pillar each have their own material instance (the colour is set per ring).
    private void OnDestroy()
    {
        if (disc != null)
            Destroy(disc);
        if (pillar != null)
            Destroy(pillar);
    }

    // While it follows: the ring's centre (ignored once locked).
    public void Aim(Vector3 at)
    {
        if (Locked == false)
            transform.position = new Vector3(at.x, transform.position.y, at.z);
    }

    // It stops where it is and burns hotter: the fire lands here.
    public void Lock()
    {
        if (Locked == false)
            lockedAt = Time.time;
    }

    // The fire has landed (or the spell was cut short): it stops and goes out.
    public void Release()
    {
        if (released >= 0f)
            return;
        released = Time.time;
        foreach (ParticleSystem ps in new[] { sparks, embers })
            if (ps != null)
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Destroy(gameObject, 2.5f);
    }

    private void LateUpdate()
    {
        float now = Time.time;
        // How far round it has drawn: eased out, closing as the strike lands.
        float p = Mathf.Clamp01((now - started) / duration);
        float drawn = 1f - (1f - p) * (1f - p);
        float hot = Locked ? Mathf.Clamp01((now - lockedAt) / 0.08f) : 0f;
        // The countdown: 0 until a second before the lock, 1 at it (a short ring starts it as it appears).
        float warnWindow = Mathf.Max(0.2f, Mathf.Min(Warn, lockTime - started));
        float warn = Locked ? 1f : Mathf.Clamp01(1f - (lockTime - now) / warnWindow);
        float ease = warn * warn;
        if (Locked == false)
            pulsePhase += Mathf.Lerp(2.5f, 11f, warn) * Mathf.PI * 2f * Time.deltaTime;
        float beat = Locked ? 0f : (0.5f + 0.5f * Mathf.Sin(pulsePhase)) * ease;
        float fade = released >= 0f ? Mathf.Clamp01(1f - (now - released) / 0.35f) : 1f;
        // The cursor ember's flicker (its light wavers by 35% at 6 Hz), a little gentler on a line.
        float flicker = 1f + 0.22f * (Mathf.PerlinNoise(seed, now * 6f) * 2f - 1f);

        // Hotter as the lock nears, white-hot at it; each beat of the countdown brightens the whole ring.
        Color core = Color.Lerp(Color.Lerp(CoreColour, HotColour, ease * 0.6f), FlashColour, hot) * (0.95f * flicker * fade * (1f + 0.8f * beat));
        Color glow = GlowColour * (Mathf.Lerp(0.2f, 0.32f, hot) * flicker * fade * (1f + 1.4f * beat + 1.2f * hot));
        core.a = 1f;
        glow.a = 1f;
        Vector3 centre = transform.position + Vector3.up * 0.045f;
        int count = Mathf.Max(2, Mathf.CeilToInt(Points * 0.5f * drawn) + 1);
        for (int side = 0; side < 2; side++)
        {
            float dir = side == 0 ? 1f : -1f;
            LineRenderer c = cores[side], g = glows[side];
            c.positionCount = count;
            g.positionCount = count;
            for (int i = 0; i < count; i++)
            {
                float t = Mathf.Min(i / (Points * 0.5f), drawn);
                float angle = dir * t * 180f;
                int w = Mathf.Clamp(Mathf.RoundToInt(side == 0 ? t * Points * 0.5f : Points - t * Points * 0.5f), 0, Points);
                Vector3 p3 = centre + Quaternion.AngleAxis(angle, Vector3.up) * startDirection * (radius + wander[w]);
                c.SetPosition(i, p3 + Vector3.up * 0.003f);
                g.SetPosition(i, p3);
            }

            c.startColor = c.endColor = core;
            g.startColor = g.endColor = glow;
            c.widthMultiplier = CoreWidth * Mathf.Lerp(1f, 1.35f, hot) * (1f + 0.35f * beat);
            g.widthMultiplier = GlowWidth * Mathf.Lerp(1f, 1.2f, hot) * (1f + 0.3f * beat);
        }

        DrawCountdown(centre, now, warn, ease, hot, fade, flicker);

        // Sparks and embers off the drawn part (more once it burns hot).
        float around = Mathf.PI * 2f * radius;
        if (released < 0f)
        {
            ParticleSystem.EmissionModule se = sparks.emission;
            se.rateOverTime = around * 4f * drawn * Mathf.Lerp(1f, 2.2f, hot);
            ParticleSystem.EmissionModule ee = embers.emission;
            ee.rateOverTime = around * 2.5f * drawn;
        }
    }

    // The cues that make the lock readable without sound: the ring closing in, the floor filling, the shockwave, the
    // pillar and the flare.
    private void DrawCountdown(Vector3 centre, float now, float warn, float ease, float hot, float fade, float flicker)
    {
        bool gone = released >= 0f;

        // A second ring closes in from the edge and reaches the centre as the ring locks.
        if (Locked == false && warn > 0.02f && gone == false)
        {
            DrawCircle(inner, centre + Vector3.up * 0.004f, radius * Mathf.Lerp(0.97f, 0.08f, warn));
            Color c = Color.Lerp(CoreColour, HotColour, warn) * (0.35f + 0.9f * warn);
            c.a = 1f;
            inner.startColor = inner.endColor = c;
        }
        else
        {
            inner.positionCount = 0;
        }

        // The shockwave: one ring thrown outward from the lock.
        float s = Locked ? (now - lockedAt) / ShockTime : 2f;
        if (s >= 0f && s < 1f)
        {
            DrawCircle(shock, centre + Vector3.up * 0.005f, radius * (1f + 0.6f * (1f - (1f - s) * (1f - s))));
            Color c = FlashColour * ((1f - s) * 1.1f * fade);
            c.a = 1f;
            shock.startColor = shock.endColor = c;
            shock.widthMultiplier = Mathf.Lerp(0.2f, 0.06f, s);
        }
        else
        {
            shock.positionCount = 0;
        }

        // The floor fills with light as the lock nears, and floods at it.
        float fill = Locked ? Mathf.Lerp(0.5f, 0.3f, Mathf.Clamp01((now - lockedAt) / 0.3f)) * (1f + 0.5f * hot * Mathf.Clamp01(1f - (now - lockedAt) / 0.1f))
            : 0.03f + 0.17f * ease;
        Color d = Color.Lerp(GlowColour, HotColour, Locked ? 0.7f : 0.2f) * (fill * flicker * fade);
        d.a = 1f;
        disc.SetColor("_BaseColor", d);

        // The pillar: a faint heat over the ring for the last half second, then a column of fire-light from the lock.
        if (pillar != null)
        {
            float p = Locked ? Mathf.Clamp01((now - lockedAt) / 0.07f) * 0.5f : 0.1f * Mathf.Clamp01((warn - 0.5f) * 2f);
            Color pc = Color.Lerp(GlowColour, HotColour, Locked ? 0.8f : 0.3f) * (p * flicker * fade);
            pc.a = 1f;
            pillar.SetColor("_BaseColor", pc);
        }

        // A warm flare over the ring at the lock, so the circle and everything near it are lit even in the dark hall.
        if (Locked && flare == null && gone == false)
        {
            var go = new GameObject("LockFlare");
            go.transform.SetParent(transform, false);
            go.transform.position = centre + Vector3.up * 1.4f;
            flare = go.AddComponent<Light>();
            flare.type = LightType.Point;
            flare.color = new Color(1f, 0.5f, 0.18f);
            flare.range = Mathf.Max(6f, radius * 4f);
            flare.shadows = LightShadows.None;
            HallActors.LightBosses(flare);
        }

        if (flare != null)
            flare.intensity = (Locked ? 7f : 0f) * flicker * fade;
    }
}
