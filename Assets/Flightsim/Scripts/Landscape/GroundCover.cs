using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityGraphics = UnityEngine.Graphics;
using static LogisticCaptain.Landscape.LandscapeNoise;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// Grass, sedge and sage around the camera. Plants exist only within
    /// <see cref="reach"/> metres: cells are planted from a hash of their position as the
    /// camera nears and dropped once it has left, so the same meadow always grows back.
    /// </summary>
    public class GroundCover : MonoBehaviour
    {
        [Tooltip("Metres from the camera that grass is drawn.")]
        public float reach = 130f;
        [Tooltip("Grass tufts per square metre in open meadow.")]
        public float density = 1.5f;

        private const float CellSize = 20f;
        private const int MaxBatch = 500;
        private const int KindCount = 3;

        private sealed class Cell { public readonly List<Matrix4x4[]>[] batches = new List<Matrix4x4[]>[KindCount]; public Bounds bounds; }

        private readonly Dictionary<long, Cell> cells = new Dictionary<long, Cell>();
        private readonly List<long> stale = new List<long>();
        private Mesh[] meshes;
        private Material[] materials;
        private TerrainSampler ground;
        private SurfaceMap surface;
        private float waterLevel;
        private Vector2[] padCentres;
        private float padRadius;
        private Camera view;
        private readonly Plane[] planes = new Plane[6];

        public void Build(TerrainSampler ground, SurfaceMap surface, float waterLevel, Vector2[] padCentres, float padRadius)
        {
            this.ground = ground;
            this.surface = surface;
            this.waterLevel = waterLevel;
            this.padCentres = padCentres;
            this.padRadius = padRadius;
            cells.Clear();
            if (meshes != null) return;
            meshes = new[]
            {
                FoliageMeshes.Tuft(FoliageMeshes.Cell.Grass, 3, 1.05f, 0.58f, 0.14f),
                FoliageMeshes.Tuft(FoliageMeshes.Cell.Grass, 3, 1.0f, 0.80f, 0.12f),
                FoliageMeshes.Tuft(FoliageMeshes.Cell.Sage, 3, 1.3f, 0.75f, 0.10f),
            };
            materials = new[]
            {
                LandscapeMaterials.Vegetation(new Color(1.0f, 0.98f, 0.90f), 0.35f),
                LandscapeMaterials.Vegetation(new Color(0.52f, 0.74f, 0.42f), 0.35f),
                LandscapeMaterials.Vegetation(Color.white, 0.38f),
            };
        }

        private void OnDestroy()
        {
            if (meshes == null) return;
            foreach (Mesh m in meshes) Destroy(m);
            foreach (Material m in materials) if (m != null) Destroy(m);
        }

        private void LateUpdate()
        {
            if (ground == null || surface == null) return;
            if (view == null || !view.isActiveAndEnabled) view = Camera.main;
            if (view == null) return;
            GeometryUtility.CalculateFrustumPlanes(view, planes);
            Draw(view.transform.position, 10, planes);
        }

        /// <param name="budget">New cells that may be planted this frame, to keep the frame time even.</param>
        public void Draw(Vector3 eye, int budget, Plane[] frustum)
        {
            float above = eye.y - ground.SampleHeight(eye.x, eye.z);
            if (above > reach) return; // too high for grass to read
            int cx = Mathf.FloorToInt(eye.x / CellSize), cz = Mathf.FloorToInt(eye.z / CellSize);
            int span = Mathf.CeilToInt(reach / CellSize);
            // Nearest rings first, so fresh cells appear far from the camera.
            for (int ring = 0; ring <= span; ring++)
                for (int dz = -ring; dz <= ring; dz++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != ring) continue;
                        long key = ((long)(cx + dx) << 32) ^ (uint)(cz + dz);
                        if (!cells.TryGetValue(key, out Cell cell))
                        {
                            if (budget-- <= 0 && ring > 1) continue;
                            cells[key] = cell = Plant(cx + dx, cz + dz);
                        }
                        float d = Mathf.Sqrt(cell.bounds.SqrDistance(eye));
                        if (d > reach) continue;
                        if (frustum != null && !GeometryUtility.TestPlanesAABB(frustum, cell.bounds)) continue;
                        // Thin with distance by drawing only the first batches' share.
                        float keep = Mathf.Clamp01(1.25f - d / reach);
                        for (int k = 0; k < KindCount; k++)
                        {
                            if (cell.batches[k] == null || materials[k] == null) continue;
                            foreach (Matrix4x4[] batch in cell.batches[k])
                            {
                                int count = Mathf.CeilToInt(batch.Length * keep);
                                if (count <= 0) continue;
                                var rp = new RenderParams(materials[k])
                                {
                                    worldBounds = cell.bounds, receiveShadows = true,
                                    shadowCastingMode = k == 2 && d < 45f ? ShadowCastingMode.On : ShadowCastingMode.Off,
                                    lightProbeUsage = LightProbeUsage.Off, reflectionProbeUsage = ReflectionProbeUsage.Off,
                                };
                                UnityGraphics.RenderMeshInstanced(rp, meshes[k], 0, batch, count);
                            }
                        }
                    }

            if (cells.Count < (span * 2 + 5) * (span * 2 + 5) * 2) return;
            stale.Clear();
            foreach (KeyValuePair<long, Cell> pair in cells)
                if (pair.Value.bounds.SqrDistance(eye) > reach * reach * 2.5f) stale.Add(pair.Key);
            foreach (long key in stale) cells.Remove(key);
        }

        private Cell Plant(int cx, int cz)
        {
            var cell = new Cell();
            var lists = new List<Matrix4x4>[KindCount];
            for (int k = 0; k < KindCount; k++) lists[k] = new List<Matrix4x4>();
            int count = Mathf.RoundToInt(CellSize * CellSize * density);
            float lo = float.MaxValue, hi = float.MinValue;
            int seed = unchecked(cx * 7919 ^ cz * 104729);
            for (int i = 0; i < count; i++)
            {
                float x = (cx + Hash01(i, 1, seed)) * CellSize, z = (cz + Hash01(i, 2, seed)) * CellSize;
                float pick = Hash01(i, 3, seed), size = Hash01(i, 4, seed);
                float grass = surface.Sample(surface.Grass, x, z), sedge = surface.Sample(surface.Sedge, x, z);
                float sage = surface.Sample(surface.SageMix, x, z), cover = surface.Sample(surface.Cover, x, z);
                // Bunchgrass grows in drifts with worn ground between.
                float drift = 0.45f + 0.75f * Smooth(-0.35f, 0.35f, Fbm(x * 0.11f, z * 0.11f, 2, 733));
                int kind;
                if (pick < sedge) kind = 1;
                else if (pick < sedge + sage * 0.16f) kind = 2;
                else if (pick < sedge + (grass * 0.95f + cover * 0.10f) * drift) kind = 0;
                else continue;

                float h = ground.SampleHeight(x, z);
                if (h < waterLevel + 0.12f) continue;
                bool onPad = false;
                foreach (Vector2 p in padCentres)
                    onPad |= (x - p.x) * (x - p.x) + (z - p.y) * (z - p.y) < padRadius * padRadius;
                if (onPad) continue;

                Vector3 normal = ground.SampleNormal(x, z, 1.5f);
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Hash01(i, 5, seed) * 360f, 0f);
                float s = Mathf.Lerp(0.6f, 1.25f, size);
                if (kind == 2) s *= 1.15f;
                lists[kind].Add(Matrix4x4.TRS(new Vector3(x, h - 0.05f, z), rot, new Vector3(s, s * Mathf.Lerp(0.8f, 1.2f, Hash01(i, 6, seed)), s)));
                if (h < lo) lo = h;
                if (h > hi) hi = h;
            }
            if (lo > hi) { lo = 0f; hi = 1f; }
            cell.bounds = new Bounds(new Vector3((cx + 0.5f) * CellSize, (lo + hi) * 0.5f + 0.5f, (cz + 0.5f) * CellSize),
                new Vector3(CellSize + 2f, hi - lo + 3f, CellSize + 2f));
            for (int k = 0; k < KindCount; k++)
            {
                if (lists[k].Count == 0) continue;
                cell.batches[k] = new List<Matrix4x4[]>();
                for (int s = 0; s < lists[k].Count; s += MaxBatch)
                    cell.batches[k].Add(lists[k].GetRange(s, Mathf.Min(MaxBatch, lists[k].Count - s)).ToArray());
            }
            return cell;
        }
    }
}
