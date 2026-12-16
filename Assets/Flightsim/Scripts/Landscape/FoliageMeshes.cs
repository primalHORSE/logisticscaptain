using System;
using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// Builds the trees and ground plants from bark tubes and cut-out sprays that
    /// share one texture atlas. All trees stand on y = 0 at their natural size, with
    /// three levels of detail: modelled boughs, a few large sprays, and a solid crown.
    /// </summary>
    public static class FoliageMeshes
    {
        // Atlas layout (2048 x 2048), matched by Tools/landscape_textures.py. Bark strips
        // fill the left quarter; foliage cells are 768 x 512, two across and four up.
        public enum Bark { Ponderosa = 0, Spruce = 1, Aspen = 2, Snag = 3 }
        public enum Cell { PonderosaBough = 0, SpruceBough = 1, AspenSpray = 2, SnagBranch = 3, Sage = 4, Grass = 5, SolidNeedles = 6, SolidAspen = 7 }

        private static Rect2 BarkRect(Bark b) => new Rect2((int)b / 16f + 0.004f, 0.002f, (int)b / 16f + 0.0585f, 0.998f);
        private static Rect2 CellRect(Cell c)
        {
            int i = (int)c, col = i & 1, row = i >> 1;
            const float pad = 0.004f;
            return new Rect2(0.25f + col * 0.375f + pad, row * 0.25f + pad, 0.25f + (col + 1) * 0.375f - pad, (row + 1) * 0.25f - pad);
        }

        private readonly struct Rect2
        {
            public readonly float u0, v0, u1, v1;
            public Rect2(float a, float b, float c, float d) { u0 = a; v0 = b; u1 = c; v1 = d; }
            public Vector2 At(float u, float v) => new Vector2(u0 + (u1 - u0) * u, v0 + (v1 - v0) * v);
        }

        private sealed class Builder
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> t = new List<int>();
            private readonly System.Random rng;
            public Builder(int seed) { rng = new System.Random(seed); }
            public float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();

            public int Add(Vector3 p, Vector3 normal, Vector2 tex)
            {
                v.Add(p); n.Add(normal.normalized); uv.Add(tex);
                return v.Count - 1;
            }

            public void Quad(int a, int b, int c, int d) { t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(d); t.Add(c); }

            /// <summary>Tapered tube through the given centres.</summary>
            public void Tube(Vector3[] centres, float[] radii, int sides, Bark bark)
            {
                Rect2 r = BarkRect(bark);
                int first = v.Count;
                for (int k = 0; k < centres.Length; k++)
                    for (int s = 0; s <= sides; s++)
                    {
                        float a = s / (float)sides * Mathf.PI * 2f;
                        var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        Add(centres[k] + d * radii[k], d + Vector3.up * 0.15f, r.At(s / (float)sides, k / (float)(centres.Length - 1)));
                    }
                for (int k = 0; k < centres.Length - 1; k++)
                    for (int s = 0; s < sides; s++)
                    {
                        int a = first + k * (sides + 1) + s, c = a + sides + 1;
                        Quad(a, c, a + 1, c + 1);
                    }
            }

            /// <summary>
            /// A spray: a bent strip of atlas from <paramref name="root"/> outward, with
            /// normals that swell away from the crown centre so the whole tree shades as one mass.
            /// </summary>
            public void Spray(Vector3 root, Vector3 dir, float length, float width, float droop, float roll, Cell cell, Vector3 crown, int segments)
            {
                Rect2 r = CellRect(cell);
                dir = dir.normalized;
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                side = side.sqrMagnitude < 1e-4f ? Vector3.right : side.normalized;
                Vector3 lift = Vector3.Cross(dir, side);
                side = side * Mathf.Cos(roll) + lift * Mathf.Sin(roll);
                int first = v.Count;
                for (int k = 0; k <= segments; k++)
                {
                    float f = k / (float)segments;
                    Vector3 p = root + dir * (length * f) + Vector3.up * (-droop * length * f * f);
                    for (int e = 0; e < 2; e++)
                    {
                        Vector3 q = p + side * ((e - 0.5f) * width);
                        Add(q, (q - crown).normalized + Vector3.up * 0.55f, r.At(f, e));
                    }
                }
                for (int k = 0; k < segments; k++)
                {
                    int a = first + k * 2;
                    Quad(a, a + 1, a + 2, a + 3);
                }
            }

            /// <summary>Lumpy closed crown for distant trees, wrapped in a solid foliage cell.</summary>
            public void Crown(float y0, float y1, Func<float, float> radius, int sides, int rings, float ragged, Cell cell)
            {
                Rect2 r = CellRect(cell);
                int first = v.Count;
                for (int k = 0; k <= rings; k++)
                {
                    float f = k / (float)rings;
                    for (int s = 0; s <= sides; s++)
                    {
                        int key = s % sides;
                        float jag = 1f + ragged * ((((key * 7 + k * 5) % 4) / 1.5f) - 1f);
                        float a = (key + (k & 1) * 0.5f) / sides * Mathf.PI * 2f;
                        float rad = radius(f) * jag;
                        float y = Mathf.Lerp(y0, y1, f) - (k < rings ? ragged * 0.35f * rad * ((key + k) & 1) : 0f);
                        var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        Add(new Vector3(d.x * rad, y, d.z * rad), d + Vector3.up * (0.25f + 0.7f * f), r.At((s / (float)sides) * 0.9f + 0.05f, f * 0.9f + 0.05f));
                    }
                }
                for (int k = 0; k < rings; k++)
                    for (int s = 0; s < sides; s++)
                    {
                        int a = first + k * (sides + 1) + s, c = a + sides + 1;
                        Quad(a, c, a + 1, c + 1);
                    }
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(v);
                mesh.SetNormals(n);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(t, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }

        private static Vector3 Dir(float azimuth, float pitch)
        {
            float c = Mathf.Cos(pitch);
            return new Vector3(Mathf.Cos(azimuth) * c, Mathf.Sin(pitch), Mathf.Sin(azimuth) * c);
        }

        private static void Trunk(Builder b, float height, float radius, float lean, int sides, int rings, Bark bark, float topRadius = 0.12f)
        {
            var c = new Vector3[rings + 1];
            var r = new float[rings + 1];
            float bx = b.R(-1f, 1f) * lean, bz = b.R(-1f, 1f) * lean;
            for (int k = 0; k <= rings; k++)
            {
                float f = k / (float)rings;
                c[k] = new Vector3(bx * f * f * height, f * height - (k == 0 ? 0.7f : 0f), bz * f * f * height);
                float flare = k == 0 ? 1.35f : 1f;
                r[k] = radius * flare * Mathf.Lerp(1f, topRadius, Mathf.Pow(f, 0.85f));
            }
            b.Tube(c, r, sides, bark);
        }

        private const float Golden = 2.39996f;

        /// <summary>Ponderosa: tall bare orange trunk, then an open, round-shouldered crown of upswept boughs. About 17 m.</summary>
        public static Mesh[] Ponderosa(int variant)
        {
            float H = 17f, start = variant == 0 ? 0.34f : 0.24f;
            float Width(float f) => Mathf.Lerp(2.9f, 1.0f, f * f) * (f < 0.15f ? 0.75f + f * 1.7f : 1f);
            var crown = new Vector3(0f, H * 0.58f, 0f);

            var near = new Builder(11 + variant);
            Trunk(near, H * 0.97f, 0.34f, 0.015f, 8, 7, Bark.Ponderosa);
            const int boughs = 46;
            for (int i = 0; i < boughs; i++)
            {
                float f = (i + near.R(0f, 0.8f)) / boughs;
                float y = H * Mathf.Lerp(start, 0.97f, f), a = i * Golden + near.R(-0.35f, 0.35f);
                float len = Width(f) * near.R(0.72f, 1.18f);
                float pitch = Mathf.Lerp(-0.12f, 0.85f, f) + near.R(-0.15f, 0.15f);
                var root = new Vector3(0f, y, 0f);
                float roll = near.R(-0.5f, 0.5f);
                near.Spray(root, Dir(a, pitch), len, len * 0.78f, 0.10f, roll, Cell.PonderosaBough, crown, 2);
                near.Spray(root, Dir(a + 0.12f, pitch + 0.08f), len * 0.92f, len * 0.62f, 0.06f, roll + 1.45f, Cell.PonderosaBough, crown, 1);
            }

            var mid = new Builder(31 + variant);
            Trunk(mid, H * 0.94f, 0.34f, 0.015f, 4, 2, Bark.Ponderosa);
            for (int i = 0; i < 24; i++)
            {
                float f = (i + 0.4f) / 24f;
                float len = Width(f) * mid.R(0.95f, 1.2f);
                mid.Spray(new Vector3(0f, H * Mathf.Lerp(start, 0.93f, f), 0f), Dir(i * Golden, Mathf.Lerp(-0.05f, 0.8f, f)), len, len * 1.25f, 0.08f, (i % 3 - 1) * 0.6f, Cell.PonderosaBough, crown, 1);
            }

            var far = new Builder(51 + variant);
            Trunk(far, H * 0.5f, 0.36f, 0f, 3, 1, Bark.Ponderosa, 0.6f);
            far.Crown(H * (start + 0.02f), H, f => f >= 1f ? 0.05f : (f <= 0f ? 0.35f : Mathf.Lerp(2.6f, 1.35f, f)), 5, 3, 0.22f, Cell.SolidNeedles);
            return new[] { near.ToMesh("Ponderosa"), mid.ToMesh("Ponderosa LOD1"), far.ToMesh("Ponderosa LOD2") };
        }

        /// <summary>Engelmann spruce and crowded lodgepole: a narrow spire, branched almost to the ground. About 18 m.</summary>
        public static Mesh[] Spruce(int variant)
        {
            float H = 18f, start = variant == 0 ? 0.06f : 0.22f, wide = variant == 0 ? 2.7f : 2.0f;
            var crown = new Vector3(0f, H * 0.40f, 0f);

            var near = new Builder(71 + variant);
            Trunk(near, H * 0.99f, 0.24f, 0.008f, 7, 6, Bark.Spruce, 0.06f);
            const int boughs = 84;
            for (int i = 0; i < boughs; i++)
            {
                float f = Mathf.Pow((i + near.R(0f, 0.9f)) / boughs, 0.92f);
                float len = Mathf.Lerp(wide, 0.34f, f) * near.R(0.78f, 1.15f);
                float pitch = Mathf.Lerp(-0.22f, 0.55f, f);
                near.Spray(new Vector3(0f, H * Mathf.Lerp(start, 0.985f, f), 0f), Dir(i * Golden + near.R(-0.3f, 0.3f), pitch),
                    len, len * Mathf.Lerp(0.72f, 0.95f, f), 0.14f, near.R(-0.45f, 0.45f) + (i % 3 == 2 ? 1.25f : 0f), Cell.SpruceBough, crown, 2);
            }

            var mid = new Builder(91 + variant);
            Trunk(mid, H * 0.97f, 0.24f, 0f, 3, 1, Bark.Spruce, 0.06f);
            for (int i = 0; i < 34; i++)
            {
                float f = (i + 0.3f) / 34f;
                float len = Mathf.Lerp(wide * 1.08f, 0.6f, f);
                mid.Spray(new Vector3(0f, H * Mathf.Lerp(start, 0.96f, f), 0f), Dir(i * Golden, Mathf.Lerp(-0.2f, 0.6f, f)), len, len * 1.2f, 0.14f, (i % 3 - 1) * 0.75f, Cell.SpruceBough, crown, 1);
            }

            var far = new Builder(111 + variant);
            Trunk(far, H * 0.4f, 0.26f, 0f, 3, 1, Bark.Spruce, 0.7f);
            far.Crown(H * start, H, f => f >= 1f ? 0.03f : wide * 0.94f * Mathf.Pow(1f - f, 0.9f), 5, 3, 0.26f, Cell.SolidNeedles);
            return new[] { near.ToMesh("Spruce"), mid.ToMesh("Spruce LOD1"), far.ToMesh("Spruce LOD2") };
        }

        /// <summary>Quaking aspen: slim white trunk under a light oval crown. About 12 m.</summary>
        public static Mesh[] Aspen(int variant)
        {
            float H = 12f, start = 0.40f;
            float Width(float f) => 2.1f * Mathf.Sqrt(Mathf.Clamp01(1.08f - Mathf.Pow(Mathf.Abs(f * 2f - 0.75f) / 1.3f, 2f)));
            var crown = new Vector3(0f, H * 0.66f, 0f);

            var near = new Builder(131 + variant);
            Trunk(near, H * 0.94f, 0.15f, 0.04f, 7, 5, Bark.Aspen, 0.15f);
            const int sprays = 62;
            for (int i = 0; i < sprays; i++)
            {
                float f = (i + near.R(0f, 0.9f)) / sprays;
                float len = Width(f) * near.R(0.6f, 1.08f);
                near.Spray(new Vector3(0f, H * Mathf.Lerp(start, 0.92f, f), 0f), Dir(i * Golden, Mathf.Lerp(0.15f, 1.0f, f) + near.R(-0.2f, 0.2f)),
                    len, len * 0.85f, 0.08f, near.R(-1.3f, 1.3f), Cell.AspenSpray, crown, 1);
            }

            var mid = new Builder(151 + variant);
            Trunk(mid, H * 0.9f, 0.16f, 0.02f, 4, 1, Bark.Aspen, 0.2f);
            for (int i = 0; i < 20; i++)
            {
                float f = (i + 0.4f) / 20f, len = Width(f) * 1.08f;
                mid.Spray(new Vector3(0f, H * Mathf.Lerp(start, 0.86f, f), 0f), Dir(i * Golden, Mathf.Lerp(0.1f, 1.0f, f)), len, len * 1.15f, 0.06f, (i % 3 - 1) * 1.0f, Cell.AspenSpray, crown, 1);
            }

            var far = new Builder(171 + variant);
            Trunk(far, H * 0.55f, 0.18f, 0f, 3, 1, Bark.Aspen, 0.7f);
            far.Crown(H * start, H * 0.99f, f => f >= 1f ? 0.1f : (f <= 0f ? 0.5f : 1.95f * Mathf.Sqrt(Mathf.Clamp01(1.15f - f))), 5, 3, 0.16f, Cell.SolidAspen);
            return new[] { near.ToMesh("Aspen"), mid.ToMesh("Aspen LOD1"), far.ToMesh("Aspen LOD2") };
        }

        /// <summary>Standing dead pine, grey and bare, as the beetles and fires have left across these hills. About 15 m.</summary>
        public static Mesh[] Snag()
        {
            const float H = 15f;
            var crown = new Vector3(0f, H * 0.3f, 0f);
            var near = new Builder(191);
            Trunk(near, H, 0.25f, 0.03f, 7, 6, Bark.Snag, 0.10f);
            for (int i = 0; i < 34; i++)
            {
                float f = (i + near.R(0f, 1f)) / 34f;
                float len = Mathf.Lerp(2.6f, 0.8f, f) * near.R(0.5f, 1.1f);
                near.Spray(new Vector3(0f, H * Mathf.Lerp(0.28f, 0.97f, f), 0f), Dir(i * Golden, Mathf.Lerp(-0.1f, 0.6f, f) + near.R(-0.2f, 0.2f)), len, len * 0.7f, -0.04f, near.R(-1.5f, 1.5f), Cell.SnagBranch, crown, 1);
            }
            var mid = new Builder(201);
            Trunk(mid, H, 0.25f, 0.02f, 4, 2, Bark.Snag, 0.10f);
            for (int i = 0; i < 9; i++)
            {
                float f = (i + 0.5f) / 9f, len = Mathf.Lerp(2.6f, 1f, f);
                mid.Spray(new Vector3(0f, H * Mathf.Lerp(0.3f, 0.9f, f), 0f), Dir(i * Golden, 0.2f), len, len * 0.9f, 0f, (i % 3 - 1) * 1.1f, Cell.SnagBranch, crown, 1);
            }
            var far = new Builder(211);
            Trunk(far, H, 0.30f, 0f, 3, 1, Bark.Snag, 0.15f);
            return new[] { near.ToMesh("Snag"), mid.ToMesh("Snag LOD1"), far.ToMesh("Snag LOD2") };
        }

        /// <summary>A fallen, weather-silvered log lying along +Z. About 8 m.</summary>
        public static Mesh[] Log()
        {
            var b = new Builder(221);
            b.Tube(new[] { new Vector3(0f, 0f, 0f), new Vector3(0.1f, 2.7f, 0f), new Vector3(0f, 5.4f, 0.1f), new Vector3(-0.1f, 8f, 0f) },
                new[] { 0.34f, 0.27f, 0.21f, 0.12f }, 7, Bark.Snag);
            for (int i = 0; i < 9; i++)
                b.Spray(new Vector3(0f, b.R(2.5f, 7.5f), 0f), Dir(b.R(0f, 6.28f), 0.4f), b.R(0.7f, 1.7f), 1.0f, 0f, b.R(-1.5f, 1.5f), Cell.SnagBranch, Vector3.zero, 1);
            // Lay it down: the tube was built upright.
            for (int i = 0; i < b.v.Count; i++)
            {
                Vector3 p = b.v[i], n = b.n[i];
                b.v[i] = new Vector3(p.x, 0.22f - p.z, p.y - 4f);
                b.n[i] = new Vector3(n.x, -n.z, n.y);
            }
            return new[] { b.ToMesh("Log") };
        }

        /// <summary>Upright crossed sprays for grass tufts and sage.</summary>
        public static Mesh Tuft(Cell cell, int blades, float width, float height, float splay)
        {
            Rect2 r = CellRect(cell);
            var b = new Builder(231 + (int)cell);
            for (int i = 0; i < blades; i++)
            {
                float a = (i + b.R(-0.2f, 0.2f)) / blades * Mathf.PI;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var push = new Vector3(-d.z, 0f, d.x) * b.R(-splay, splay);
                // Grass takes its light from the ground it stands on, so tufts melt into the meadow.
                int p = b.Add(d * (-width * 0.5f), Vector3.up + push * 0.4f, r.At(0f, 0f));
                int q = b.Add(d * (width * 0.5f), Vector3.up + push * 0.4f, r.At(1f, 0f));
                int s = b.Add(d * (-width * 0.5f) + Vector3.up * height + push, Vector3.up + push * 0.4f, r.At(0f, 1f));
                int t = b.Add(d * (width * 0.5f) + Vector3.up * height + push, Vector3.up + push * 0.4f, r.At(1f, 1f));
                b.Quad(p, s, q, t);
            }
            return b.ToMesh(cell.ToString());
        }
    }
}
