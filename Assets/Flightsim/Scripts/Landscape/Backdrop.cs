using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using static LogisticCaptain.Landscape.LandscapeNoise;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// The country beyond the terrain: one ring-shaped mesh from the terrain edge to the
    /// horizon, sampling the same landform. Vertices and texels are spaced
    /// geometrically, so detail follows distance.
    /// </summary>
    public static class Backdrop
    {
        private const float Horizon = 11500f; // just inside the camera's 12 km far plane
        private const int Around = 1024, Out = 176;
        private const int TexAround = 2048, TexOut = 704;

        public static void Build(LandscapeShape shape, float half, float treeLine, Transform parent, List<Object> owned)
        {
            if (half > Horizon * 0.85f) return; // the terrain itself reaches the horizon

            float inner = half - 5f; // tuck under the terrain edge so no gap can open
            var colours = new Color32[TexAround * TexOut];
            var vertices = new Vector3[(Around + 1) * (Out + 1)];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];

            Parallel.For(0, Out + 1, k =>
            {
                for (int i = 0; i <= Around; i++)
                {
                    float s = (i % Around) / (float)Around, r = k / (float)Out;
                    Vector2 p = Place(s, r, inner);
                    float h = shape.Height(p.x, p.y);
                    float step = Mathf.Max(8f, 14f * Mathf.Sqrt(p.x * p.x + p.y * p.y) / half);
                    float hx = shape.Height(p.x + step, p.y), hz = shape.Height(p.x, p.y + step);
                    int v = k * (Around + 1) + i;
                    // Drop the hidden inner lip, and bend the far edge down so no rim shows against the sky.
                    float sink = k == 0 ? 6f : 0f;
                    vertices[v] = new Vector3(p.x, h - sink - 260f * Smooth(0.93f, 1f, r), p.y);
                    normals[v] = new Vector3(h - hx, step, h - hz).normalized;
                    uvs[v] = new Vector2(i / (float)Around, r);
                }
            });

            // One height per texel; slopes come from the neighbours rather than fresh samples.
            var height = new float[TexOut, TexAround];
            var rock = new float[TexOut, TexAround];
            Parallel.For(0, TexOut, k =>
            {
                for (int i = 0; i < TexAround; i++)
                {
                    Vector2 p = Place((i + 0.5f) / TexAround, (k + 0.5f) / TexOut, inner);
                    height[k, i] = shape.Height(p.x, p.y, out float r);
                    rock[k, i] = r;
                }
            });
            Parallel.For(0, TexOut, k =>
            {
                int k0 = Mathf.Max(k - 1, 0), k1 = Mathf.Min(k + 1, TexOut - 1);
                for (int i = 0; i < TexAround; i++)
                {
                    int i0 = (i + TexAround - 1) % TexAround, i1 = (i + 1) % TexAround;
                    Vector2 p = Place((i + 0.5f) / TexAround, (k + 0.5f) / TexOut, inner);
                    Vector2 a = Place((i1 + 0.5f) / TexAround, (k + 0.5f) / TexOut, inner) - Place((i0 + 0.5f) / TexAround, (k + 0.5f) / TexOut, inner);
                    Vector2 b = Place((i + 0.5f) / TexAround, (k1 + 0.5f) / TexOut, inner) - Place((i + 0.5f) / TexAround, (k0 + 0.5f) / TexOut, inner);
                    float da = height[k, i1] - height[k, i0], db = height[k1, i] - height[k0, i];
                    float det = a.x * b.y - a.y * b.x;
                    float gx = 0f, gz = 0f;
                    if (Mathf.Abs(det) > 1e-3f)
                    {
                        gx = (da * b.y - db * a.y) / det;
                        gz = (db * a.x - da * b.x) / det;
                    }
                    colours[k * TexAround + i] = Paint(shape, p.x, p.y, height[k, i], rock[k, i], gx, gz, treeLine);
                }
            });

            var triangles = new int[Around * Out * 6];
            int t = 0;
            for (int k = 0; k < Out; k++)
                for (int i = 0; i < Around; i++)
                {
                    int a = k * (Around + 1) + i, b = a + 1, c = a + Around + 1, d = c + 1;
                    // Seen from above; s runs anticlockwise with x right and z up.
                    triangles[t++] = a; triangles[t++] = b; triangles[t++] = c;
                    triangles[t++] = b; triangles[t++] = d; triangles[t++] = c;
                }

            var mesh = new Mesh { name = "Backdrop", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            var tex = new Texture2D(TexAround, TexOut, TextureFormat.RGBA32, true)
            {
                name = "BackdropPaint", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8,
            };
            tex.SetPixels32(colours);
            tex.Apply(true, true);

            Material mat = LandscapeMaterials.Painted(tex);
            var go = new GameObject("Backdrop");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            owned.Add(go); owned.Add(mesh); owned.Add(tex);
            if (mat != null) owned.Add(mat);
        }

        /// <summary>Square at the terrain edge, easing to a circle at the horizon.</summary>
        private static Vector2 Place(float s, float r, float inner)
        {
            float a = s * Mathf.PI * 2f;
            float c = Mathf.Cos(a), n = Mathf.Sin(a);
            float box = inner / Mathf.Max(Mathf.Abs(c), Mathf.Abs(n));
            float w = (Mathf.Pow(Horizon / inner, r) - 1f) / (Horizon / inner - 1f);
            float radius = box + (Horizon - box) * w;
            return new Vector2(c * radius, n * radius);
        }

        private static Color32 Paint(LandscapeShape shape, float x, float z, float h, float rock, float gx, float gz, float treeLine)
        {
            float steep = Mathf.Sqrt(gx * gx + gz * gz);
            float above = h - shape.ValleyFloor;

            // Natural timberline here is around 3,400 m, some 900 m above the lakes.
            float timber = Mathf.Max(treeLine, 860f);
            float cover = shape.ForestCover(x, z, h, gx, gz, rock, timber);
            float grain = Fbm(x * 0.012f, z * 0.012f, 4, 911);
            float fine = Fbm(x * 0.05f, z * 0.05f, 2, 917);

            var grass = new Color(0.46f, 0.39f, 0.22f) * (1f + 0.22f * grain);
            var pine = new Color(0.085f, 0.115f, 0.062f) * (1f + 0.45f * fine + 0.25f * grain);
            var stone = new Color(0.47f, 0.41f, 0.35f) * (1f + 0.30f * fine);
            var tundra = new Color(0.36f, 0.32f, 0.23f) * (1f + 0.25f * grain);
            var talus = new Color(0.34f, 0.32f, 0.305f) * (1f + 0.30f * fine);
            var snow = new Color(0.86f, 0.89f, 0.94f);
            var aspen = new Color(0.55f, 0.40f, 0.08f);

            Color c = Color.Lerp(grass, stone, Mathf.Max(Smooth(0.35f, 0.8f, rock), Smooth(1.05f, 1.5f, steep + 0.2f * fine)));
            float gold = shape.AspenGrove(x, z) * Smooth(420f, 60f, above) * Smooth(0.05f, 0.5f, cover);
            c = Color.Lerp(c, Color.Lerp(pine, aspen, gold * 0.75f), Smooth(0.12f, 0.6f, cover + 0.2f * fine));

            float alpine = Smooth(timber * 0.92f, timber * 1.2f, above + grain * 60f);
            c = Color.Lerp(c, Color.Lerp(tundra, talus, Smooth(0.35f, 0.75f, steep + 0.2f * grain)), alpine);
            // Early-season snow: it holds in north-facing bowls and gullies, not on every peak.
            float north = Mathf.Clamp(-gz, -0.6f, 0.6f);
            float snowLine = 1010f - north * 420f + grain * 170f;
            c = Color.Lerp(c, snow, Smooth(snowLine, snowLine + 130f, above) * Smooth(1.5f, 0.8f, steep + 0.3f * fine) * 0.95f);
            c.a = 1f;
            return c;
        }
    }
}
