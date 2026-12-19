using UnityEngine;

namespace Kneel.Lore
{
    // A document in the world (a book, a page, a letter on a body, words cut in stone): Interact in reach reads it
    // (LoreReader). Until it has been read it marks itself: a steady drift of embers rising off it and a brighter
    // glint every second or two, so a page lying on the floor reads from the camera as something to walk to. Both
    // stop once it is read. The prop is the object's own mesh; this only marks it.
    public class LoreFragment : MonoBehaviour
    {
        // LoreLibrary id ("L1_03").
        public string id;
        // Where the prompt and the glint sit, local to this object.
        public Vector3 promptOffset = new Vector3(0f, 0.6f, 0f);
        // Overrides LoreStyle.reach when above zero (a stone read from the path, a body in a ditch).
        public float reachOverride = 0f;
        // The level's own object the writing is on (the fallen banner, the doorframe, the gibbet, the coffins), for a
        // fragment with no prop of its own. Playtest checks that it, or the prop, is there to be seen.
        public GameObject carrier;

        private ParticleSystem glint;
        private ParticleSystem motes;
        private ParticleSystem pool;
        private ParticleSystem beam;
        private float nextGlint;
        private float nextCheck;
        private bool quiet;
        private LoreStyle style;

        public LoreEntry Entry => LoreLibrary.Get(id);

        public Vector3 PromptPoint => transform.TransformPoint(promptOffset);

        public bool Found => LoreLibrary.IsFound(id);

        private void OnEnable() => LoreReader.Register(this);

        private void OnDisable() => LoreReader.Unregister(this);

        private void Start()
        {
            if (Entry == null)
                Debug.LogWarning("LoreFragment " + name + ": no fragment '" + id + "' in Resources/LoreFragments.", this);
            style = Resources.Load<LoreStyle>("LoreStyle");
            BuildGlint();
            BuildMotes();
            BuildPool();
            BuildBeam();
            nextGlint = Time.time + Random.Range(0.5f, 2.5f);
        }

        public void MarkRead() => LoreLibrary.MarkFound(id);

        private void Update()
        {
            // Found reads the save, so it's asked twice a second at most, never every frame.
            if (quiet || Time.time < nextCheck)
                return;
            nextCheck = Time.time + 0.5f;
            if (Found)
            {
                // Read: the embers stop (the ones in the air finish their life) and it stays quiet for good.
                quiet = true;
                foreach (ParticleSystem system in new[] { motes, pool, beam })
                {
                    if (system != null)
                        system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                }
                return;
            }
            if (glint == null || Time.time < nextGlint)
                return;
            float interval = style != null ? style.glintInterval : 3f;
            glint.transform.position = PromptPoint - Vector3.up * (promptOffset.y * 0.75f) + Random.insideUnitSphere * 0.08f;
            glint.Emit(1);
            nextGlint = Time.time + interval * Random.Range(0.7f, 1.3f);
        }

        private void BuildGlint()
        {
            if (style == null || style.glintMaterial == null)
                return;
            var go = new GameObject("Glint");
            go.transform.SetParent(transform, false);
            glint = go.AddComponent<ParticleSystem>();
            glint.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = glint.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 0.7f;
            main.startSpeed = 0f;
            main.startSize = style.glintSize;
            main.startColor = style.glintColor * 2.5f;
            main.maxParticles = 4;
            var emission = glint.emission;
            emission.rateOverTime = 0f;
            var shape = glint.shape;
            shape.enabled = false;
            // A quick swell and fade: a catch of light, not a lamp.
            var size = glint.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.1f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0f)));
            var colour = glint.colorOverLifetime;
            colour.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
            colour.color = gradient;
            var rotation = glint.rotationOverLifetime;
            rotation.enabled = true;
            rotation.z = 1.5f;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = style.glintMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            glint.Play();
        }

        // Embers lifting off the writing: a steady stream in a small box over the prop (or the spot, for a carried
        // fragment), swaying a little, fading in and out. Local-space size only; nothing here lights the level.
        private void BuildMotes()
        {
            if (style == null || style.glintMaterial == null || style.moteRate <= 0f || Found)
                return;
            Material moteMaterial = style.moteMaterial != null ? style.moteMaterial : style.glintMaterial;
            float radius = 0.3f;
            var go = new GameObject("Motes");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * 0.05f;
            motes = go.AddComponent<ParticleSystem>();
            motes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = motes.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(style.moteLifetime * 0.7f, style.moteLifetime * 1.2f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(style.moteSize * 0.5f, style.moteSize);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.62f, 0.18f) * style.moteBrightness, new Color(1f, 0.82f, 0.38f) * style.moteBrightness);
            main.maxParticles = 40;
            var emission = motes.emission;
            emission.rateOverTime = style.moteRate;
            var shape = motes.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(radius * 2f, 0.05f, radius * 2f);
            var velocity = motes.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
            velocity.y = new ParticleSystem.MinMaxCurve(style.moteRise * 0.6f, style.moteRise * 1.3f);
            var noise = motes.noise;
            noise.enabled = true;
            noise.strength = 0.12f;
            noise.frequency = 0.6f;
            var size = motes.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.2f, 1f), new Keyframe(1f, 0f)));
            var colour = motes.colorOverLifetime;
            colour.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.75f, 0.5f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            colour.color = gradient;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = moteMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            motes.Play();
        }

        // The breathing pool on the ground: one big soft disc at a time, swelling in and out, lying flat.
        private void BuildPool()
        {
            if (style == null || style.glintMaterial == null || style.poolStrength <= 0f || Found)
                return;
            var go = new GameObject("Pool");
            go.transform.SetParent(transform, false);
            // Down on the floor under the prop, whatever the prop's own pivot height.
            go.transform.localPosition = Vector3.up * 0.04f;
            pool = go.AddComponent<ParticleSystem>();
            pool.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = pool.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = style.poolPeriod;
            main.startSpeed = 0f;
            main.startSize = style.poolRadius * 2f;
            main.startColor = new Color(1f, 0.72f, 0.28f, 1f);
            main.maxParticles = 3;
            var emission = pool.emission;
            emission.rateOverTime = 1f / Mathf.Max(0.5f, style.poolPeriod * 0.8f);
            var shape = pool.shape;
            shape.enabled = false;
            var size = pool.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(1f, 1f)));
            var colour = pool.colorOverLifetime;
            colour.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(style.poolStrength, 0.4f), new GradientAlphaKey(0f, 1f) });
            colour.color = gradient;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = style.moteMaterial != null ? style.moteMaterial : style.glintMaterial;
            renderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            pool.Play();
        }

        // The column: one tall soft particle at a time, standing on the prop, always facing the camera but never
        // leaning, breathing in step with the pool.
        private void BuildBeam()
        {
            if (style == null || style.glintMaterial == null || style.beamStrength <= 0f || Found)
                return;
            var go = new GameObject("Beam");
            go.transform.SetParent(transform, false);
            // The particle is centred on its position, so lift it by half its height to stand it on the writing.
            go.transform.localPosition = Vector3.up * (0.05f + style.beamHeight * 0.5f);
            beam = go.AddComponent<ParticleSystem>();
            beam.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = beam.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = style.poolPeriod;
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.startSizeX = style.beamWidth;
            main.startSizeY = style.beamHeight;
            main.startSizeZ = style.beamWidth;
            main.startColor = new Color(1f, 0.78f, 0.38f, 1f);
            main.maxParticles = 3;
            var emission = beam.emission;
            emission.rateOverTime = 1f / Mathf.Max(0.5f, style.poolPeriod * 0.8f);
            var shape = beam.shape;
            shape.enabled = false;
            var colour = beam.colorOverLifetime;
            colour.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(style.beamStrength, 0.4f), new GradientAlphaKey(0f, 1f) });
            colour.color = gradient;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = style.moteMaterial != null ? style.moteMaterial : style.glintMaterial;
            renderer.renderMode = ParticleSystemRenderMode.VerticalBillboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            beam.Play();
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.4f, 0.8f);
            Gizmos.DrawWireSphere(PromptPoint, 0.1f);
            Gizmos.DrawWireSphere(transform.position, reachOverride > 0f ? reachOverride : 1.8f);
        }
    }
}
