using System;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// Deterministic, allocation-free noise. Pure managed maths with no Unity calls,
    /// so every function here is safe to run from worker threads.
    /// </summary>
    public static class LandscapeNoise
    {
        public static uint Hash(int x, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393) ^ (uint)(z * 668265263) ^ (uint)(seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                h = (h ^ (h >> 16)) * 2246822519u;
                return h ^ (h >> 13);
            }
        }

        /// <summary>Uniform 0..1 from a lattice point.</summary>
        public static float Hash01(int x, int z, int seed) => (Hash(x, z, seed) & 0xffffff) / (float)0x1000000;

        private static float Grad(uint h, float dx, float dz)
        {
            switch (h & 7u)
            {
                case 0: return dx + dz;
                case 1: return dx - dz;
                case 2: return -dx + dz;
                case 3: return -dx - dz;
                case 4: return 1.41421356f * dx;
                case 5: return -1.41421356f * dx;
                case 6: return 1.41421356f * dz;
                default: return -1.41421356f * dz;
            }
        }

        private static int Floor(float v)
        {
            int i = (int)v;
            return v < i ? i - 1 : i;
        }

        /// <summary>Gradient noise, roughly -1..1.</summary>
        public static float Noise(float x, float z, int seed)
        {
            int xi = Floor(x), zi = Floor(z);
            float fx = x - xi, fz = z - zi;
            float u = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
            float v = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);
            float a = Grad(Hash(xi, zi, seed), fx, fz);
            float b = Grad(Hash(xi + 1, zi, seed), fx - 1f, fz);
            float c = Grad(Hash(xi, zi + 1, seed), fx, fz - 1f);
            float d = Grad(Hash(xi + 1, zi + 1, seed), fx - 1f, fz - 1f);
            float ab = a + (b - a) * u;
            float cd = c + (d - c) * u;
            return (ab + (cd - ab) * v) * 1.1f;
        }

        /// <summary>Fractal sum, roughly -1..1. Each octave is rotated so no grid shows through.</summary>
        public static float Fbm(float x, float z, int octaves, int seed, float gain = 0.5f)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += Noise(x, z, seed + o * 101) * amp;
                norm += amp;
                amp *= gain;
                float nx = x * 1.6f + z * 1.2f;
                z = z * 1.6f - x * 1.2f;
                x = nx;
            }
            return sum / norm * 1.5f;
        }

        /// <summary>Ridged multifractal, 0..1: sharp crests whose detail fades on the valley floors.</summary>
        public static float Ridged(float x, float z, int octaves, int seed, float gain = 0.5f)
        {
            float sum = 0f, amp = 1f, norm = 0f, weight = 1f;
            for (int o = 0; o < octaves; o++)
            {
                float s = 1f - Math.Abs(Noise(x, z, seed + o * 131));
                s *= s * weight;
                weight = Clamp01(s * 1.8f);
                sum += s * amp;
                norm += amp;
                amp *= gain;
                float nx = x * 1.6f + z * 1.2f;
                z = z * 1.6f - x * 1.2f;
                x = nx;
            }
            return sum / norm;
        }

        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        public static float Smooth(float a, float b, float v)
        {
            float t = Clamp01((v - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Smooth maximum: the larger value with a rounded join <paramref name="k"/> metres wide.</summary>
        public static float SmoothMax(float a, float b, float k)
        {
            float h = Clamp01(0.5f + 0.5f * (a - b) / k);
            return b + (a - b) * h + k * h * (1f - h);
        }
    }
}
