using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Single source of truth for ground height. Holds the metre heightfield that
    /// TerrainGenerator produced and samples it bilinearly in managed code: no
    /// native calls and no allocations, so the flight model can query it thousands
    /// of times per second. The rendered Unity Terrain is built from the same array,
    /// so what you see is what the skids touch.
    /// </summary>
    public class TerrainSampler : MonoBehaviour
    {
        public static TerrainSampler Instance { get; private set; }

        private float[,] heights;   // metres, indexed [z, x]
        private int resolution;
        private float originX, originZ, cellSize, baseY;

        public bool HasHeightfield => heights != null;

        private void Awake() => Instance = this;
        private void OnDestroy() { if (Instance == this) Instance = null; }

        /// <summary>
        /// Binds a square heightfield. <paramref name="metreHeights"/> is indexed [z, x];
        /// <paramref name="origin"/> is the world position of sample [0, 0].
        /// </summary>
        public void BindHeightfield(float[,] metreHeights, Vector3 origin, float worldSize)
        {
            Instance = this; // BindHeightfield can run in the same frame the component was added
            heights = metreHeights;
            resolution = metreHeights.GetLength(0);
            originX = origin.x;
            originZ = origin.z;
            baseY = origin.y;
            cellSize = worldSize / (resolution - 1);
        }

        /// <summary>World-space ground height under a world (x, z) position.</summary>
        public float SampleHeight(Vector2 xz) => SampleHeight(xz.x, xz.y);

        /// <summary>Elevation of the lake surface. Lakes are the only ground below it.</summary>
        public float WaterLevel { get; set; } = float.MinValue;

        /// <summary>True where the ground at (x, z) lies under a lake.</summary>
        public bool IsWater(float x, float z) => WaterLevel > float.MinValue && SampleBed(x, z) < WaterLevel;

        /// <summary>
        /// World-space height of the surface under (x, z): ground, or the water over it, so
        /// altitude, ground effect and the camera all treat a lake as a floor. Clamps outside the map.
        /// </summary>
        public float SampleHeight(float x, float z) => Mathf.Max(SampleBed(x, z), WaterLevel);

        /// <summary>World-space height of the ground itself, lake beds included.</summary>
        public float SampleBed(float x, float z)
        {
            if (heights == null) return 0f;

            float fx = Mathf.Clamp((x - originX) / cellSize, 0f, resolution - 1f);
            float fz = Mathf.Clamp((z - originZ) / cellSize, 0f, resolution - 1f);
            int x0 = Mathf.Min((int)fx, resolution - 2);
            int z0 = Mathf.Min((int)fz, resolution - 2);
            float tx = fx - x0;
            float tz = fz - z0;

            float h0 = Mathf.Lerp(heights[z0, x0], heights[z0, x0 + 1], tx);
            float h1 = Mathf.Lerp(heights[z0 + 1, x0], heights[z0 + 1, x0 + 1], tx);
            return baseY + Mathf.Lerp(h0, h1, tz);
        }

        /// <summary>Surface normal from central differences.</summary>
        public Vector3 SampleNormal(float x, float z, float eps = 0.75f)
        {
            float hL = SampleHeight(x - eps, z);
            float hR = SampleHeight(x + eps, z);
            float hD = SampleHeight(x, z - eps);
            float hU = SampleHeight(x, z + eps);
            return new Vector3(hL - hR, 2f * eps, hD - hU).normalized;
        }
    }
}
