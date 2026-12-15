using System.Collections.Generic;
using Kneel.Audio;
using UnityEngine;
using UnityEngine.Audio;

// The Master's tells, one grammar for both phases (The Master.md §1). Blows carry no light (owner, 2026-11-11: "instead
// of glows on attacks"): the pose and the sound tell them, a rasp and a high bell = parry, an inhaled drone = roll.
// Spells charge in his cracks instead: from the first frame of a spell's tell, the ember cracks of whichever body he's
// in brighten until it lands, then settle (Charge). Where a spell lands is drawn on the floor (SpellMark). The palm
// light is the Command's (a real shadow-casting light: what its shadow covers is safe); it lights the hall, not him.
// Sounds come from the sound bank (Audio/SFX/Master*, Colossus*: swap a sound by replacing its folder's files and running
// Kneel/Audio/Build Sound Bank). Loops and the thunder's swell play on this object's own sources, on the SFX mixer group.
public class BossTell : MonoBehaviour
{
    private static readonly int GlintColorId = Shader.PropertyToID("_KneelGlintColor");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Header("Rig")]
    public Transform leftHand;
    // Where the Command's shadow-casting light sits (P1: the left palm; the Colossus: his split mask). Defaults to leftHand.
    public Transform palmLightAnchor;
    public Transform swordTip;
    public float bodyHeight = 4.2f;

    [Header("Look")]
    public Color emberColor = new Color(1f, 0.32f, 0.08f);
    public Color palmColor = new Color(1f, 0.55f, 0.25f);
    public float palmLightIntensity = 60f;
    public float palmLightRange = 40f;
    // The cracks' resting glow (the material's emission intensity); darkness and phase scale it (EmberScale).
    public float crackGlow = 2.5f;
    // A spell's charge: the cracks climb to crackGlow x chargePeak by the moment it lands, with a slow pulse that
    // quickens as it nears, hold a beat, then settle over chargeFade.
    public float chargePeak = 2.2f;
    public float chargePulse = 0.08f;
    public float chargeFade = 0.6f;

    // Multiplies the crack glow and every tell (1 normal; the darkness wave raises it so darkness never hides a tell).
    public float EmberScale { get; set; } = 1f;

    // The darkness wave makes his cracks brighter (§8: the dark never hides a tell).
    public static float DarkBoost = 1f;

    // The thunder before a Command strike: the rumble swells over the tell, cuts out `pause` seconds before the bolt
    // lands, and the crack is FireStrike's (ThunderCrack).
    private const float ThunderCut = 0.07f;

    private struct Cue
    {
        public float at;
        public SfxId id;
        public int clip;
        public float skip;
        public float volume;
    }

    private AudioSource loop;
    private AudioSource thunder;
    private float thunderStart = -1f, thunderBuild, thunderVolume, thunderPitch;
    private readonly List<Cue> cues = new List<Cue>();
    private float nextHurt;
    private bool colossus;
    private Light palmLight;
    private Renderer[] bodyRenderers;
    private MaterialPropertyBlock block;

    private float palmStart = -1f, palmLength;
    private float chargeStart = -1f, chargeLength, chargeEnd = -1f, chargeFrom = 1f;

    // The cracks' current charge (1 at rest, chargePeak as a spell lands), for the playtest.
    public float ChargeLevel { get; private set; } = 1f;

    public Vector3 PalmLightPosition => palmLight != null ? palmLight.transform.position : transform.position + Vector3.up * bodyHeight;

    private void Awake()
    {
        colossus = GetComponentInParent<AshColossus>() != null;
        loop = LoopSource(6f, 60f);
        thunder = LoopSource(10f, 80f);

        bodyRenderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        block = new MaterialPropertyBlock();

        palmLight = MakeLight("PalmLight", palmLightAnchor != null ? palmLightAnchor : leftHand, palmColor, palmLightRange, true);
        palmLight.transform.localPosition = Vector3.zero;
    }

    private void OnDisable() => Shader.SetGlobalVector(GlintColorId, Vector4.zero);

    private AudioSource LoopSource(float minDistance, float maxDistance)
    {
        AudioSource s = gameObject.AddComponent<AudioSource>();
        s.spatialBlend = 0.6f;
        s.playOnAwake = false;
        s.loop = true;
        s.minDistance = minDistance;
        s.maxDistance = maxDistance;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.dopplerLevel = 0f;
        AudioMixerGroup sfx = Sfx.Group(SoundGroup.SFX);
        if (sfx != null)
            s.outputAudioMixerGroup = sfx;
        return s;
    }

    // Where his sounds come from: about the middle of his body.
    private Vector3 SoundPoint => transform.position + Vector3.up * bodyHeight * 0.5f;
    private Vector3 HeadPoint => transform.position + Vector3.up * bodyHeight * 0.85f;

    private Light MakeLight(string name, Transform parent, Color color, float range, bool shadows)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : transform, false);
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.range = range;
        light.intensity = 0f;
        // The hall and Kael only (the Default layer, a code light's own): at his palm it would burn a hot patch into
        // his own arm and chest, and his body's only light is his cracks.
        // Only the Command's palm light casts shadows, and only while it's lit (the L5 atlas lesson: one at a time).
        light.shadows = LightShadows.None;
        light.enabled = false;
        if (shadows)
        {
            light.shadowStrength = 1f;
            light.shadowBias = 0.05f;
        }

        return light;
    }

    // --- Tells ---

    // Parry: the steel rasp, then the high bell. No light: the raised blade is the tell.
    public void Glint(float duration)
    {
        Sfx.Play(SfxId.MasterGlint, SoundPoint, 0.9f);
        CueAt(SfxId.MasterBell, 0.12f, 0.8f);
    }

    // A blow: its whoosh is timed so its loudest moment lands as the blade passes, `untilContact` seconds from now.
    public void Swing(float untilContact, float volume = 1f)
    {
        CueAt(colossus ? SfxId.ColossusSwing : SfxId.MasterSwing, untilContact - 0.05f, volume);
    }

    // Roll: an inhaled swell rises under the wind-up and peaks as the blow lands.
    public void Ember(float duration) => CueAt(SfxId.MasterRise, duration, 0.9f);

    // A spell's charge: his cracks brighten from now until it lands `duration` from now, then settle.
    public void Charge(float duration)
    {
        chargeStart = Time.time;
        chargeLength = Mathf.Max(duration, 0.1f);
        chargeEnd = -1f;
    }

    // The Command: ember light swells in the palm and lights the hall (hard shadows). It's lit from the first frame, so
    // the safe shadows are drawn the whole tell, and the cracks charge with it. With `thunderPause` the sound is
    // thunder brewing: it swells over the tell, goes quiet for `thunderPause` seconds (the ring has locked and the fire
    // is falling), then FireStrike's crack lands. Without it (the finisher's palm) a deep drone sits under it.
    public void Palm(float duration, float thunderPause = -1f)
    {
        palmStart = Time.time;
        palmLength = Mathf.Max(duration, 0.1f);
        palmLight.enabled = true;
        palmLight.shadows = LightShadows.Hard;
        if (thunderPause >= 0f)
            Thunder(duration, thunderPause);
        else
            Loop(SfxId.MasterHum, duration);
        Charge(duration);
    }

    private void Thunder(float duration, float pause)
    {
        SoundEvent e = Sfx.Get(SfxId.MasterThunderBuild);
        if (e == null || e.IsEmpty)
            return;
        int index = e.PickIndex();
        thunder.clip = e.clips[index];
        thunderVolume = e.volume;
        thunderPitch = e.pitch;
        thunderBuild = Mathf.Max(0.3f, duration - pause);
        thunderStart = Time.time;
        thunder.volume = 0f;
        thunder.pitch = thunderPitch * 0.85f;
        // Joined far enough in that the clip's own loudest roll arrives as the build ends (its pitch climbs, ~0.96 on average).
        float lead = thunderBuild * thunderPitch * 0.96f;
        thunder.time = Mathf.Clamp(e.PeakTime(index) - lead, 0f, Mathf.Max(0f, thunder.clip.length - 0.1f));
        thunder.Play();
    }

    // Threads: a hiss as the hand flicks.
    public void Hiss(float duration) => Sfx.Play(SfxId.MasterThreads, SoundPoint);

    // The lines leave him (the Threads, the Lash).
    public void ThreadRelease() => Sfx.Play(SfxId.MasterThreadRelease, SoundPoint);

    // The Regal Guard's low hum, the Hammerfall's and the Gather's.
    public void Hum(float duration) => Loop(SfxId.MasterHum, duration);

    // The Command's release.
    public void Bell() => Sfx.Play(SfxId.MasterBell, SoundPoint);

    public void Deflect()
    {
        // The player's own parry or block already rings; this is the Master's blade answering it.
        Sfx.Play(SfxId.MasterBell, swordTip != null ? swordTip.position : SoundPoint, 0.5f);
        if (swordTip != null)
            HitSpark.Spawn(swordTip.position, Vector3.up, new Color(1f, 0.85f, 0.5f), 14);
    }

    // The player's blow stopping on the Regal Guard: the player's own hit sound plays, so only the sparks are his.
    public void GuardSpark(Vector3 point)
    {
        HitSpark.Spawn(point, Vector3.up, new Color(1f, 0.85f, 0.5f), 18);
    }

    public void GuardBroken()
    {
        HitSpark.Spawn(swordTip != null ? swordTip.position : transform.position + Vector3.up * 3f, Vector3.up, new Color(1f, 0.7f, 0.3f), 40);
        Sfx.Play(SfxId.GuardBreak, SoundPoint);
        Hurt(1f, true);
    }

    // Down on a knee (a parry, a stagger, a Topple): the weight of it, and his voice.
    public void Kneel()
    {
        Sfx.Play(SfxId.MasterSlam, transform.position, 0.7f);
        Hurt(1f, true);
    }

    public void Impact(Vector3 point)
    {
        HitSpark.Spawn(point, Vector3.up, emberColor, 40);
        Sfx.Play(SfxId.MasterSlam, point);
    }

    // A weight landing on the floor (the Cleave's blade, the Hammerfall's fists, the Leap).
    public void Slam(Vector3 point, float volume = 1f)
    {
        Sfx.Play(SfxId.MasterSlam, point, volume);
    }

    // The Hammerfall's lava cracks racing out, and the burst that follows.
    public void Cracks(Vector3 point) => Sfx.Play(SfxId.MasterCracks, point);

    public void Burst(Vector3 point) => Sfx.Play(SfxId.MasterBurst, point);

    // His voice when a blow hurts him. Lights come quicker than he can answer them, so he only answers every so often
    // unless `force` (a stagger, a broken guard, the end of a phase).
    public void Hurt(float strength = 1f, bool force = false)
    {
        if (force == false && Time.time < nextHurt)
            return;
        nextHurt = Time.time + 0.6f;
        Sfx.Play(colossus ? SfxId.ColossusHurt : SfxId.MasterHurt, HeadPoint, Mathf.Clamp(strength, 0.3f, 1f));
    }

    // The thunder's crack, and the small bolts of the Gather's rain (FireStrike calls this as the fire lands). The crack
    // is started at its first loud moment, so it lands on the flash and not after the clip's quiet lead-in.
    public static void BoltLanded(Vector3 at, bool thunder)
    {
        if (thunder)
        {
            SoundEvent e = Sfx.Get(SfxId.MasterThunderStrike);
            int clip = e != null ? e.PickIndex() : -1;
            if (clip >= 0)
                Sfx.PlayClip(SfxId.MasterThunderStrike, clip, at + Vector3.up, 1f, Mathf.Max(0f, e.OnsetTime(clip) - 0.02f));
        }

        Sfx.Play(SfxId.MasterBoltSmall, at, thunder ? 0.7f : 0.9f);
    }

    // Starts `id` so its loudest moment lands `untilPeak` seconds from now: a clip with a quiet lead-in is started
    // early, and one whose peak is nearer than that is joined part-way through.
    public void CueAt(SfxId id, float untilPeak, float volume = 1f)
    {
        SoundEvent e = Sfx.Get(id);
        int clip = e != null ? e.PickIndex() : -1;
        if (clip < 0)
            return;
        float wait = untilPeak - e.PeakTime(clip) / Mathf.Max(0.1f, e.pitch);
        var cue = new Cue { id = id, clip = clip, volume = volume, skip = wait < 0f ? -wait * e.pitch : 0f, at = Time.time + Mathf.Max(0f, wait) };
        if (wait <= 0f)
            PlayCue(cue);
        else
            cues.Add(cue);
    }

    private void PlayCue(Cue cue) => Sfx.PlayClip(cue.id, cue.clip, SoundPoint, cue.volume, cue.skip);

    public void StopTells()
    {
        palmStart = -1f;
        palmLight.enabled = false;
        palmLight.shadows = LightShadows.None;
        loop.Stop();
        thunder.Stop();
        thunderStart = -1f;
        cues.Clear();
        // A charge cut short (a broken Gather, a stagger) settles from wherever it got to.
        if (chargeStart >= 0f)
            SettleCharge();
        Shader.SetGlobalVector(GlintColorId, Vector4.zero);
    }

    private void SettleCharge()
    {
        chargeFrom = ChargeLevel;
        chargeStart = -1f;
        chargeEnd = Time.time;
    }

    private float Charged()
    {
        if (chargeStart >= 0f)
        {
            float elapsed = Time.time - chargeStart;
            if (elapsed >= chargeLength)
            {
                // Landed: hold the peak a beat, then settle.
                if (elapsed - chargeLength >= 0.12f)
                {
                    chargeFrom = chargePeak;
                    chargeStart = -1f;
                    chargeEnd = Time.time;
                }
                return chargePeak;
            }

            // Eased in, so the climb reads as building toward the release; a pulse that quickens as it nears.
            float t = elapsed / chargeLength;
            float k = t * t * (3f - 2f * t);
            float pulse = 1f + chargePulse * k * Mathf.Sin(elapsed * Mathf.Lerp(6f, 22f, t));
            return Mathf.Lerp(1f, chargePeak, k) * pulse;
        }

        if (chargeEnd >= 0f)
        {
            float t = (Time.time - chargeEnd) / Mathf.Max(chargeFade, 0.05f);
            if (t >= 1f)
            {
                chargeEnd = -1f;
                return 1f;
            }

            return Mathf.Lerp(chargeFrom, 1f, t * t * (3f - 2f * t));
        }

        return 1f;
    }

    private void Update()
    {
        float scale = EmberScale * DarkBoost;

        for (int i = cues.Count - 1; i >= 0; i--)
        {
            if (Time.time >= cues[i].at)
            {
                PlayCue(cues[i]);
                cues.RemoveAt(i);
            }
        }

        if (thunderStart >= 0f)
            UpdateThunder();

        // Palm light: lit from the start of the Command's tell (the shadows are readable throughout), swelling to full.
        if (palmStart >= 0f)
        {
            float t = Mathf.Clamp01((Time.time - palmStart) / palmLength);
            palmLight.intensity = palmLightIntensity * scale * Mathf.Lerp(0.3f, 1f, t * t);
            if (Time.time - palmStart > palmLength + 0.25f)
            {
                palmStart = -1f;
                palmLight.enabled = false;
                palmLight.shadows = LightShadows.None;
            }
        }

        // The cracks: their resting glow, climbing while a spell charges.
        ChargeLevel = Charged();
        float glow = crackGlow * scale * ChargeLevel;
        foreach (Renderer r in bodyRenderers)
        {
            r.GetPropertyBlock(block);
            block.SetColor(EmissionColorId, Color.white * glow);
            r.SetPropertyBlock(block);
        }
    }

    // The rumble swells (quiet, then loud, a little higher as it goes), then drops away over ThunderCut.
    private void UpdateThunder()
    {
        float since = Time.time - thunderStart;
        if (since < thunderBuild)
        {
            float t = since / thunderBuild;
            thunder.volume = thunderVolume * Mathf.Lerp(0.06f, 1f, t * t);
            thunder.pitch = thunderPitch * Mathf.Lerp(0.85f, 1.08f, t);
            return;
        }

        float cut = (since - thunderBuild) / ThunderCut;
        if (cut >= 1f)
        {
            thunder.Stop();
            thunderStart = -1f;
            return;
        }

        thunder.volume = thunderVolume * (1f - cut);
    }

    private void Loop(SfxId id, float duration)
    {
        SoundEvent e = Sfx.Get(id);
        if (e == null || e.IsEmpty)
            return;
        loop.clip = e.PickClip();
        loop.volume = e.volume;
        loop.pitch = e.pitch;
        loop.Play();
        loop.SetScheduledEndTime(AudioSettings.dspTime + duration + 0.2f);
    }

    // True when nothing solid stands between the two points (his body and the player don't count). The Command's test.
    public static bool LineOfSight(Vector3 from, Vector3 to, Transform ignoreA, Transform ignoreB)
    {
        int mask = ~(LayerMask.GetMask("Enemy", "Player", "Ignore Raycast", "UI"));
        Vector3 d = to - from;
        RaycastHit[] hits = Physics.RaycastAll(from, d.normalized, d.magnitude, mask, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
        {
            Transform t = hit.collider.transform;
            if ((ignoreA != null && t.IsChildOf(ignoreA)) || (ignoreB != null && t.IsChildOf(ignoreB)))
                continue;
            return false;
        }

        return true;
    }
}
