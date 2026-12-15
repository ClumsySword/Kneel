using UnityEngine;

namespace Kneel.Audio
{
    // Every sound the game triggers by name. Each has a folder of clips under Assets/Kneel/Audio/SFX/<name>, which
    // Kneel/Audio/Build Sound Bank turns into a SoundEvent. Add new ones at the end: the bank stores them by name.
    public enum SfxId
    {
        PlayerSwingLight,
        PlayerSwingHeavy,
        HitFlesh,
        HitShield,
        Parry,
        Block,
        GuardBreak,
        Roll,
        FootstepStone,
        FootstepEarth,
        Land,
        SwordDraw,
        SwordSheathe,
        PlayerHurt,
        PlayerDeath,
        BodyFall,
        Drink,
        Pickup,
        Lever,
        Gate,
        ShrineRest,
        TellFootman,
        TellBrute,
        TellFool,
        TellArcher,
        BowRelease,
        ArrowImpact,
        EnemyHurt,
        EnemyDeath,
        BruteRoar,
        BruteSwing,
        FoolSwing,
        MasterThunderBuild,
        MasterThunderStrike,
        MasterBoltSmall,
        MasterBurst,
        MasterGlint,
        MasterBell,
        MasterSwing,
        ColossusSwing,
        MasterThreads,
        MasterThreadRelease,
        MasterHum,
        MasterRise,
        MasterSlam,
        MasterCracks,
        MasterHurt,
        ColossusHurt,
    }

    public enum SoundGroup
    {
        SFX,
        Music,
        Ambience,
    }

    // One sound: a few variations picked at random, with a little pitch and volume spread so repeats don't sound
    // identical. Played through Sfx.Play. Tune the numbers here; the builder only refreshes the clip list.
    [CreateAssetMenu(menuName = "Kneel/Audio/Sound Event")]
    public class SoundEvent : ScriptableObject
    {
        public AudioClip[] clips = new AudioClip[0];

        [Range(0f, 1f)]
        public float volume = 0.8f;

        // Each play is this much quieter at most (0.1 = up to 10%).
        [Range(0f, 0.5f)]
        public float volumeSpread = 0.1f;

        public float pitch = 1f;

        // Each play's pitch is pitch ± this.
        [Range(0f, 0.5f)]
        public float pitchSpread = 0.06f;

        public SoundGroup group = SoundGroup.SFX;

        // 0 = flat (2D), 1 = fully positional (3D).
        [Range(0f, 1f)]
        public float spatial = 1f;

        // Full volume within minDistance, fading to silence at maxDistance.
        public float minDistance = 2f;
        public float maxDistance = 30f;

        // A clip with a long tail (a thunderclap's rolling, a bell's ringing) is faded out once it has played this long
        // (seconds of the clip, from where it starts); 0 plays it whole. It fades over tailFade.
        public float tailAfter;
        public float tailFade = 1f;

        // Two plays of this event closer together than this are merged into one (a flurry of hits in one frame).
        public float cooldown = 0.04f;

        // Seconds into each clip where it is loudest, parallel to clips (the builder fills it). Lets a caller start a
        // sound early so its loudest moment lands on a moment it knows in advance, like a blade passing.
        public float[] peakTimes = new float[0];

        // Seconds into each clip where its first loud moment begins (the builder fills it): the crack of a thunder
        // clip that has a quiet lead-in, so a caller can land that crack on a moment it knows in advance.
        public float[] onsetTimes = new float[0];

        [System.NonSerialized]
        public float lastPlayed = -1f;

        [System.NonSerialized]
        private int lastClip = -1;

        public bool IsEmpty => clips == null || clips.Length == 0;

        // A random clip, never the same one twice running when there's a choice.
        public AudioClip PickClip()
        {
            int index = PickIndex();
            return index >= 0 ? clips[index] : null;
        }

        // The index of a random clip, with the same no-repeat rule, or -1 for an empty event.
        public int PickIndex()
        {
            if (IsEmpty)
            {
                return -1;
            }

            int index = Random.Range(0, clips.Length);
            if (clips.Length > 1 && index == lastClip)
            {
                index = (index + 1) % clips.Length;
            }

            lastClip = index;
            return index;
        }

        // Where clip `index` is loudest, in seconds from its start (0 if unknown).
        public float PeakTime(int index) => peakTimes != null && index >= 0 && index < peakTimes.Length ? peakTimes[index] : 0f;

        // Where clip `index` first gets loud, in seconds from its start (0 if unknown).
        public float OnsetTime(int index) => onsetTimes != null && index >= 0 && index < onsetTimes.Length ? onsetTimes[index] : 0f;
    }
}
