using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityGraphics = UnityEngine.Graphics;

namespace LogisticCaptain
{
    /// <summary>
    /// Dresses a freshly built terrain with forest and boulders: GPU-instanced
    /// cones (pine trees) and squashed spheres (boulders) placed by a deterministic
    /// hash seeded from the level, so the same file always grows the same forest.
    /// Trees follow the tree line (thin out with elevation), dodge the landing
    /// pads, the gate rings and every obstacle; only the grassy valley floor and
    /// the lower flanks get planted. In solid-tree levels every conifer also
    /// registers a trunk cylinder with <see cref="ObstacleWorld"/>, so the forest
    /// is something you can crash into.
    /// </summary>
    public class ScatterForest : MonoBehaviour
    {
        private struct Instance { public Vector3 pos; public Vector3 scale; public float yaw; }

        private GameObject root;
        private bool solidTrees;

        /// <summary>
        /// Scatter scenery across the terrain built by <paramref name="terrain"/>.
        /// Trees stay clear of pads, gates and obstacles. When <paramref name="solidTrees"/>
        /// is set, every conifer also registers a trunk cylinder with
        /// <see cref="ObstacleWorld"/>, so flying into the forest crashes.
        /// </summary>
        public void Build(TerrainSampler sampler, float terrainSize, int noiseSeed,
                          float plateHeight, float plateBlendRadius,
                          Vector2 padA, Vector2 padB,
                          IReadOnlyList<GateDef> gates, IReadOnlyList<ObstacleDef> obstacles,
                          float treeLineMetres, bool solidTrees = false)
        {
            DestroySelf();
            this.solidTrees = solidTrees;

            root = new GameObject("Forest");
            root.transform.SetParent(transform, false);

            var trees = new List<Instance>();
            var boulders = new List<Instance>();
            var rng = new System.Random(noiseSeed * 31 + 7);

            float half = terrainSize * 0.5f;
            const float treeSpacing = 24f;          // metres between candidate spots
            int steps = Mathf.FloorToInt(terrainSize / treeSpacing);

            for (int zi = 0; zi <= steps; zi++)
            {
                for (int xi = 0; xi <= steps; xi++)
                {
                    // Jitter each candidate so the grove does not read as a grid.
                    float wx = -half + (xi + (float)rng.NextDouble()) * treeSpacing;
                    float wz = -half + (zi + (float)rng.NextDouble()) * treeSpacing;

                    float density = (float)rng.NextDouble();
                    float h = sampler.SampleHeight(wx, wz);
                    float abovePad = h - plateHeight;

                    // Only the grassy zones: the valley floor and lower flanks,
                    // thinning out toward the tree line.
                    float treeLineFrac = Mathf.Max(treeLineMetres, 1f);
                    float forestW = Mathf.Clamp01(1.15f - abovePad / treeLineFrac);
                    if (density > forestW) continue;

                    // Local slope: sample a small triangle around the spot.
                    float hx = sampler.SampleHeight(wx + 6f, wz);
                    float hz = sampler.SampleHeight(wx, wz + 6f);
                    float slope = Mathf.Max(Mathf.Abs(h - hx), Mathf.Abs(h - hz)) / 6f;
                    if (slope > 0.85f) continue; // too steep for a conifer

                    float distA = DistanceTo(wx, wz, padA);
                    float distB = DistanceTo(wx, wz, padB);
                    if (distA < plateBlendRadius + 12f || distB < plateBlendRadius + 12f) continue;

                    if (NearGameplay(wx, wz, gates, obstacles)) continue;

                    if (density < 0.045f && slope < 0.5f)
                    {
                        float s = Mathf.Lerp(2.2f, 5.5f, (float)rng.NextDouble());
                        boulders.Add(new Instance
                        {
                            pos = new Vector3(wx, h + s * 0.18f, wz),
                            scale = new Vector3(s * 1.3f, s * 0.75f, s),
                            yaw = (float)rng.NextDouble() * 360f,
                        });
                        continue;
                    }

                    // A conifer: trunk cone plus a slightly varied green.
                    float height = Mathf.Lerp(9f, 20f, (float)rng.NextDouble() * (float)rng.NextDouble());
                    float radius = height * Mathf.Lerp(0.16f, 0.24f, (float)rng.NextDouble());
                    trees.Add(new Instance
                    {
                        pos = new Vector3(wx, h + height * 0.5f - 0.4f, wz),
                        scale = new Vector3(radius * 2f, height, radius * 2f),
                        yaw = (float)rng.NextDouble() * 360f,
                    });
                    if (solidTrees)
                        ObstacleWorld.AddTrunk(wx, wz, radius * 0.9f, h - 50f, h + height * 0.8f);
                }
            }

            // Boulders first so tree trunks draw over anything they clip.
            BuildMesh("Boulders", MakeBoulderMesh(), boulders, RockMaterial(), castShadows: true);
            BuildMesh("Pines", MakePineMesh(), trees, PineMaterial(), castShadows: true);

            Debug.Log($"[ScatterForest] {trees.Count} pines, {boulders.Count} boulders.");
        }

        public void DestroySelf()
        {
            if (root != null) Destroy(root);
        }

        private static float DistanceTo(float x, float z, Vector2 p)
        {
            float dx = x - p.x, dz = z - p.y;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static bool NearGameplay(float x, float z, IReadOnlyList<GateDef> gates, IReadOnlyList<ObstacleDef> obstacles)
        {
            foreach (GateDef g in gates)
                if (g != null && DistanceTo(x, z, new Vector2(g.x, g.z)) < g.radius + 14f) return true;
            foreach (ObstacleDef o in obstacles)
            {
                if (o == null) continue;
                float footprint = Mathf.Max(Mathf.Max(o.width, o.depth), o.radius * 2f) * 0.5f + 8f;
                if (DistanceTo(x, z, new Vector2(o.x, o.z)) < footprint) return true;
            }
            return false;
        }

        // ============================= MESHES =============================

        /// <summary>A two-tier conifer: two stacked cones, unit size (radius 0.5, height 1).</summary>
        private static Mesh MakePineMesh()
        {
            const int segments = 7;
            var mesh = new Mesh { name = "Pine" };
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var uv = new List<Vector2>();

            // Tier: cone from base height baseY to tip 1, radius rad.
            void AddCone(float baseY, float topY, float rad)
            {
                int start = vertices.Count;
                vertices.Add(new Vector3(0f, topY, 0f));           // apex
                uv.Add(new Vector2(0.5f, 1f));
                for (int i = 0; i < segments; i++)
                {
                    float a = i / (float)segments * Mathf.PI * 2f;
                    vertices.Add(new Vector3(Mathf.Cos(a) * rad, baseY, Mathf.Sin(a) * rad));
                    uv.Add(new Vector2(i / (float)segments, 0f));
                }
                for (int i = 0; i < segments; i++)
                {
                    int c = start, r0 = start + 1 + i, r1 = start + 1 + (i + 1) % segments;
                    triangles.Add(c); triangles.Add(r1); triangles.Add(r0);
                }
                // Cap underside so the tier does not look hollow from below.
                int centre = vertices.Count;
                vertices.Add(new Vector3(0f, baseY, 0f));
                uv.Add(new Vector2(0.5f, 0.5f));
                for (int i = 0; i < segments; i++)
                {
                    int r0 = start + 1 + i, r1 = start + 1 + (i + 1) % segments;
                    triangles.Add(centre); triangles.Add(r0); triangles.Add(r1);
                }
            }

            AddCone(0.00f, 0.62f, 0.50f);
            AddCone(0.30f, 1.00f, 0.34f);

            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetUVs(0, uv);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>A lumpy boulder: an icosphere-ish blob with per-vertex jitter.</summary>
        private static Mesh MakeBoulderMesh()
        {
            const int rings = 4, segments = 7;
            var mesh = new Mesh { name = "Boulder" };
            var rng = new System.Random(1337);
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var uv = new List<Vector2>();

            for (int r = 0; r <= rings; r++)
            {
                float phi = r / (float)rings * Mathf.PI;
                for (int s = 0; s < segments; s++)
                {
                    float theta = s / (float)segments * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(
                        Mathf.Sin(phi) * Mathf.Cos(theta),
                        Mathf.Cos(phi),
                        Mathf.Sin(phi) * Mathf.Sin(theta));
                    float lump = 1f + (float)(rng.NextDouble() - 0.5) * 0.35f;
                    vertices.Add(dir * 0.5f * lump);
                    uv.Add(new Vector2(s / (float)segments, r / (float)rings));
                }
            }
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int a = r * segments + s;
                    int b = r * segments + (s + 1) % segments;
                    int c = (r + 1) * segments + s;
                    int d = (r + 1) * segments + (s + 1) % segments;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            }
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetUVs(0, uv);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ============================= INSTANCING =============================

        private static void BuildMesh(string name, Mesh mesh, List<Instance> items, Material material, bool castShadows)
        {
            if (items.Count == 0)
            {
                Destroy(mesh);
                Destroy(material);
                return;
            }

            // Bounds must cover the whole map: instances are drawn in one batch.
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4096f);

            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            var instancer = go.AddComponent<GpuInstances>();
            instancer.mesh = mesh;
            instancer.material = material;
            instancer.Upload(items);
        }

        private static Material PineMaterial()
        {
            var mat = MaterialUtil.Create(new Color(0.13f, 0.27f, 0.15f));
            // DrawMeshInstanced requires this property to be set, keyword alone is not enough.
            if (mat != null) mat.enableInstancing = true;
            return mat;
        }

        private static Material RockMaterial()
        {
            var mat = MaterialUtil.Create(new Color(0.42f, 0.40f, 0.37f));
            if (mat != null) mat.enableInstancing = true;
            return mat;
        }

        /// <summary>Uploads the instance list to the GPU buffer and draws the batch.</summary>
        private class GpuInstances : MonoBehaviour
        {
            public Mesh mesh;
            public Material material;

            private Matrix4x4[] matrices;
            private bool batchBroken;

            public void Upload(List<Instance> items)
            {
                matrices = new Matrix4x4[items.Count];
                for (int i = 0; i < items.Count; i++)
                {
                    matrices[i] = Matrix4x4.TRS(items[i].pos, Quaternion.Euler(0f, items[i].yaw, 0f), items[i].scale);
                }
            }

            private void OnEnable() => UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += DrawForCamera;
            private void OnDisable() => UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= DrawForCamera;

            // Must draw before culling: OnWillRenderObject runs during culling under
            // SRP/HDRenderPipeline, where late draws are rejected ("Unable to add
            // Renderer to the Scene after Culling") and never appear.
            private void DrawForCamera(ScriptableRenderContext context, Camera camera)
            {
                if (batchBroken || matrices == null || mesh == null || material == null) return;
                try
                {
                    UnityGraphics.DrawMeshInstanced(mesh, 0, material, matrices, matrices.Length);
                }
                catch (System.Exception e)
                {
                    // One report is enough; never spam the console every frame.
                    batchBroken = true;
                    Debug.LogError($"[ScatterForest] instanced batch disabled: {e.Message}");
                }
            }
        }
    }
}