using UnityEngine;

namespace Kneel.Audio
{
    // The enemies' sounds, by type and state. Every type's states enter through EnemyState.Enter, which calls
    // StateEntered, so a wind-up cue plays as each attack starts (the ten-pager: every enemy type has its own telegraph
    // cue, so an attack that starts off-screen can still be answered on sound alone). The Master and the Ash Colossus
    // have their own sounds (BossTell) and are left alone here.
    public static class EnemyAudio
    {
        // Feet are only heard this close to the camera, so a patrol across the level doesn't take the pool's voices.
        private const float StepRange = 25f;

        private enum Kind
        {
            None,
            Footman,
            Archer,
            Brute,
            Fool,
            Twin,
        }

        private static Kind KindOf(Enemy enemy)
        {
            if (enemy == null || enemy is MasterBody)
            {
                return Kind.None;
            }

            switch (enemy.GetType().Name)
            {
                case "AshenFootman": return Kind.Footman;
                case "HollowArcher": return Kind.Archer;
                case "BlightedBrute": return Kind.Brute;
                case "TheFool": return Kind.Fool;
                case "CursedTwins": return Kind.Twin;
                default: return Kind.Footman;
            }
        }

        public static void StateEntered(Enemy enemy, string state)
        {
            Kind kind = KindOf(enemy);
            if (kind == Kind.None)
            {
                return;
            }

            Vector3 at = enemy.transform.position + Vector3.up * 1.5f;
            switch (state)
            {
                case "Notice":
                    if (kind == Kind.Brute)
                        Sfx.Play(SfxId.BruteRoar, at);
                    else if (kind == Kind.Fool)
                        Sfx.Play(SfxId.TellFool, at);
                    break;

                case "Enrage":
                    Sfx.Play(SfxId.BruteRoar, at);
                    break;

                case "Attack":
                case "Sweep":
                case "Chop":
                case "Spin":
                case "Combo":
                    // The Brute's wind-up and whoosh are cued by AttackState_BlightedBrute, and the Archer's draw creak by
                    // AttackState_HollowArcher, each timed to the motion.
                    if (kind != Kind.Brute && kind != Kind.Archer)
                        Sfx.Play(Tell(kind), at);
                    break;

                case "Dead":
                    Sfx.Play(SfxId.EnemyDeath, at);
                    Sfx.Play(SfxId.BodyFall, enemy.transform.position, 0.8f);
                    break;
            }
        }

        private static SfxId Tell(Kind kind)
        {
            switch (kind)
            {
                case Kind.Archer: return SfxId.TellArcher;
                case Kind.Brute: return SfxId.TellBrute;
                case Kind.Fool: return SfxId.TellFool;
                default: return SfxId.TellFootman;
            }
        }

        // The blade passing in front of him (each type's AttackHit, hit or miss).
        public static void Swing(Enemy enemy)
        {
            Kind kind = KindOf(enemy);
            if (kind == Kind.None || kind == Kind.Archer)
            {
                return;
            }

            // The Brute's, the Footman's and the Fool's whooshes are cued ahead of the blow by their attack states, so they
            // peak as the blade passes. (Kind.Footman is also the fallback for unnamed types, so test the type itself.)
            if (kind == Kind.Brute || kind == Kind.Fool || enemy is AshenFootman)
            {
                return;
            }

            Sfx.Play(SfxId.PlayerSwingLight, enemy.transform.position + Vector3.up * 1.2f, 0.8f);
        }

        // A swing sound is started before the blow so that its loudest moment lands `before` seconds ahead of the
        // AttackHit event (the blade is fastest then; the clips have silence up front). Returns the clip and how long
        // before the hit it has to start (in real time: a clip with a pitch below 1 takes longer to reach its peak).
        // The Brute, the Footman and the Fool cue theirs this way (their attack states).
        public static int PickSwingCue(out float lead, float before = 0.05f, SfxId id = SfxId.BruteSwing)
        {
            SoundEvent sound = Sfx.Get(id);
            int index = sound != null ? sound.PickIndex() : -1;
            lead = index >= 0 ? sound.PeakTime(index) / Mathf.Max(0.1f, sound.pitch) + before : 0f;
            return index;
        }

        public static void PlaySwingCue(Enemy enemy, int clipIndex, SfxId id = SfxId.BruteSwing, float volumeScale = 1f, float skip = 0f)
        {
            if (clipIndex >= 0)
            {
                // `skip` is real seconds; a clip played at a lower pitch covers less of itself in that time.
                SoundEvent sound = Sfx.Get(id);
                float pitch = sound != null ? sound.pitch : 1f;
                Sfx.PlayClip(id, clipIndex, enemy.transform.position + Vector3.up * 1.4f, volumeScale, skip * pitch);
            }
        }

        // The Brute's wind-up (TellBrute: leather strain and breath) is timed so its loudest moment lands `peakAt`
        // seconds into the attack, as his arm reaches the back of the draw. Returns the clip, and in `start` how many
        // seconds into the attack it begins; below zero means the clip is joined that far into itself.
        public static int PickWindupCue(float peakAt, out float start, SfxId id = SfxId.TellBrute)
        {
            SoundEvent sound = Sfx.Get(id);
            int index = sound != null ? sound.PickIndex() : -1;
            start = index >= 0 ? peakAt - sound.PeakTime(index) : 0f;
            return index;
        }

        public static AudioSource PlayWindupCue(Enemy enemy, int clipIndex, float skip, SfxId id = SfxId.TellBrute)
        {
            return clipIndex >= 0
                ? Sfx.PlayClip(id, clipIndex, enemy.transform.position + Vector3.up * 1.5f, 1f, skip)
                : null;
        }

        public static void Hurt(Enemy enemy)
        {
            if (KindOf(enemy) == Kind.None || enemy.health == null || enemy.health.Current <= 0f)
            {
                return;
            }

            Sfx.Play(SfxId.EnemyHurt, enemy.transform.position + Vector3.up * 1.5f, 0.8f);
        }

        // Called every frame with the distance he moved; plays a step every stride.
        public static void Step(Enemy enemy, ref float travelled, float moved)
        {
            Kind kind = KindOf(enemy);
            if (kind == Kind.None)
            {
                return;
            }

            travelled += moved;
            float stride = kind == Kind.Brute ? 1.5f : 0.85f;
            if (travelled < stride)
            {
                return;
            }

            travelled = 0f;
            Camera cam = Camera.main;
            if (cam == null || (cam.transform.position - enemy.transform.position).sqrMagnitude > StepRange * StepRange)
            {
                return;
            }

            SfxId step = LevelAudio.Surface == FootSurface.Earth ? SfxId.FootstepEarth : SfxId.FootstepStone;
            Sfx.Play(step, enemy.transform.position, kind == Kind.Brute ? 0.9f : 0.45f);
        }
    }
}
