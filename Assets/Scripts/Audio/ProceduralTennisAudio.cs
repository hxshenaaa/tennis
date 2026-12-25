using AceRally.Core;
using UnityEngine;

namespace AceRally.Audio
{
    /// <summary>
    /// Zero-asset procedural audio synthesizer for crisp tennis acoustics.
    /// </summary>
    public class ProceduralTennisAudio : MonoBehaviour
    {
        private AudioSource _src;
        private AudioClip _hitPerfect;
        private AudioClip _hitNormal;
        private AudioClip _hitSlice;
        private AudioClip _bounceClay;
        private AudioClip _netHit;
        private AudioClip _netCord;
        private AudioClip _faultBuzz;
        private AudioClip _pointWin;
        private AudioClip _pointLose;
        private AudioClip _aceFanfare;
        private AudioClip _claySlide;
        private AudioClip _tick;
        private AudioClip _uiClick;

        private const int SampleRate = 22050;

        private void Awake()
        {
            _src = gameObject.AddComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.spatialBlend = 0f;

            _hitPerfect = MakeThwack(0.14f, 240f, 1.0f, 0.45f);
            _hitNormal = MakeThwack(0.12f, 185f, 0.78f, 0.35f);
            _hitSlice = MakeNoiseSweep(0.16f, 0.45f);
            _bounceClay = MakeBounce(0.11f, 130f);
            _netHit = MakeBounce(0.18f, 90f);
            _netCord = MakeTone(0.10f, 520f, 0.25f);
            _faultBuzz = MakeDoubleTone(0.26f, 240f, 180f, 0.28f);
            _pointWin = MakeTriad(0.45f, new[] { 523.25f, 659.25f, 783.99f }, 0.24f);
            _pointLose = MakeTriad(0.40f, new[] { 349.23f, 311.13f, 261.63f }, 0.22f);
            _aceFanfare = MakeAceFanfareClip();
            _claySlide = MakeClaySlideClip(0.32f, 0.50f);
            _tick = MakeTone(0.08f, 660f, 0.2f);
            _uiClick = MakeTone(0.055f, 760f, 0.22f);
        }

        public void PlayRacketHit(HitQuality quality, ShotType type)
        {
            if (_src == null) return;
            if (type == ShotType.Slice)
            {
                _src.PlayOneShot(_hitSlice, 0.75f);
                return;
            }
            if (type == ShotType.Smash || quality == HitQuality.Perfect)
            {
                _src.pitch = Random.Range(0.96f, 1.08f);
                _src.PlayOneShot(_hitPerfect, type == ShotType.Smash ? 1.0f : 0.88f);
            }
            else
            {
                _src.pitch = Random.Range(0.92f, 1.04f);
                _src.PlayOneShot(_hitNormal, 0.72f);
            }
            _src.pitch = 1f;
        }

        public void PlayClayBounce(float speed)
        {
            if (_src == null) return;
            float vol = Mathf.Clamp(speed / 22f, 0.18f, 0.65f);
            _src.pitch = Random.Range(0.92f, 1.12f);
            _src.PlayOneShot(_bounceClay, vol);
            _src.pitch = 1f;
        }

        public void PlayNetHit(bool isCord)
        {
            if (_src == null) return;
            _src.PlayOneShot(isCord ? _netCord : _netHit, isCord ? 0.55f : 0.72f);
        }

        public void PlayFaultOut()
        {
            _src?.PlayOneShot(_faultBuzz, 0.7f);
        }

        public void PlayPointWon(bool localWon)
        {
            _src?.PlayOneShot(localWon ? _pointWin : _pointLose, 0.65f);
        }

        public void PlayAceFanfare()
        {
            _src?.PlayOneShot(_aceFanfare, 0.85f);
        }

        public void PlayClaySlide()
        {
            if (_src == null || _claySlide == null) return;
            _src.pitch = Random.Range(0.94f, 1.08f);
            _src.PlayOneShot(_claySlide, 0.72f);
            _src.pitch = 1f;
        }

        private static AudioClip MakeClaySlideClip(float duration, float gain)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            var rng = new System.Random(314);
            float lpFast = 0f;
            float lpSlow = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float u = Mathf.Clamp01(t / duration);
                float env = Mathf.Clamp01(u / 0.12f) * Mathf.Pow(1f - u, 1.15f);
                float n = (float)rng.NextDouble() * 2f - 1f;
                float cutoff = Mathf.Lerp(0.42f, 0.18f, u);
                lpFast = Mathf.Lerp(lpFast, n, cutoff);
                lpSlow = Mathf.Lerp(lpSlow, lpFast, 0.16f);
                float grit = lpFast - lpSlow * 0.65f;
                data[i] = Mathf.Clamp(grit * env * gain * 1.45f, -1f, 1f);
            }
            var clip = AudioClip.Create("ClaySlide", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeAceFanfareClip()
        {
            float duration = 0.85f;
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            float[] notes = { 523.25f, 659.25f, 783.99f, 1046.50f }; // C5 -> E5 -> G5 -> C6
            float[] starts = { 0.00f, 0.08f, 0.16f, 0.24f };
            var rng = new System.Random(909);
            float cheerLp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float sig = 0f;
                for (int n = 0; n < notes.Length; n++)
                {
                    if (t >= starts[n])
                    {
                        float lt = t - starts[n];
                        float env = Mathf.Exp(-lt * (n == 3 ? 4.2f : 7.5f));
                        sig += Mathf.Sin(2f * Mathf.PI * notes[n] * t) * env * 0.24f;
                        sig += Mathf.Sin(4f * Mathf.PI * notes[n] * t) * env * 0.06f;
                    }
                }
                // Soft stadium crowd cheer shimmer underneath
                float cheerEnv = Mathf.Clamp01(t / 0.12f) * Mathf.Exp(-t * 2.2f);
                float noise = (float)rng.NextDouble() * 2f - 1f;
                cheerLp = Mathf.Lerp(cheerLp, noise, 0.14f);
                data[i] = Mathf.Clamp(sig + cheerLp * cheerEnv * 0.18f, -1f, 1f);
            }
            var clip = AudioClip.Create("AceFanfare", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public void PlayCountdownTick(bool finalGo)
        {
            if (_src == null) return;
            _src.pitch = finalGo ? 1.35f : 1.0f;
            _src.PlayOneShot(_tick, 0.5f);
            _src.pitch = 1f;
        }

        public void PlayUiClick()
        {
            if (_src == null || _uiClick == null) return;
            _src.pitch = Random.Range(0.96f, 1.06f);
            _src.PlayOneShot(_uiClick, 0.58f);
            _src.pitch = 1f;
        }

        private static AudioClip MakeThwack(float duration, float baseFreq, float gain, float noiseAmt)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            var rng = new System.Random(42);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 32f);
                float tone = Mathf.Sin(2f * Mathf.PI * baseFreq * (1f + 0.6f * Mathf.Exp(-t * 45f)) * t);
                float pop = ((float)rng.NextDouble() * 2f - 1f) * noiseAmt * Mathf.Exp(-t * 60f);
                data[i] = Mathf.Clamp((tone * 0.75f + pop) * env * gain, -1f, 1f);
            }
            var clip = AudioClip.Create("Thwack", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeNoiseSweep(float duration, float gain)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            var rng = new System.Random(77);
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Sin(Mathf.Clamp01(t / duration) * Mathf.PI);
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp = Mathf.Lerp(lp, n, 0.35f);
                data[i] = lp * env * gain;
            }
            var clip = AudioClip.Create("Slice", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeBounce(float duration, float freq)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 36f);
                float f = freq * (1f + 0.4f * Mathf.Exp(-t * 30f));
                data[i] = Mathf.Sin(2f * Mathf.PI * f * t) * env * 0.75f;
            }
            var clip = AudioClip.Create("Bounce", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeTone(float duration, float freq, float gain)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 18f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * gain;
            }
            var clip = AudioClip.Create("Tone", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeDoubleTone(float duration, float f1, float f2, float gain)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            int half = samples / 2;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float f = i < half ? f1 : f2;
                float localT = (i < half ? i : i - half) / (float)SampleRate;
                float env = Mathf.Exp(-localT * 14f);
                data[i] = Mathf.Sin(2f * Mathf.PI * f * t) * env * gain;
            }
            var clip = AudioClip.Create("DoubleTone", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeTriad(float duration, float[] freqs, float gain)
        {
            int samples = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[samples];
            int seg = samples / freqs.Length;
            for (int i = 0; i < samples; i++)
            {
                int idx = Mathf.Min(freqs.Length - 1, i / seg);
                float localT = (i - idx * seg) / (float)SampleRate;
                float env = Mathf.Exp(-localT * 9f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freqs[idx] * (i / (float)SampleRate)) * env * gain;
            }
            var clip = AudioClip.Create("Triad", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
