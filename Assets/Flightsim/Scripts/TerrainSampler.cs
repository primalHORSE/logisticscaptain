using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Single source of truth for ground height. Wraps the runtime-built heightfield
    /// made by TerrainGenerator (falls back to a Unity Terrain component if present).
    ///
    /// Heights are bilinearly interpolated from TerrainData.GetHeights directly: the
    /// native Terrain.SampleHeight cache does not reliably refresh when a runtime
    /// TerrainData is modified (observed in-editor: SampleHeight kept returning stale
    /// values after SetHeights), while GetHeights always reflects current data.
    /// </summary>
    public class TerrainSampler : MonoBehaviour
    {
        public static TerrainSampler Instance { get; private set; }

        private Terrain heightfieldTerrain;

        private void Awake() => Instance = this;
        private void OnDestroy() { if (Instance == this) Instance = null; }

        /// <summary>World-space ground height under a world (x, y=z) position.</summary>
        public float SampleHeight(Vector2 xz) => SampleHeight(xz.x, xz.y);

        /// <summary>World-space ground height under (x, z).</summary>
        public float SampleHeight(float x, float z)
        {
            if (heightfieldTerrain != null)
                return SampleFromTerrain(heightfieldTerrain, x, z);
            if (Terrain.activeTerrain != null)
                return SampleFromTerrain(Terrain.activeTerrain, x, z);
            return 0f;
        }

        public void BindHeightfield(Terrain t) => heightfieldTerrain = t;

        /// <summary>Bilinear height sample straight from the terrain's heightmap data.</summary>
        private static float SampleFromTerrain(Terrain t, float x, float z)
        {
            TerrainData d = t.terrainData;
            if (d == null) return 0f;

            Transform tr = t.transform;
            Vector3 pos = tr.position;
            Vector3 scale = tr.lossyScale;
            Vector3 size = d.size;

            // World -> terrain-local (assumes axis-aligned terrain; rotate by inverse for safety).
            Vector3 local = tr.rotation == Quaternion.identity
                ? new Vector3(x - pos.x, 0f, z - pos.z)
                : tr.InverseTransformPoint(new Vector3(x, pos.y, z));

            float u = (local.x / scale.x + size.x * 0.5f) / size.x;
            float v = (local.z / scale.z + size.z * 0.5f) / size.z;
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);

            int res = d.heightmapResolution;
            float fx = u * (res - 1f);
            float fz = v * (res - 1f);
            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, res - 2);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, res - 2);
            float tx = fx - x0;
            float tz = fz - z0;

            float[,] h = d.GetHeights(x0, z0, 2, 2);
            float h00 = h[0, 0], h10 = h[1, 0], h01 = h[0, 1], h11 = h[1, 1];
            float nx0 = Mathf.Lerp(h00, h10, tx);
            float nx1 = Mathf.Lerp(h01, h11, tx);
            float norm = Mathf.Lerp(nx0, nx1, tz);

            return pos.y + norm * size.y * scale.y;
        }

        /// <summary>Approximate surface normal from finite differences.</summary>
        public Vector3 SampleNormal(float x, float z, float eps = 1.5f)
        {
            float hL = SampleHeight(x - eps, z);
            float hR = SampleHeight(x + eps, z);
            float hD = SampleHeight(x, z - eps);
            float hU = SampleHeight(x, z + eps);
            return new Vector3(hL - hR, 2f * eps, hD - hU).normalized;
        }
    }
}
