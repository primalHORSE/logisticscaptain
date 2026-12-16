using System.Collections.Generic;
using UnityEngine;
using static LogisticCaptain.Landscape.LandscapeNoise;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// Granite, weathered the way Red Feather granite weathers: blocks bounded by joint
    /// planes whose corners have rotted round. Each stone is a sphere cut by a handful of
    /// planes with softened intersections, plus fine relief, so no two facets match.
    /// Unit size: roughly -0.5..0.5 on every axis.
    /// </summary>
    public static class RockMeshes
    {
        public enum Form { Corestone, Block, Slab, Pillar, Egg }

        /// <summary>The same stone at three levels of detail (5120, 320 and 80 triangles).</summary>
        public static Mesh[] Build(Form form, int seed)
        {
            return new[] { Stone(form, seed, 4), Stone(form, seed, 2), Stone(form, seed, 1) };
        }

        private static Mesh Stone(Form form, int seed, int subdivisions)
        {
            Icosphere(subdivisions, out List<Vector3> dirs, out List<int> tris);

            Vector3 size; float soft; int extraCuts; float lumps, fissures;
            switch (form)
            {
                case Form.Block: size = new Vector3(0.50f, 0.47f, 0.45f); soft = 44f; extraCuts = 6; lumps = 0.022f; fissures = 0.09f; break;
                case Form.Slab: size = new Vector3(0.50f, 0.19f, 0.42f); soft = 30f; extraCuts = 5; lumps = 0.025f; fissures = 0.03f; break;
                case Form.Pillar: size = new Vector3(0.30f, 0.50f, 0.28f); soft = 40f; extraCuts = 6; lumps = 0.022f; fissures = 0.11f; break;
                case Form.Egg: size = new Vector3(0.50f, 0.36f, 0.42f); soft = 7f; extraCuts = 3; lumps = 0.030f; fissures = 0.03f; break;
                default: size = new Vector3(0.50f, 0.42f, 0.46f); soft = 18f; extraCuts = 7; lumps = 0.028f; fissures = 0.06f; break;
            }

            // Three joint sets at near right angles, then a few odd fractures.
            var n = new List<Vector3>();
            var d = new List<float>();
            void Cut(Vector3 normal, float dist) { n.Add(normal.normalized); d.Add(dist); }
            float J(int i) => Hash01(i, seed, 77) - 0.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                Cut(new Vector3(side, J(1) * 0.28f, J(2) * 0.30f), size.x * (1f + J(3 + side) * 0.20f));
                Cut(new Vector3(J(6) * 0.22f, side, J(7) * 0.22f), size.y * (1f + J(9 + side) * 0.16f));
                Cut(new Vector3(J(12) * 0.30f, J(13) * 0.24f, side), size.z * (1f + J(15 + side) * 0.20f));
            }
            for (int i = 0; i < extraCuts; i++)
                Cut(new Vector3(J(20 + i * 3), J(21 + i * 3) * 0.8f + 0.12f, J(22 + i * 3)), Mathf.Lerp(0.40f, 0.52f, Hash01(i, seed, 78)) * (size.x + size.y + size.z) / 1.45f);

            var v = new Vector3[dirs.Count];
            for (int i = 0; i < dirs.Count; i++)
            {
                Vector3 dir = dirs[i];
                // Smooth minimum over the plane distances along this ray: high exponent = crisp edge.
                float sum = 0f;
                for (int p = 0; p < n.Count; p++)
                {
                    float c = Vector3.Dot(dir, n[p]);
                    if (c > 0.02f) sum += Mathf.Pow(c / d[p], soft);
                }
                float r = Mathf.Pow(Mathf.Max(sum, 1e-4f), -1f / soft);
                r *= 1f + lumps * (Noise3(dir * 2.3f, seed) + 0.5f * Noise3(dir * 5.1f, seed + 5)) * 1.6f;
                // Horizontal sheeting joints: shallow grooves that ring the stone.
                float y = dir.y * r;
                float band = Mathf.Abs(Mathf.Repeat(y * 4.2f + 0.25f * Noise3(dir * 1.7f, seed + 9) + Hash01(1, seed, 79), 1f) - 0.5f) * 2f;
                r *= 1f - 0.035f * Smooth(0.82f, 1f, band) * (1f - Mathf.Abs(dir.y));
                // Vertical joints: a few deep clefts that run down the sides.
                float around = Mathf.Atan2(dir.z, dir.x) / (2f * Mathf.PI) + 0.5f;
                float flank = 1f - dir.y * dir.y;
                for (int c = 0; c < 4; c++)
                {
                    float at = (c + 0.15f + 0.7f * Hash01(c, seed, 81)) / 4f + 0.018f * Noise3(dir * 3f, seed + 20 + c);
                    float gap = Mathf.Abs(Mathf.Repeat(around - at + 0.5f, 1f) - 0.5f);
                    r *= 1f - fissures * (0.5f + Hash01(c, seed, 82)) * Smooth(0.028f, 0.004f, gap) * flank;
                }
                v[i] = dir * r;
            }

            var mesh = new Mesh { name = form + "_" + seed };
            Crease(v, tris, 0.82f, mesh);
            return mesh;
        }

        /// <summary>
        /// A rock wall or lintel that fills a box obstacle: the visible face of the analytic
        /// collision box, in metres. Faces are fractured into blocks but never leave the box,
        /// so what can be hit is what can be seen.
        /// </summary>
        public static Mesh Wall(float width, float height, float depth, int seed, bool standing)
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            float grid = Mathf.Clamp(Mathf.Max(width, Mathf.Max(height, depth)) / 64f, 0.5f, 3f);
            var half = new Vector3(width, height, depth) * 0.5f;

            Vector3 Shape(Vector3 p)
            {
                // Round the long edges: shrink toward the middle where two faces meet.
                float ex = Mathf.Abs(p.x) / half.x, ey = Mathf.Abs(p.y) / half.y, ez = Mathf.Abs(p.z) / half.z;
                float round = Mathf.Min(Mathf.Min(half.x, half.y), half.z) * 0.34f;
                float cx = Smooth(1f - round * 1.6f / half.x, 1f, ex), cy = Smooth(1f - round * 1.6f / half.y, 1f, ey), cz = Smooth(1f - round * 1.6f / half.z, 1f, ez);
                if (standing && p.y < 0f) cy = 0f; // the foot stays buried
                float n1 = Noise(p.z * 0.11f + p.x * 0.2f, p.y * 0.06f, seed) * 0.5f + 0.5f;
                float n2 = Noise(p.z * 0.45f + p.x * 0.5f, p.y * 0.24f, seed + 3) * 0.5f + 0.5f;
                float joint = Smooth(0.78f, 1f, Mathf.Abs(Mathf.Repeat(p.z / 6.5f + 0.3f * n1, 1f) - 0.5f) * 2f);
                // Each joint-bounded column stands in or out a little.
                float column = Hash01(Mathf.FloorToInt(p.z / 6.5f + 0.3f * n1), Mathf.FloorToInt(p.y / 11f + 0.4f * n1), seed);
                float bite = round * (0.40f * n1 + 0.35f * n2 + 0.75f * joint + 0.55f * column);
                float sx = Mathf.Max(0.35f, 1f - (bite * 0.8f + round * Mathf.Max(cy, cz) * 0.75f) / half.x);
                float sz = Mathf.Max(0.35f, 1f - (bite * 0.8f + round * Mathf.Max(cx, cy) * 0.75f) / half.z);
                float drop = bite + round * Mathf.Max(cx, cz) * 0.75f;
                if (standing && p.y > 0f) drop += height * 0.045f * (Noise(p.z * 0.07f, 1.3f, seed + 7) + 1f) * Smooth(0.5f, 1f, ey);
                float sy = standing && p.y < 0f ? 1f : Mathf.Max(0.5f, 1f - drop / half.y);
                return new Vector3(p.x * sx, p.y * sy, p.z * sz);
            }

            void Face(Vector3 origin, Vector3 a, Vector3 b)
            {
                int na = Mathf.Max(2, Mathf.CeilToInt(a.magnitude / grid)), nb = Mathf.Max(2, Mathf.CeilToInt(b.magnitude / grid));
                int first = v.Count;
                for (int j = 0; j <= nb; j++)
                    for (int i = 0; i <= na; i++)
                        v.Add(Shape(origin + a * (i / (float)na) + b * (j / (float)nb)));
                for (int j = 0; j < nb; j++)
                    for (int i = 0; i < na; i++)
                    {
                        int p = first + j * (na + 1) + i, q = p + na + 1;
                        t.Add(p); t.Add(q); t.Add(p + 1);
                        t.Add(p + 1); t.Add(q); t.Add(q + 1);
                    }
            }

            Vector3 X = new Vector3(width, 0f, 0f), Y = new Vector3(0f, height, 0f), Z = new Vector3(0f, 0f, depth);
            Vector3 o = half * -1f;
            Face(o, X, Y);            // -Z
            Face(o + Z, Y, X);        // +Z
            Face(o, Y, Z);            // -X
            Face(o + X, Z, Y);        // +X
            Face(o, Z, X);            // bottom
            Face(o + Y, X, Z);        // top

            var mesh = new Mesh { name = "Rock Wall", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            Crease(v.ToArray(), t, 0.80f, mesh);
            return mesh;
        }

        /// <summary>
        /// Fills a mesh with normals that are smooth across gentle curves and break at sharp
        /// edges, so fracture planes catch the light separately.
        /// </summary>
        private static void Crease(Vector3[] v, List<int> t, float minDot, Mesh mesh)
        {
            int faces = t.Count / 3;
            var flat = new Vector3[faces];   // area weighted
            var unit = new Vector3[faces];
            var users = new List<int>[v.Length];
            for (int f = 0; f < faces; f++)
            {
                Vector3 a = v[t[f * 3]];
                flat[f] = Vector3.Cross(v[t[f * 3 + 1]] - a, v[t[f * 3 + 2]] - a);
                unit[f] = flat[f].magnitude > 1e-12f ? flat[f] / flat[f].magnitude : Vector3.up;
                for (int c = 0; c < 3; c++) (users[t[f * 3 + c]] ?? (users[t[f * 3 + c]] = new List<int>())).Add(f);
            }
            var vertices = new Vector3[t.Count];
            var normals = new Vector3[t.Count];
            var uv = new Vector2[t.Count];
            var index = new int[t.Count];
            for (int i = 0; i < t.Count; i++)
            {
                int f = i / 3;
                Vector3 sum = Vector3.zero;
                foreach (int o in users[t[i]])
                    if (Vector3.Dot(unit[o], unit[f]) > minDot) sum += flat[o];
                float m = sum.magnitude;
                vertices[i] = v[t[i]];
                normals[i] = m > 1e-12f ? sum / m : unit[f];
                uv[i] = new Vector2(v[t[i]].x + v[t[i]].z * 0.5f, v[t[i]].y); // unused by triplanar, kept for fallbacks
                index[i] = i;
            }
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(index, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
        }

        private static float Noise3(Vector3 p, int seed)
        {
            return (Noise(p.x + p.z * 0.37f, p.y - p.z * 0.21f, seed) + Noise(p.y + 7.3f, p.z + p.x * 0.31f, seed + 1) + Noise(p.z - 3.1f, p.x + p.y * 0.27f, seed + 2)) / 2f;
        }

        private static void Icosphere(int subdivisions, out List<Vector3> v, out List<int> t)
        {
            float g = (1f + Mathf.Sqrt(5f)) * 0.5f;
            v = new List<Vector3>
            {
                new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
                new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
                new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1),
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            t = new List<int>
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
            };
            for (int s = 0; s < subdivisions; s++)
            {
                var cache = new Dictionary<long, int>();
                var next = new List<int>(t.Count * 4);
                List<Vector3> verts = v;
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (cache.TryGetValue(key, out int m)) return m;
                    verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                    cache[key] = verts.Count - 1;
                    return verts.Count - 1;
                }
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                t = next;
            }
            // The table winds the right-handed way; Unity wants front faces clockwise.
            Vector3 p0 = v[t[0]], p1 = v[t[1]], p2 = v[t[2]];
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), p0) < 0f)
                for (int i = 0; i < t.Count; i += 3) { int x = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = x; }
        }
    }
}
