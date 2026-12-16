using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityGraphics = UnityEngine.Graphics;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// Draws hundreds of thousands of static trees and rocks. Instances are binned into
    /// a two-level grid: near the camera each small cell picks its own level of detail;
    /// farther out whole blocks of cells draw as one batch in the cheapest form. Unity
    /// culls every batch by its bounds, for the cameras and for the shadow cascades.
    /// </summary>
    public class InstancedField : MonoBehaviour
    {
        // Unity rejects more than 1023 instances a call; 500 also fits the constant-buffer limit everywhere.
        private const int MaxBatch = 500;
        private const int CellsPerBlock = 4;
        private const float ShadowReach = 160f; // how far off screen a tree can still throw a visible shadow

        public sealed class Kind
        {
            public string name;
            public Mesh[] lods;
            public Material material;
            /// <summary>Distances at which LOD 0 and LOD 1 hand over.</summary>
            public float near = 140f, mid = 520f;
            /// <summary>Beyond this the kind is not drawn at all.</summary>
            public float far = float.MaxValue;
            public float shadowDistance = 450f;
            public readonly List<Matrix4x4> items = new List<Matrix4x4>();
        }

        private struct Batch { public Kind kind; public Matrix4x4[] matrices; public Bounds bounds; }
        private sealed class Cell { public Bounds bounds; public readonly List<Batch> batches = new List<Batch>(); }
        private sealed class Block { public Bounds bounds; public readonly List<Cell> cells = new List<Cell>(); public readonly List<Batch> merged = new List<Batch>(); }

        private readonly List<Block> blocks = new List<Block>();
        private float coarsest;
        private Camera view;
        private readonly Plane[] planes = new Plane[6];
        private Plane[] culling;

        public int InstanceCount { get; private set; }

        public void Build(List<Kind> kinds, float cellSize)
        {
            blocks.Clear();
            InstanceCount = 0;
            coarsest = 0f;
            float blockSize = cellSize * CellsPerBlock;
            var blockIndex = new Dictionary<long, Block>();
            var cellIndex = new Dictionary<long, Cell>();

            foreach (Kind kind in kinds)
            {
                if (kind.lods.Length > 1) coarsest = Mathf.Max(coarsest, kind.mid);
                InstanceCount += kind.items.Count;
                var byCell = new Dictionary<long, List<Matrix4x4>>();
                var byBlock = new Dictionary<long, List<Matrix4x4>>();
                foreach (Matrix4x4 m in kind.items)
                {
                    Add(byCell, Key(m.m03, m.m23, cellSize), m);
                    Add(byBlock, Key(m.m03, m.m23, blockSize), m);
                }
                foreach (KeyValuePair<long, List<Matrix4x4>> pair in byBlock)
                {
                    if (!blockIndex.TryGetValue(pair.Key, out Block block))
                    {
                        block = new Block();
                        blockIndex[pair.Key] = block;
                        blocks.Add(block);
                    }
                    Split(kind, pair.Value, block.merged);
                }
                foreach (KeyValuePair<long, List<Matrix4x4>> pair in byCell)
                {
                    if (!cellIndex.TryGetValue(pair.Key, out Cell cell))
                    {
                        cell = new Cell();
                        cellIndex[pair.Key] = cell;
                        Matrix4x4 m = pair.Value[0];
                        blockIndex[Key(m.m03, m.m23, blockSize)].cells.Add(cell);
                    }
                    Split(kind, pair.Value, cell.batches);
                }
            }
            foreach (Block b in blocks)
            {
                b.bounds = Union(b.merged);
                foreach (Cell c in b.cells) c.bounds = Union(c.batches);
            }
        }

        private static long Key(float x, float z, float size)
        {
            return ((long)Mathf.FloorToInt(x / size) << 32) ^ (uint)Mathf.FloorToInt(z / size);
        }

        private static void Add(Dictionary<long, List<Matrix4x4>> map, long key, Matrix4x4 m)
        {
            if (!map.TryGetValue(key, out List<Matrix4x4> list)) map[key] = list = new List<Matrix4x4>();
            list.Add(m);
        }

        private static void Split(Kind kind, List<Matrix4x4> all, List<Batch> into)
        {
            Bounds shape = kind.lods[0].bounds;
            float radius = shape.extents.magnitude + shape.center.magnitude;
            for (int start = 0; start < all.Count; start += MaxBatch)
            {
                int count = Mathf.Min(MaxBatch, all.Count - start);
                var part = new Matrix4x4[count];
                Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
                for (int i = 0; i < count; i++)
                {
                    Matrix4x4 m = all[start + i];
                    part[i] = m;
                    float scale = Mathf.Sqrt(Mathf.Max(m.m00 * m.m00 + m.m10 * m.m10 + m.m20 * m.m20,
                        Mathf.Max(m.m01 * m.m01 + m.m11 * m.m11 + m.m21 * m.m21, m.m02 * m.m02 + m.m12 * m.m12 + m.m22 * m.m22)));
                    var p = new Vector3(m.m03, m.m13, m.m23);
                    Vector3 r = Vector3.one * (radius * scale);
                    lo = Vector3.Min(lo, p - r);
                    hi = Vector3.Max(hi, p + r);
                }
                var bounds = new Bounds();
                bounds.SetMinMax(lo, hi);
                into.Add(new Batch { kind = kind, matrices = part, bounds = bounds });
            }
        }

        private static Bounds Union(List<Batch> batches)
        {
            Vector3 lo = batches[0].bounds.min, hi = batches[0].bounds.max;
            foreach (Batch b in batches) { lo = Vector3.Min(lo, b.bounds.min); hi = Vector3.Max(hi, b.bounds.max); }
            var bounds = new Bounds();
            bounds.SetMinMax(lo, hi);
            return bounds;
        }

        private void LateUpdate()
        {
            if (view == null || !view.isActiveAndEnabled) view = Camera.main;
            if (view == null) view = FindFirstObjectByType<Camera>();
            if (view == null) return;
            GeometryUtility.CalculateFrustumPlanes(view, planes);
            Draw(view.transform.position, planes);
        }

        /// <param name="frustum">
        /// Camera planes, or null to submit everything. Batches behind the camera are skipped
        /// before their matrices are uploaded, unless they are close enough to cast a shadow into view.
        /// </param>
        public void Draw(Vector3 eye, Plane[] frustum)
        {
            culling = frustum;
            for (int i = 0; i < blocks.Count; i++)
            {
                Block block = blocks[i];
                float d = Mathf.Sqrt(block.bounds.SqrDistance(eye));
                if (d > coarsest)
                {
                    foreach (Batch b in block.merged) DrawBatch(b, d);
                    continue;
                }
                foreach (Cell cell in block.cells)
                {
                    float cd = Mathf.Sqrt(cell.bounds.SqrDistance(eye));
                    foreach (Batch b in cell.batches) DrawBatch(b, cd);
                }
            }
        }

        private void DrawBatch(Batch b, float distance)
        {
            Kind kind = b.kind;
            if (distance > kind.far || kind.material == null) return;
            if (culling != null && distance > Mathf.Min(kind.shadowDistance, ShadowReach) && !GeometryUtility.TestPlanesAABB(culling, b.bounds)) return;
            int lod = distance < kind.near ? 0 : (distance < kind.mid ? 1 : 2);
            lod = Mathf.Min(lod, kind.lods.Length - 1);
            var rp = new RenderParams(kind.material)
            {
                worldBounds = b.bounds,
                shadowCastingMode = distance < kind.shadowDistance ? ShadowCastingMode.On : ShadowCastingMode.Off,
                receiveShadows = true,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off,
                layer = gameObject.layer,
            };
            UnityGraphics.RenderMeshInstanced(rp, kind.lods[lod], 0, b.matrices);
        }
    }
}
