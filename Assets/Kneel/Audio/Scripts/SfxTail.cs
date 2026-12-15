using UnityEngine;

namespace Kneel.Audio
{
    // Fades a pooled voice out once its clip has played to a given point (SoundEvent.tailAfter), so a long tail doesn't
    // pile up under the next sound. It follows the clip's playhead, so a pause or a different pitch doesn't move it, and
    // it lets go the moment the voice is stopped or given another clip.
    public class SfxTail : MonoBehaviour
    {
        private AudioSource source;
        private AudioClip clip;
        private float from;
        private float fade;
        private float volume;

        // `from` and `fade` are seconds of the clip (its playhead), not of real time.
        public static void Limit(AudioSource source, float from, float fade)
        {
            if (source == null || source.clip == null)
            {
                return;
            }

            var tail = source.GetComponent<SfxTail>();
            if (tail == null)
            {
                tail = source.gameObject.AddComponent<SfxTail>();
            }

            tail.source = source;
            tail.clip = source.clip;
            tail.from = from;
            tail.fade = Mathf.Max(0.05f, fade);
            tail.volume = source.volume;
            tail.enabled = true;
        }

        private void Update()
        {
            if (source == null || source.isPlaying == false || source.clip != clip || source.time < 0f)
            {
                enabled = false;
                return;
            }

            float past = source.time - from;
            if (past <= 0f)
            {
                return;
            }

            if (past >= fade)
            {
                source.Stop();
                enabled = false;
                return;
            }

            source.volume = volume * (1f - past / fade);
        }
    }
}
