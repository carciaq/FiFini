using System;

namespace Fifini.Core.Game
{
    /// <summary>The game's sound cues (G3b). File names in <c>Art/Audio</c>: see <see cref="GameFeelSynth.FileName"/>.</summary>
    public enum GameFeelSound
    {
        Kick,
        Net,
        Post,
        Bounce,
        CrowdLoop,
        CrowdCheer,
        CrowdGroan,
        Whistle,
        UiClick,
    }

    /// <summary>
    /// G3b: placeholder sounds synthesised from code, so the game has audio before real (free-licensed) recordings are
    /// dropped into <c>Assets/_Project/Art/Audio</c>. Mono samples in −1..1, deterministic (seeded noise).
    /// Runtime turns them into <c>AudioClip</c>s once at start-up.
    /// </summary>
    public static class GameFeelSynth
    {
        public const int DefaultSampleRate = 22050;

        public static readonly GameFeelSound[] All =
        {
            GameFeelSound.Kick, GameFeelSound.Net, GameFeelSound.Post, GameFeelSound.Bounce, GameFeelSound.CrowdLoop,
            GameFeelSound.CrowdCheer, GameFeelSound.CrowdGroan, GameFeelSound.Whistle, GameFeelSound.UiClick,
        };

        /// <summary>File name without extension expected in <c>Assets/_Project/Art/Audio</c> (.wav or .ogg).</summary>
        public static string FileName(GameFeelSound sound)
        {
            switch (sound)
            {
                case GameFeelSound.Kick: return "kick";
                case GameFeelSound.Net: return "net";
                case GameFeelSound.Post: return "post";
                case GameFeelSound.Bounce: return "bounce";
                case GameFeelSound.CrowdLoop: return "crowd_loop";
                case GameFeelSound.CrowdCheer: return "crowd_cheer";
                case GameFeelSound.CrowdGroan: return "crowd_groan";
                case GameFeelSound.Whistle: return "whistle";
                case GameFeelSound.UiClick: return "ui_click";
                default: return sound.ToString().ToLowerInvariant();
            }
        }

        /// <summary>True for sounds meant to loop seamlessly.</summary>
        public static bool Loops(GameFeelSound sound) => sound == GameFeelSound.CrowdLoop;

        /// <summary>Length of the placeholder, seconds.</summary>
        public static float Duration(GameFeelSound sound)
        {
            switch (sound)
            {
                case GameFeelSound.Kick: return 0.18f;
                case GameFeelSound.Net: return 0.45f;
                case GameFeelSound.Post: return 0.8f;
                case GameFeelSound.Bounce: return 0.14f;
                case GameFeelSound.CrowdLoop: return 4f;
                case GameFeelSound.CrowdCheer: return 2.6f;
                case GameFeelSound.CrowdGroan: return 1.6f;
                case GameFeelSound.Whistle: return 0.95f;
                case GameFeelSound.UiClick: return 0.04f;
                default: return 0.1f;
            }
        }

        public static int SampleCount(GameFeelSound sound, int sampleRate) =>
            System.Math.Max(1, (int)MathF.Round(Duration(sound) * System.Math.Max(1000, sampleRate)));

        /// <summary>Renders <paramref name="sound"/> into a new buffer (mono, peak ≤ 1).</summary>
        public static float[] Render(GameFeelSound sound, int sampleRate = DefaultSampleRate)
        {
            sampleRate = System.Math.Max(1000, sampleRate);
            var buffer = new float[SampleCount(sound, sampleRate)];
            switch (sound)
            {
                case GameFeelSound.Kick: Thump(buffer, sampleRate, 130f, 48f, 28f, 0.9f, 0.35f, 11); break;
                case GameFeelSound.Bounce: Thump(buffer, sampleRate, 95f, 40f, 35f, 0.7f, 0.15f, 23); break;
                case GameFeelSound.Net: Net(buffer, sampleRate); break;
                case GameFeelSound.Post: Post(buffer, sampleRate); break;
                case GameFeelSound.CrowdLoop: CrowdLoop(buffer, sampleRate); break;
                case GameFeelSound.CrowdCheer: Cheer(buffer, sampleRate); break;
                case GameFeelSound.CrowdGroan: Groan(buffer, sampleRate); break;
                case GameFeelSound.Whistle: Whistle(buffer, sampleRate); break;
                case GameFeelSound.UiClick: Click(buffer, sampleRate); break;
            }
            Normalize(buffer, sound == GameFeelSound.CrowdLoop ? 0.6f : 0.9f);
            return buffer;
        }

        // ------------------------------------------------------------------------------------------------------
        // Voices

        /// <summary>Short low thump: sine sweeping from <paramref name="f0"/> to <paramref name="f1"/> Hz with an
        /// exponential decay, plus a click of filtered noise at the start.</summary>
        static void Thump(float[] b, int sr, float f0, float f1, float decay, float tone, float click, uint seed)
        {
            var rng = new Noise(seed);
            float phase = 0f, lp = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                float f = f1 + (f0 - f1) * MathF.Exp(-t * 40f);
                phase += 2f * MathF.PI * f / sr;
                float body = MathF.Sin(phase) * MathF.Exp(-t * decay) * tone;
                lp += (rng.Next() - lp) * 0.35f;
                float clk = lp * MathF.Exp(-t * 300f) * click;
                b[i] = (body + clk) * Fade(i, b.Length, sr, 0.0015f);
            }
        }

        static void Net(float[] b, int sr)
        {
            var rng = new Noise(37);
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                float n = rng.Next();
                lp += (n - lp) * 0.5f;
                lp2 += (lp - lp2) * 0.08f;
                float band = lp - lp2;   // soft band-pass "swish"
                float env = (1f - MathF.Exp(-t * 120f)) * MathF.Exp(-t * 7f);
                float thud = MathF.Sin(2f * MathF.PI * 70f * t) * MathF.Exp(-t * 25f) * 0.3f;
                b[i] = (band * 1.6f * env + thud) * Fade(i, b.Length, sr, 0.002f);
            }
        }

        static void Post(float[] b, int sr)
        {
            var rng = new Noise(41);
            // Inharmonic partials of a struck metal tube.
            float[] freq = { 523f, 1347f, 2213f, 3170f };
            float[] amp = { 1f, 0.6f, 0.35f, 0.2f };
            float[] dec = { 4.5f, 6f, 9f, 13f };
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                float s = 0f;
                for (int k = 0; k < freq.Length; k++) s += MathF.Sin(2f * MathF.PI * freq[k] * t) * amp[k] * MathF.Exp(-t * dec[k]);
                float clk = rng.Next() * MathF.Exp(-t * 250f) * 0.8f;
                b[i] = (s * 0.5f + clk) * Fade(i, b.Length, sr, 0.004f);
            }
        }

        /// <summary>Crowd murmur: low-passed noise with slow swells; the last 0.5 s are cross-faded into the start so the
        /// clip loops without a click.</summary>
        static void CrowdLoop(float[] b, int sr)
        {
            int fade = System.Math.Min(b.Length / 4, sr / 2);
            int n = b.Length + fade;
            var raw = new float[n];
            CrowdNoise(raw, sr, 53, 0.12f, 0.03f);
            for (int i = 0; i < b.Length; i++) b[i] = raw[i];
            // Cross-fade: the tail beyond the loop length overlaps the start.
            for (int i = 0; i < fade; i++)
            {
                float w = i / (float)fade;
                b[i] = raw[b.Length + i] * (1f - w) + raw[i] * w;
            }
        }

        static void Cheer(float[] b, int sr)
        {
            CrowdNoise(b, sr, 59, 0.3f, 0.05f);
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                float env = GameFeelMath.Smooth01(t / 0.35f) * (t < 1.2f ? 1f : MathF.Exp(-(t - 1.2f) * 1.6f));
                b[i] *= env * Fade(i, b.Length, sr, 0.05f);
            }
        }

        static void Groan(float[] b, int sr)
        {
            CrowdNoise(b, sr, 61, 0.08f, 0.02f);
            float phase = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                // A falling vowel-ish tone under the murmur ("ooh").
                float f = 220f - 70f * (t / Duration(GameFeelSound.CrowdGroan));
                phase += 2f * MathF.PI * f / sr;
                float tone = (MathF.Sin(phase) + 0.4f * MathF.Sin(2f * phase)) * 0.08f;
                float env = GameFeelMath.Smooth01(t / 0.15f) * MathF.Exp(-t * 1.3f);
                b[i] = (b[i] + tone) * env * Fade(i, b.Length, sr, 0.05f);
            }
        }

        static void Whistle(float[] b, int sr)
        {
            // Short blast, gap, long blast; a fast trill between two tones (the pea in the whistle).
            float phase = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                bool on = t < 0.22f || (t > 0.3f && t < 0.92f);
                if (!on) { b[i] = 0f; continue; }
                float trill = 0.5f + 0.5f * MathF.Sin(2f * MathF.PI * 28f * t);
                float f = 2900f + 350f * trill;
                phase += 2f * MathF.PI * f / sr;
                float local = t < 0.22f ? t : t - 0.3f;
                float end = t < 0.22f ? 0.22f - t : 0.92f - t;
                float env = MathF.Min(1f, local / 0.012f) * MathF.Min(1f, end / 0.02f);
                b[i] = MathF.Sin(phase) * env * (0.85f + 0.15f * trill);
            }
        }

        static void Click(float[] b, int sr)
        {
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)sr;
                b[i] = MathF.Sin(2f * MathF.PI * 1800f * t) * MathF.Exp(-t * 150f) * Fade(i, b.Length, sr, 0.001f);
            }
        }

        /// <summary>Murmur of many voices: noise through a one-pole low-pass (<paramref name="cutoff"/> as a 0..1
        /// coefficient), amplitude-modulated by slow random swells.</summary>
        static void CrowdNoise(float[] b, int sr, uint seed, float cutoff, float swellRate)
        {
            var rng = new Noise(seed);
            float lp = 0f, lp2 = 0f, swell = 0.7f, swellTarget = 0.7f;
            int swellEvery = System.Math.Max(1, sr / 4);
            for (int i = 0; i < b.Length; i++)
            {
                if (i % swellEvery == 0) swellTarget = 0.55f + 0.45f * (rng.Next() * 0.5f + 0.5f);
                swell += (swellTarget - swell) * swellRate * 0.01f;
                lp += (rng.Next() - lp) * cutoff;
                lp2 += (lp - lp2) * cutoff;
                b[i] = lp2 * swell;
            }
        }

        // ------------------------------------------------------------------------------------------------------
        // Utilities

        /// <summary>Linear fade-in / fade-out of <paramref name="seconds"/> at both ends (no clicks).</summary>
        static float Fade(int i, int n, int sr, float seconds)
        {
            float len = MathF.Max(1f, seconds * sr);
            return MathF.Min(1f, MathF.Min(i / len, (n - 1 - i) / len));
        }

        static void Normalize(float[] b, float peak)
        {
            float max = 0f;
            for (int i = 0; i < b.Length; i++) max = MathF.Max(max, MathF.Abs(b[i]));
            if (!(max > 1e-6f)) return;
            float k = peak / max;
            for (int i = 0; i < b.Length; i++) b[i] *= k;
        }

        /// <summary>xorshift32 white noise in −1..1 (deterministic per seed).</summary>
        struct Noise
        {
            uint _s;
            public Noise(uint seed) { _s = seed == 0 ? 0x9E3779B9u : seed * 2654435761u; }

            public float Next()
            {
                _s ^= _s << 13;
                _s ^= _s >> 17;
                _s ^= _s << 5;
                return (_s >> 8) * (2f / 16777216f) - 1f;
            }
        }
    }
}
