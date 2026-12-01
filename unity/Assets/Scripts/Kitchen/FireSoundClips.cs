using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// ガスコンロの音を、コードで作る（ざーっという音＝ノイズを、こもらせたり、大きさを変えたりして作る）。
    /// 乱数の種を決めてあるので、毎回同じ音になる。
    /// </summary>
    public static class FireSoundClips
    {
        const int SampleRate = 44100;

        /// <summary>ゴーというガスの音（2 秒。つなぎ目がわからないように、くり返して鳴らせる）</summary>
        public static AudioClip Roar()
        {
            const float seconds = 2f;
            const float overlapSeconds = 0.25f;
            int length = (int)(seconds * SampleRate);
            int overlap = (int)(overlapSeconds * SampleRate);

            float[] noise = MuffledNoise(length + overlap, seed: 1, muffle: 0.06f);

            // 終わりの部分を始めに重ねて、くり返したときのつなぎ目をなめらかにする
            var samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                samples[i] = noise[i];
                if (i < overlap)
                {
                    float t = (float)i / overlap;
                    samples[i] = noise[i] * t + noise[length + i] * (1 - t);
                }
            }
            Normalize(samples, 0.8f);
            return MakeClip("GasRoar", samples);
        }

        /// <summary>点火：カチ、カチ、ボッ（0.7 秒）</summary>
        public static AudioClip Ignition()
        {
            var samples = new float[(int)(0.7f * SampleRate)];
            AddClick(samples, 0.00f, 0.6f, seed: 2);
            AddClick(samples, 0.08f, 0.6f, seed: 3);
            AddWhoosh(samples, 0.15f);
            Normalize(samples, 0.9f);
            return MakeClip("GasIgnition", samples);
        }

        /// <summary>つまみのカチッ（0.1 秒）</summary>
        public static AudioClip Click()
        {
            var samples = new float[(int)(0.1f * SampleRate)];
            AddClick(samples, 0, 1, seed: 4);
            Normalize(samples, 0.7f);
            return MakeClip("KnobClick", samples);
        }

        // ---- 部品 ----

        /// <summary>カチッ：ごく短いノイズと、高い音の「チッ」</summary>
        static void AddClick(float[] samples, float startSeconds, float volume, int seed)
        {
            var random = new System.Random(seed);
            int start = (int)(startSeconds * SampleRate);
            int length = (int)(0.02f * SampleRate);
            for (int i = 0; i < length && start + i < samples.Length; i++)
            {
                float t = (float)i / SampleRate;
                float envelope = Mathf.Exp(-t / 0.003f);
                float noise = (float)(random.NextDouble() * 2 - 1);
                float tick = Mathf.Sin(2 * Mathf.PI * 2800 * t);
                samples[start + i] += volume * envelope * (0.7f * noise + 0.5f * tick);
            }
        }

        /// <summary>ボッ：こもったノイズが急に大きくなって消えていく音と、低い「ドン」</summary>
        static void AddWhoosh(float[] samples, float startSeconds)
        {
            int start = (int)(startSeconds * SampleRate);
            float[] noise = MuffledNoise(samples.Length - start, seed: 5, muffle: 0.12f);
            Normalize(noise, 1);
            for (int i = 0; i < noise.Length; i++)
            {
                float t = (float)i / SampleRate;
                float attack = Mathf.Clamp01(t / 0.015f);
                float envelope = attack * Mathf.Exp(-t / 0.13f);
                float thump = Mathf.Sin(2 * Mathf.PI * 70 * t) * Mathf.Exp(-t / 0.06f);
                samples[start + i] += envelope * noise[i] + 0.6f * thump * attack;
            }
        }

        /// <summary>こもったノイズ（muffle が小さいほど、低くこもった音になる）</summary>
        static float[] MuffledNoise(int length, int seed, float muffle)
        {
            var random = new System.Random(seed);
            var samples = new float[length];
            float first = 0, second = 0;
            for (int i = 0; i < length; i++)
            {
                float white = (float)(random.NextDouble() * 2 - 1);
                // 2 回なめらかにして、高い音を落とす
                first += muffle * (white - first);
                second += muffle * (first - second);
                samples[i] = second;
            }
            return samples;
        }

        /// <summary>いちばん大きい所が peak になるように、全体の大きさをそろえる</summary>
        static void Normalize(float[] samples, float peak)
        {
            float max = 0;
            foreach (float s in samples) max = Mathf.Max(max, Mathf.Abs(s));
            if (max <= 0) return;
            for (int i = 0; i < samples.Length; i++) samples[i] *= peak / max;
        }

        static AudioClip MakeClip(string name, float[] samples)
        {
            var clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
