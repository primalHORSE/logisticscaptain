using UnityEngine;

namespace LogisticCaptain.Graphics
{
    /// <summary>
    /// Generates the airframe and terrain textures at runtime: painted skin with
    /// panel lines and rivets (colour + normal), rotor-blade skin with warning
    /// bands, and Sobel normals derived from a noise height field for the terrain.
    /// Everything is deterministic so the look survives scene reloads.
    /// </summary>
    public static class ProceduralTextures
    {
        /// <summary>Tiling painted-metal skin: panel tint variation, panel-line seams and rivets.</summary>
        public static Texture2D PaintSkin(Color baseColor, int size = 1024, int panels = 4, int seed = 7)
        {
            var rng = new System.Random(seed);
            float[] panelTint = new float[panels * panels];
            for (int i = 0; i < panelTint.Length; i++) panelTint[i] = (float)(rng.NextDouble() * 2.0 - 1.0);

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;

            var px = new Color[size * size];
            float cell = size / (float)panels;
            float lineW = Mathf.Max(1.5f, size / 340f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Per-panel value variation + faint horizontal weather streaks.
                    int pi = (y / (int)cell) * panels + (x / (int)cell);
                    float tint = 1f + panelTint[pi] * 0.05f;
                    float streak = Mathf.Sin(x * 0.9f + Mathf.Sin(y * 0.05f) * 3f) * 0.008f;

                    // Dark seam where a panel line runs (wrap-safe grid).
                    float fx = x % cell, fy = y % cell;
                    float seam = 0f;
                    float d = Mathf.Min(Mathf.Min(fx, cell - fx), Mathf.Min(fy, cell - fy));
                    if (d < lineW) seam = 1f - d / lineW;

                    // Rivet dots along the seams.
                    float rivet = 0f;
                    float along = (x + y) % (int)(cell * 0.5f);
                    float rd = Mathf.Min(along, (int)(cell * 0.5f) - along);
                    if (d < lineW * 2.2f && rd < size / 260f) rivet = 0.5f;

                    float v = tint + streak - seam * 0.35f + rivet * 0.12f;
                    Color c = baseColor * v;
                    c.a = 1f;
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        /// <summary>Normal map matching <see cref="PaintSkin"/>: engraved seams, rivet bumps, brushed micro-noise.</summary>
        public static Texture2D SkinNormal(int size = 1024, int panels = 4, int seed = 7)
        {
            var rng = new System.Random(seed * 31 + 5);
            float[] panelBump = new float[panels * panels];
            for (int i = 0; i < panelBump.Length; i++) panelBump[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.15f;

            // Height field: panel step edges, rivet domes and fine noise.
            var h = new float[size, size];
            float cell = size / (float)panels;
            float lineW = Mathf.Max(1.5f, size / 340f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int pi = (y / (int)cell) * panels + (x / (int)cell);
                    float fx = x % cell, fy = y % cell;
                    float d = Mathf.Min(Mathf.Min(fx, cell - fx), Mathf.Min(fy, cell - fy));
                    float seamDip = d < lineW ? -(1f - d / lineW) * 0.8f : 0f;
                    float rivet = 0f;
                    float along = (x + y) % (int)(cell * 0.5f);
                    float rd = Mathf.Min(along, (int)(cell * 0.5f) - along);
                    if (d < lineW * 2.2f && rd < size / 260f) rivet = 0.6f;
                    h[x, y] = panelBump[pi] + seamDip + rivet + (float)(rng.NextDouble() * 0.06 - 0.03);
                }
            }
            return NormalFromHeight(h, size);
        }

        /// <summary>Sobel a height field into a tangent-space normal map.</summary>
        public static Texture2D NormalFromHeight(float[,] h, int size, float strength = 1f)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true); // linear: normals are data, not colour
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                int yp = (y + 1) % size, ym = (y + size - 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xp = (x + 1) % size, xm = (x + size - 1) % size;
                    float dx = (h[xp, y] - h[xm, y]) * strength;
                    float dy = (h[x, yp] - h[x, ym]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f / (size * 0.05f));
                    px[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// Rotor-blade skin running along the span (U): dark composite root, a
        /// warning band near the tip and a light tip cap.
        /// </summary>
        public static Texture2D BladeSkin(Color baseColor, bool hasWarningBand = true)
        {
            const int w = 512, h = 16;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            Color band = new Color(0.85f, 0.75f, 0.1f);
            Color tip = new Color(0.8f, 0.8f, 0.82f);
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);
                Color c = baseColor * (0.85f + 0.3f * u); // blades brighten toward the tip
                if (hasWarningBand && u > 0.82f && u < 0.9f) c = band;
                if (u > 0.965f) c = tip;
                for (int y = 0; y < h; y++) px[y * w + x] = c;
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// Two-tone noise colour texture plus its Sobel normal, used as a terrain
        /// TerrainLayer pair so splats get relief under the sun.
        /// </summary>
        public static void MakeTerrainLayerTextures(out Texture2D diffuse, out Texture2D normal,
            Color a, Color b, int seed, int size = 512)
        {
            diffuse = NoiseColor(a, b, seed, size, out float[,] height);
            normal = NormalFromHeight(height, size, strength: size * 0.02f);
        }

        private static Texture2D NoiseColor(Color a, Color b, int seed, int size, out float[,] height)
        {
            // Value noise, four octaves, wrapping so it tiles.
            var rng = new System.Random(seed);
            int lattice = 16;
            float[,] grid = new float[lattice + 1, lattice + 1];
            for (int i = 0; i <= lattice; i++)
                for (int j = 0; j <= lattice; j++)
                    grid[i, j] = (float)rng.NextDouble();
            grid[lattice, 0] = grid[0, 0]; grid[0, lattice] = grid[0, 0];
            grid[lattice, lattice] = grid[0, 0];

            height = new float[size, size];
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float v = 0f, amp = 0.55f, freq = 1f;
                    for (int o = 0; o < 4; o++)
                    {
                        v += amp * SampleBilinear(grid, lattice, x / (float)size * lattice * freq, y / (float)size * lattice * freq);
                        amp *= 0.5f; freq *= 2f;
                    }
                    v = Mathf.Clamp01(v);
                    height[x, y] = v;
                    px[y * size + x] = Color.Lerp(a, b, v);
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static float SampleBilinear(float[,] grid, int lattice, float gx, float gy)
        {
            gx = Mathf.Repeat(gx, lattice); gy = Mathf.Repeat(gy, lattice);
            int x0 = (int)gx, y0 = (int)gy;
            int x1 = (x0 + 1) % (lattice + 1), y1 = (y0 + 1) % (lattice + 1);
            float fx = gx - x0, fy = gy - y0;
            return Mathf.Lerp(Mathf.Lerp(grid[x0, y0], grid[x1, y0], fx),
                              Mathf.Lerp(grid[x0, y1], grid[x1, y1], fx), fy);
        }
    }
}