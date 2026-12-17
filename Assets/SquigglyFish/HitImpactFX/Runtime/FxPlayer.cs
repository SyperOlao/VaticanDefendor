using System.Collections;
using UnityEngine;

namespace SquigglyFish.FX
{
    /// <summary>
    /// Plays one effect: restarts every particle layer below it and plays one random variant of its sound.
    /// Spawn the prefab and it plays once, then destroys itself.
    /// Looping effects (layers with Looping on) keep going until you call <see cref="Stop"/>: the last
    /// particles fade out, the loop sound fades, the stop sound plays, then the object is destroyed.
    /// A layer that should start part-way through uses its Start Delay.
    /// </summary>
    [DisallowMultipleComponent]
    public class FxPlayer : MonoBehaviour
    {
        [Tooltip("Play when the object is enabled (for example when it is spawned).")]
        public bool playOnEnable = true;
        [Tooltip("Destroy the object once the effect and its sound are finished.")]
        public bool destroyWhenDone = true;
        [Tooltip("Seconds simulated at once on Play, so the first frame already shows the burst.")]
        public float preprocess = 1f / 60f;

        [Header("Sound")]
        [Tooltip("Plays one of the clips on Play().")]
        public AudioSource sound;
        public AudioClip[] clips;
        [Tooltip("Looping effects: runs from Play() until Stop(), then fades out.")]
        public AudioSource loopSound;
        [Tooltip("Looping effects: plays one of the stop clips on Stop().")]
        public AudioSource stopSound;
        public AudioClip[] stopClips;
        [Tooltip("Each play picks a pitch between 1/x and x.")]
        [Min(1f)] public float randomPitch = 1.05f;
        [Tooltip("Each play picks a volume offset between -x and +x dB.")]
        [Min(0f)] public float randomVolumeDb = 1f;

        ParticleSystem[] _layers;
        bool _stopped;
        float _soundVolume = 1f, _stopVolume = 1f, _loopVolume = 1f;

        void Awake()
        {
            _layers = GetComponentsInChildren<ParticleSystem>(true);
            if (sound) _soundVolume = sound.volume;
            if (stopSound) _stopVolume = stopSound.volume;
            if (loopSound) _loopVolume = loopSound.volume;
        }

        void OnEnable()
        {
            if (playOnEnable) Play();
        }

        /// <summary>Starts (or restarts) the effect.</summary>
        public void Play()
        {
            StopAllCoroutines();
            CancelInvoke();
            _stopped = false;
            float end = 0f;
            bool loops = false;
            foreach (var ps in _layers)
            {
                ps.Simulate(preprocess, false, true);
                ps.Play(false);
                var main = ps.main;
                loops |= main.loop;
                end = Mathf.Max(end, main.startDelay.constantMax + main.duration + main.startLifetime.constantMax);
            }
            PlayRandom(sound, clips, _soundVolume);
            if (loopSound)
            {
                loopSound.volume = _loopVolume;
                loopSound.loop = true;
                loopSound.Play();
            }
            if (destroyWhenDone && !loops)
                Invoke(nameof(Finish), end + 1.5f);
        }

        /// <summary>Ends a looping effect: no new particles, the loop sound fades, the stop sound plays.</summary>
        public void Stop()
        {
            if (_stopped) return;
            _stopped = true;
            float end = 0f;
            foreach (var ps in _layers)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                end = Mathf.Max(end, ps.main.startLifetime.constantMax);
            }
            PlayRandom(stopSound, stopClips, _stopVolume);
            if (loopSound && loopSound.isPlaying)
                StartCoroutine(FadeOut(loopSound, 0.25f));
            if (destroyWhenDone)
            {
                CancelInvoke();
                Invoke(nameof(Finish), end + 1.5f);
            }
        }

        void PlayRandom(AudioSource source, AudioClip[] pool, float volume)
        {
            if (!source || pool == null || pool.Length == 0) return;
            source.clip = pool[Random.Range(0, pool.Length)];
            source.pitch = Random.Range(1f / randomPitch, randomPitch);
            source.volume = volume * Mathf.Pow(10f, Random.Range(-randomVolumeDb, randomVolumeDb) / 20f);
            source.Play();
        }

        static IEnumerator FadeOut(AudioSource source, float seconds)
        {
            float start = source.volume;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                source.volume = start * Mathf.Pow(10f, -40f * (t / seconds) / 20f); // -40 dB over the fade
                yield return null;
            }
            source.Stop();
        }

        void Finish() => Destroy(gameObject);
    }
}
