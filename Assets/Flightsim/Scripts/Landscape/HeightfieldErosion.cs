using System;
using System.Threading.Tasks;

namespace LogisticCaptain.Landscape
{
    /// <summary>Weathering passes over a metre heightfield. Deterministic: same input, same output.</summary>
    public static class HeightfieldErosion
    {
        /// <summary>
        /// Rain. Each droplet rolls downhill, cutting where it runs fast and dropping
        /// sediment where it slows, which carves the draws and fans of real hillsides.
        /// <paramref name="hardness"/> (0..1, same layout) protects bare granite.
        /// </summary>
        public static void Hydraulic(float[,] h, float[,] hardness, float cell, int droplets, int seed)
        {
            int res = h.GetLength(0);
            const int MaxSteps = 42;
            const float Inertia = 0.06f, Capacity = 5.5f, Erode = 0.28f, Deposit = 0.22f, Evaporate = 0.022f;
            for (int i = 0; i < droplets; i++)
            {
                float px = 2f + LandscapeNoise.Hash01(i, 1, seed) * (res - 5);
                float pz = 2f + LandscapeNoise.Hash01(i, 2, seed) * (res - 5);
                float dx = 0f, dz = 0f, speed = 1f, water = 1f, sediment = 0f;
                for (int s = 0; s < MaxSteps; s++)
                {
                    int x = (int)px, z = (int)pz;
                    float u = px - x, v = pz - z;
                    float h00 = h[z, x], h10 = h[z, x + 1], h01 = h[z + 1, x], h11 = h[z + 1, x + 1];
                    float gx = ((h10 - h00) * (1 - v) + (h11 - h01) * v) / cell;
                    float gz = ((h01 - h00) * (1 - u) + (h11 - h10) * u) / cell;
                    float here = h00 * (1 - u) * (1 - v) + h10 * u * (1 - v) + h01 * (1 - u) * v + h11 * u * v;

                    dx = dx * Inertia - gx * (1 - Inertia);
                    dz = dz * Inertia - gz * (1 - Inertia);
                    float len = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-4f) break;
                    dx /= len; dz /= len;
                    float nx = px + dx, nz = pz + dz;
                    if (nx < 2 || nz < 2 || nx > res - 3 || nz > res - 3) break;

                    int x2 = (int)nx, z2 = (int)nz;
                    float u2 = nx - x2, v2 = nz - z2;
                    float next = h[z2, x2] * (1 - u2) * (1 - v2) + h[z2, x2 + 1] * u2 * (1 - v2)
                               + h[z2 + 1, x2] * (1 - u2) * v2 + h[z2 + 1, x2 + 1] * u2 * v2;
                    float drop = here - next;

                    float carry = Math.Max(drop / cell, 0.01f) * speed * water * Capacity;
                    if (drop < 0f || sediment > carry)
                    {
                        float put = drop < 0f ? Math.Min(-drop, sediment) : (sediment - carry) * Deposit;
                        sediment -= put;
                        Spread(h, x, z, u, v, put);
                    }
                    else
                    {
                        float soft = 1f - 0.94f * hardness[z, x];
                        float take = Math.Min((carry - sediment) * Erode, drop) * soft;
                        sediment += take;
                        // Cut a soft channel rather than a one-cell slot.
                        for (int oz = -1; oz <= 1; oz++)
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                float w = ox == 0 && oz == 0 ? 0.28f : (ox == 0 || oz == 0 ? 0.12f : 0.06f);
                                h[z + oz, x + ox] -= take * w;
                            }
                    }
                    speed = (float)Math.Sqrt(Math.Max(0f, speed * speed + drop * 0.6f));
                    if (speed > 6f) speed = 6f;
                    water *= 1f - Evaporate;
                    px = nx; pz = nz;
                }
            }
        }

        private static void Spread(float[,] h, int x, int z, float u, float v, float amount)
        {
            h[z, x] += amount * (1 - u) * (1 - v);
            h[z, x + 1] += amount * u * (1 - v);
            h[z + 1, x] += amount * (1 - u) * v;
            h[z + 1, x + 1] += amount * u * v;
        }

        /// <summary>
        /// Talus: soil steeper than its angle of repose slides to the lower neighbours.
        /// Reads one buffer and writes another, so every pass conserves material.
        /// </summary>
        public static void Thermal(ref float[,] h, float[,] hardness, float cell, int passes)
        {
            int res = h.GetLength(0);
            float[,] src = h, dst = new float[res, res];
            float repose = 0.78f * cell; // tan(38 deg)
            for (int p = 0; p < passes; p++)
            {
                float[,] a = src, b = dst;
                Parallel.For(0, res, z =>
                {
                    for (int x = 0; x < res; x++)
                    {
                        float c = a[z, x];
                        float move = 0f;
                        // Flux across each edge is antisymmetric, so what leaves one cell arrives in the next.
                        if (x > 0) move += Flux(a[z, x - 1], c, hardness[z, x - 1], hardness[z, x], repose);
                        if (x < res - 1) move += Flux(a[z, x + 1], c, hardness[z, x + 1], hardness[z, x], repose);
                        if (z > 0) move += Flux(a[z - 1, x], c, hardness[z - 1, x], hardness[z, x], repose);
                        if (z < res - 1) move += Flux(a[z + 1, x], c, hardness[z + 1, x], hardness[z, x], repose);
                        b[z, x] = c + move;
                    }
                });
                float[,] t = src; src = dst; dst = t;
            }
            h = src;
        }

        private static float Flux(float other, float self, float hardOther, float hardSelf, float repose)
        {
            float d = other - self;
            if (d > repose) return (d - repose) * 0.2f * (1f - 0.97f * hardOther);
            if (d < -repose) return (d + repose) * 0.2f * (1f - 0.97f * hardSelf);
            return 0f;
        }
    }
}
