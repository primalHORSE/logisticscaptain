using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static LogisticCaptain.Landscape.LandscapeNoise;

namespace LogisticCaptain.Landscape
{
    /// <summary>Lays a sheet of water in each lake basin and lets its ripples drift.</summary>
    public class LakeSurface : MonoBehaviour
    {
        private const float RippleMetres = 14f; // one repeat of the ripple texture

        private Material material;
        private Vector2 tiling;

        public static void Build(LandscapeShape shape, TerrainSampler ground, Transform parent, List<Object> owned)
        {
            for (int i = 0; i < shape.Lakes.Count; i++)
                BuildLake(shape, shape.Lakes[i], i, ground, parent, owned);
        }

        private static void BuildLake(LandscapeShape shape, LandscapeShape.Lake lake, int index, TerrainSampler ground, Transform parent, List<Object> owned)
        {
            float reach = lake.radius * 1.65f * Mathf.Max(lake.stretch, 1f / lake.stretch) + 8f;
            float water = shape.WaterLevel;

            // Keep only the cells that touch water, so the sheet never shows through a hillside hollow.
            const int n = 72;
            float cell = reach * 2f / n;
            var wet = new bool[n + 1, n + 1];
            for (int z = 0; z <= n; z++)
                for (int x = 0; x <= n; x++)
                {
                    float wx = lake.x - reach + x * cell, wz = lake.z - reach + z * cell;
                    wet[z, x] = ground.SampleBed(wx, wz) < water + 0.05f && shape.BelongsTo(index, wx, wz);
                }
            var map = new int[n + 1, n + 1];
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            int Corner(int z, int x)
            {
                if (map[z, x] > 0) return map[z, x] - 1;
                vertices.Add(new Vector3(-reach + x * cell, 0f, -reach + z * cell));
                normals.Add(Vector3.up);
                uvs.Add(new Vector2(x / (float)n, z / (float)n));
                map[z, x] = vertices.Count;
                return vertices.Count - 1;
            }
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    bool near = false; // one ring of margin, so the sheet always runs into the bank
                    for (int oz = -1; oz <= 2 && !near; oz++)
                        for (int ox = -1; ox <= 2 && !near; ox++)
                        {
                            int zz = Mathf.Clamp(z + oz, 0, n), xx = Mathf.Clamp(x + ox, 0, n);
                            near = wet[zz, xx];
                        }
                    if (!near) continue;
                    int a = Corner(z, x), b = Corner(z, x + 1), c = Corner(z + 1, x), d = Corner(z + 1, x + 1);
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            if (triangles.Count == 0) return;

            var mesh = new Mesh { name = "Lake" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            Texture2D paint = DepthPaint(lake, reach, water, ground);
            Material mat = LandscapeMaterials.Water(paint);

            var go = new GameObject("Lake_" + (index + 1));
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(lake.x, water, lake.z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var surface = go.AddComponent<LakeSurface>();
            surface.material = mat;
            float repeats = reach * 2f / RippleMetres;
            surface.tiling = new Vector2(repeats, repeats);
            if (mat != null) mat.SetTextureScale("_DetailMap", surface.tiling);
            owned.Add(go); owned.Add(mesh); owned.Add(paint);
            if (mat != null) owned.Add(mat);
        }

        /// <summary>Water colour from depth: tan gravel in the shallows, then weed green, then near-black blue.</summary>
        private static Texture2D DepthPaint(LandscapeShape.Lake lake, float reach, float water, TerrainSampler ground)
        {
            const int size = 512;
            var px = new Color32[size * size];
            var shallow = new Color(0.36f, 0.29f, 0.19f);
            var weed = new Color(0.085f, 0.105f, 0.060f);
            var deep = new Color(0.012f, 0.030f, 0.042f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float wx = lake.x - reach + (x + 0.5f) / size * reach * 2f;
                    float wz = lake.z - reach + (y + 0.5f) / size * reach * 2f;
                    float depth = water - ground.SampleBed(wx, wz) + 0.25f * Noise(wx * 0.09f, wz * 0.09f, lake.seed);
                    Color c = Color.Lerp(shallow, weed, Smooth(0.05f, 1.1f, depth));
                    c = Color.Lerp(c, deep, Smooth(0.9f, 3.6f, depth));
                    c.a = 1f;
                    px[y * size + x] = c;
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "LakeDepth", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
            };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        private void Update()
        {
            if (material == null) return;
            float t = Time.time;
            // A light breeze with a slow wander, never a conveyor belt.
            var drift = new Vector2(t * 0.020f + Mathf.Sin(t * 0.11f) * 0.12f, t * 0.011f + Mathf.Cos(t * 0.07f) * 0.15f);
            material.SetTextureOffset("_DetailMap", drift);
        }
    }
}
