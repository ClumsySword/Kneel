using UnityEngine;

namespace Kneel.Lore
{
    // A document in the world (a book, a page, a letter on a body, words cut in stone): Interact in reach reads it
    // (LoreReader). Until it has been read it gives off a faint glint now and then, a single mote catching the
    // light, so a hidden one rewards a careful eye without lighting up the level. The prop is the object's own
    // mesh; this only marks it.
    public class LoreFragment : MonoBehaviour
    {
        // LoreLibrary id ("L1_03").
        public string id;
        // Where the prompt and the glint sit, local to this object.
        public Vector3 promptOffset = new Vector3(0f, 0.6f, 0f);
        // Overrides LoreStyle.reach when above zero (a stone read from the path, a body in a ditch).
        public float reachOverride = 0f;

        private ParticleSystem glint;
        private float nextGlint;

        public LoreEntry Entry => LoreLibrary.Get(id);

        public Vector3 PromptPoint => transform.TransformPoint(promptOffset);

        public bool Found => LoreLibrary.IsFound(id);

        private void OnEnable() => LoreReader.Register(this);

        private void OnDisable() => LoreReader.Unregister(this);

        private void Start()
        {
            if (Entry == null)
                Debug.LogWarning("LoreFragment " + name + ": no fragment '" + id + "' in Resources/LoreFragments.", this);
            BuildGlint();
            nextGlint = Time.time + Random.Range(0.5f, 2.5f);
        }

        public void MarkRead() => LoreLibrary.MarkFound(id);

        private void Update()
        {
            if (glint == null || Time.time < nextGlint)
                return;
            var style = Resources.Load<LoreStyle>("LoreStyle");
            float interval = style != null ? style.glintInterval : 3f;
            // Read already: it stays quiet.
            if (Found)
            {
                nextGlint = Time.time + 1f;
                return;
            }

            glint.transform.position = PromptPoint - Vector3.up * (promptOffset.y * 0.75f) + Random.insideUnitSphere * 0.08f;
            glint.Emit(1);
            nextGlint = Time.time + interval * Random.Range(0.7f, 1.3f);
        }

        private void BuildGlint()
        {
            var style = Resources.Load<LoreStyle>("LoreStyle");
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
            main.startSize = 0.09f;
            main.startColor = style.glintColor;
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

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.4f, 0.8f);
            Gizmos.DrawWireSphere(PromptPoint, 0.1f);
            Gizmos.DrawWireSphere(transform.position, reachOverride > 0f ? reachOverride : 1.8f);
        }
    }
}
