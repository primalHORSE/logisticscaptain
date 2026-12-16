using System.Collections.Generic;
using System.Threading.Tasks;
using LogisticCaptain.Landscape;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Builds the world at runtime: the country around Red Feather Lakes, Colorado.
    /// <see cref="LandscapeShape"/> defines the hills, granite and lakes; this class
    /// rasterises them, weathers the result, levels the pads, and paints the ground.
    ///
    /// One metre-height array, indexed [z, x], feeds both consumers:
    ///  - the rendered Unity Terrain (normalised and passed to SetHeights), and
    ///  - <see cref="TerrainSampler"/>, which the flight model uses for all ground
    ///    contact. No physics collider is created; ground contact is analytic.
    ///
    /// The map is centred on the world origin. The terrain runs <see cref="surroundWidth"/>
    /// metres past the playable edge on every side; beyond that a backdrop mesh carries
    /// the same hills to the horizon.
    /// </summary>
    [DefaultExecutionOrder(-100)] // before the flight model and mission spawn on the terrain
    public class TerrainGenerator : MonoBehaviour
    {
        [Tooltip("Build in Awake. Turn off when a MissionManager builds the terrain from a level file.")]
        public bool buildOnAwake = true;

        [Header("Terrain size / resolution")]
        [Tooltip("Playable map size in metres (square).")]
        public float terrainSize = 8000f;
        [Tooltip("Heightmap samples across the playable map. The built terrain keeps at least this density.")]
        [Range(65, 2049)] public int heightResolution = 1025;
        [Tooltip("Relief of the hills in metres.")]
        public float maxHillHeight = 240f;

        [Header("Landing plates")]
        public Vector2 originPlate = new Vector2(0f, 0f);      // A (world x, z)
        public Vector2 destPlate = new Vector2(3500f, -3200f); // B (world x, z)
        public float plateRadius = 60f;
        public float plateBlendRadius = 130f;
        public float plateHeight = 40f; // elevation of both pads

        [Header("Country around the play area")]
        [Tooltip("How far the terrain runs past the map edge while the hills rise (metres).")]
        public float surroundWidth = 900f;
        [Tooltip("Height the surrounding mountains reach above the valley, in metres. 0 = open country.")]
        public float surroundHeight = 350f;
        [Tooltip("How far inside the map edge the hills begin to rise (metres).")]
        public float surroundBlend = 250f;
        [Tooltip("Elevation of the valley floor. Set to plateHeight for pads flush with the valley.")]
        public float valleyFloor = 35f;
        [Tooltip("Compass bearing of the high snow-streaked range on the horizon (0 = +Z, 90 = +X).")]
        public float rangeBearing = 200f;

        [Header("Granite and water")]
        [Tooltip("How much granite breaks the surface. 0 = none, 1 = typical, 2 = crag country.")]
        [Range(0f, 2f)] public float granite = 1f;
        public List<LakeDef> lakes = new List<LakeDef>();
        [Tooltip("World X/Z points of a low flight line that outcrops must stay off.")]
        public List<Vector2> keepClear = new List<Vector2>();

        [Header("Forest")]
        [Tooltip("Height above the valley floor where the forest thins out (metres).")]
        public float treeLine = 170f;

        [Header("Noise")]
        public int noiseSeed = 20260615;
        [Range(1, 8)] public int octaves = 5;
        public float baseFrequency = 0.00035f;
        public float persistence = 0.5f;
        [Tooltip("Raise for hills with sharper crests and deeper draws.")]
        public float ridgeBias = 0.15f;

        [Header("Relief shaping")]
        [Tooltip("Bends the hills with large-scale noise so they lean and branch. 0 = off.")]
        public float domainWarp = 0.3f;
        [Tooltip("Scales ridgeBias: 0 = smooth hills, 1 = full crest detail.")]
        [Range(0f, 1f)] public float ridgedMultifractal = 1f;
        [Tooltip("Weathering: rain-cut draws plus talus creep. 24 = normal, 0 = off.")]
        [Range(0, 80)] public int erosionIterations = 24;
        [Tooltip("Designer mask: hand-placed ridges, passes and valleys that shape the noise. See LEVELS.md.")]
        public List<TerrainMaskDef> masks = new List<TerrainMaskDef>();

        private Terrain terrain;
        private readonly List<Object> owned = new List<Object>(); // runtime assets to release on rebuild

        public static TerrainGenerator Instance { get; private set; }
        public static Vector2 OriginPad => Instance != null ? Instance.originPlate : Vector2.zero;
        public static Vector2 DestPad => Instance != null ? Instance.destPlate : Vector2.zero;

        /// <summary>The landform behind the current terrain. Null until built.</summary>
        public LandscapeShape Shape { get; private set; }
        /// <summary>Half the width of the built terrain, play area plus surround.</summary>
        public float Extent { get; private set; }
        /// <summary>Bare granite 0..1 and forest cover 0..1 on the paint grid, indexed [z, x].</summary>
        public SurfaceMap Surface { get; private set; }

        private void Awake()
        {
            Instance = this;
            if (buildOnAwake) BuildTerrain();
        }

        private void OnDestroy()
        {
            ReleaseOwned();
            if (Instance == this) Instance = null;
        }

        private void ReleaseOwned()
        {
            foreach (Object o in owned)
                if (o != null) SafeDestroy(o);
            owned.Clear();
            terrain = null;
        }

        private static void SafeDestroy(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        [ContextMenu("Rebuild Terrain")]
        public void BuildTerrain()
        {
            Instance = this;
            ReleaseOwned();

            Shape = new LandscapeShape(this);
            float half = terrainSize * 0.5f + Mathf.Max(surroundWidth, 0f);
            Extent = half;
            int res = PickResolution(half * 2f);
            float cell = half * 2f / (res - 1);

            // ---- Heights in metres, indexed [z, x] (the layout SetHeights expects) ----
            var metres = new float[res, res];
            var rock = new float[res, res];
            LandscapeShape shape = Shape;
            Parallel.For(0, res, zi =>
            {
                float wz = -half + zi * cell;
                for (int xi = 0; xi < res; xi++)
                {
                    metres[zi, xi] = shape.Height(-half + xi * cell, wz, out float r);
                    rock[zi, xi] = r;
                }
            });

            Weather(ref metres, rock, cell);
            KeepShorelines(metres, rock, cell, half);

            // Pads last, so they always sit flush.
            FlattenDisc(metres, rock, cell, half, originPlate, plateHeight);
            FlattenDisc(metres, rock, cell, half, destPlate, plateHeight);

            // The render heights are quantised over this span, so fit it to the map.
            float top = 1f;
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                    if (metres[zi, xi] > top) top = metres[zi, xi];
            float relief = top + 5f;

            var normalized = new float[res, res];
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                {
                    float clamped = Mathf.Clamp(metres[zi, xi], 0f, relief);
                    metres[zi, xi] = clamped; // keep physics identical to what is drawn
                    normalized[zi, xi] = clamped / relief;
                }

            var data = new TerrainData();
            data.heightmapResolution = res; // must be set before size
            data.size = new Vector3(half * 2f, relief, half * 2f);
            data.SetHeights(0, 0, normalized);
            owned.Add(data);

            Surface = new SurfaceMap(1024, half);
            PaintGround(data, metres, rock, cell);

            // ---- Rendered terrain, centred on the world origin ----
            var go = new GameObject("GeneratedTerrain");
            owned.Add(go);
            go.transform.SetParent(transform, false);
            var origin = new Vector3(-half, 0f, -half);
            go.transform.SetPositionAndRotation(origin, Quaternion.identity);
            int groundLayer = LayerMask.NameToLayer("Ground");
            if (groundLayer >= 0) go.layer = groundLayer;

            terrain = go.AddComponent<Terrain>();
            terrain.terrainData = data;
            Material ground = LandscapeMaterials.Terrain();
            if (ground != null)
            {
                terrain.materialTemplate = ground;
                owned.Add(ground);
            }
            terrain.heightmapPixelError = 3f;
            terrain.basemapDistance = 1800f;
            terrain.drawInstanced = true;
            terrain.Flush();

            // ---- Analytic ground for the flight model ----
            TerrainSampler sampler = GetComponent<TerrainSampler>();
            if (sampler == null) sampler = TerrainSampler.Instance;
            if (sampler == null) sampler = gameObject.AddComponent<TerrainSampler>();
            sampler.BindHeightfield(metres, origin, half * 2f);
            sampler.WaterLevel = shape.Lakes.Count > 0 ? shape.WaterLevel : float.MinValue;

            Backdrop.Build(shape, half, treeLine, transform, owned);
            LakeSurface.Build(shape, sampler, transform, owned);

            Debug.Log($"[TerrainGenerator] Built {terrainSize} m map ({half * 2f:F0} m with surround) at {res}x{res}, {cell:F2} m cells, top {top:F0} m; {shape.Lakes.Count} lakes; pads A={originPlate} B={destPlate} at {plateHeight} m.");
        }

        /// <summary>Smallest 2^n + 1 that keeps the requested sample density over the wider terrain.</summary>
        private int PickResolution(float width)
        {
            float wanted = (heightResolution - 1) * width / Mathf.Max(terrainSize, 1f);
            int n = 64;
            while (n < wanted * 0.98f && n < 2048) n *= 2;
            return n + 1;
        }

        // ============================= WEATHERING =============================

        private void Weather(ref float[,] metres, float[,] rock, float cell)
        {
            if (erosionIterations <= 0) return;
            int res = metres.GetLength(0);
            var before = (float[,])metres.Clone();
            int droplets = (int)((long)res * res * erosionIterations / 24 / 7);
            HeightfieldErosion.Hydraulic(metres, rock, cell, droplets, noiseSeed + 401);
            HeightfieldErosion.Thermal(ref metres, rock, cell, Mathf.Min(erosionIterations, 80));

            // Fade the weathering out at the rim, where the backdrop continues the raw shape.
            int rim = Mathf.Max(Mathf.CeilToInt(90f / cell), 2);
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                {
                    int e = Mathf.Min(Mathf.Min(xi, res - 1 - xi), Mathf.Min(zi, res - 1 - zi));
                    if (e < rim) metres[zi, xi] = Mathf.Lerp(before[zi, xi], metres[zi, xi], e / (float)rim);
                }
        }

        /// <summary>Silt must not fill a lake or drown its banks: hold both sides of the shoreline.</summary>
        private void KeepShorelines(float[,] metres, float[,] rock, float cell, float half)
        {
            int res = metres.GetLength(0);
            LandscapeShape shape = Shape;
            float water = shape.WaterLevel;
            bool any = shape.Lakes.Count > 0;
            Parallel.For(0, res, zi =>
            {
                float wz = -half + zi * cell;
                for (int xi = 0; xi < res; xi++)
                {
                    float d = any ? shape.ShoreDistance(-half + xi * cell, wz) : 1000f;
                    if (d > 0f) metres[zi, xi] = Mathf.Max(metres[zi, xi], water + Mathf.Min(d * 0.03f, 0.6f));
                    else if (rock[zi, xi] < 0.3f) metres[zi, xi] = Mathf.Min(metres[zi, xi], water - Mathf.Min(-d * 0.05f, 0.8f));
                }
            });
        }

        /// <summary>Flattens a circular landing area to <paramref name="targetH"/> and blends the rim.</summary>
        private void FlattenDisc(float[,] metres, float[,] rock, float cell, float half, Vector2 centerWorld, float targetH)
        {
            int res = metres.GetLength(0);
            int cx = Mathf.RoundToInt((centerWorld.x + half) / cell);
            int cz = Mathf.RoundToInt((centerWorld.y + half) / cell);
            int rBlend = Mathf.CeilToInt(plateBlendRadius / cell) + 1;
            float blendWidth = Mathf.Max(plateBlendRadius - plateRadius, 0.01f);

            for (int zi = cz - rBlend; zi <= cz + rBlend; zi++)
            {
                if (zi < 0 || zi >= res) continue;
                for (int xi = cx - rBlend; xi <= cx + rBlend; xi++)
                {
                    if (xi < 0 || xi >= res) continue;
                    float dx = -half + xi * cell - centerWorld.x;
                    float dz = -half + zi * cell - centerWorld.y;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist > plateBlendRadius) continue;

                    float t = dist <= plateRadius ? 0f : Mathf.SmoothStep(0f, 1f, (dist - plateRadius) / blendWidth);
                    metres[zi, xi] = Mathf.Lerp(targetH, metres[zi, xi], t);
                    rock[zi, xi] *= t;
                }
            }
        }

        // ============================= GROUND PAINT =============================

        /// <summary>
        /// Splat map. Golden bunchgrass and sage in the parks, green sedge where it is
        /// damp, needle duff under the pines, granite where it breaks through and a skirt
        /// of grus (the pink gravel granite rots into) around it and along the shores.
        /// </summary>
        private void PaintGround(TerrainData data, float[,] metres, float[,] rock, float cell)
        {
            data.terrainLayers = LandscapeMaterials.GroundLayers(owned);
            SurfaceMap map = Surface;
            int n = map.Resolution;
            data.alphamapResolution = n;
            data.baseMapResolution = 2048;
            int res = metres.GetLength(0);
            float half = Extent;
            LandscapeShape shape = Shape;
            var alpha = new float[n, n, LandscapeMaterials.LayerCount]; // [z, x, layer]

            Parallel.For(0, n, az =>
            {
                float wz = -half + az / (float)(n - 1) * half * 2f;
                int sz = Mathf.Clamp(Mathf.RoundToInt(az / (float)(n - 1) * (res - 1)), 1, res - 2);
                for (int ax = 0; ax < n; ax++)
                {
                    float wx = -half + ax / (float)(n - 1) * half * 2f;
                    int sx = Mathf.Clamp(Mathf.RoundToInt(ax / (float)(n - 1) * (res - 1)), 1, res - 2);
                    float h = metres[sz, sx];
                    float gx = (metres[sz, sx + 1] - metres[sz, sx - 1]) / (2f * cell);
                    float gz = (metres[sz + 1, sx] - metres[sz - 1, sx]) / (2f * cell);
                    float steep = Mathf.Sqrt(gx * gx + gz * gz);
                    float r = rock[sz, sx];

                    float cover = shape.ForestCover(wx, wz, h, gx, gz, r, treeLine);
                    float wet = shape.Moisture(wx, wz, h);
                    float shore = shape.Lakes.Count > 0 ? shape.ShoreDistance(wx, wz) : 1000f;
                    map.Cover[az, ax] = cover;

                    float mottle = LandscapeNoise.Fbm(wx * 0.035f, wz * 0.035f, 3, noiseSeed + 501);
                    float patch = LandscapeNoise.Fbm(wx * 0.009f, wz * 0.009f, 3, noiseSeed + 503);

                    float graniteW = Mathf.Max(LandscapeNoise.Smooth(0.45f, 0.85f, r + mottle * 0.25f),
                                               LandscapeNoise.Smooth(1.05f, 1.45f, steep + mottle * 0.2f));
                    // Soil and grass settle on the flat tops between joints.
                    graniteW *= 1f - 0.75f * LandscapeNoise.Smooth(0.35f, 0.08f, steep) * LandscapeNoise.Smooth(-0.1f, 0.5f, patch + mottle * 0.5f);
                    map.Rock[az, ax] = Mathf.Max(graniteW, r * 0.6f);
                    float left = 1f - graniteW;

                    float grus = Mathf.Max(LandscapeNoise.Smooth(0.02f, 0.45f, r + mottle * 0.2f),
                                           0.45f * LandscapeNoise.Smooth(0.75f, 1.20f, steep + mottle * 0.4f));
                    // Beaches: gravel at and below the waterline, broken by grassy banks.
                    float beach = LandscapeNoise.Smooth(5f, 0f, shore) * LandscapeNoise.Smooth(-0.35f, 0.15f, patch);
                    if (shore < 0f) beach = 1f;
                    grus = Mathf.Clamp01(Mathf.Max(Mathf.Max(grus, beach), LandscapeNoise.Smooth(0.45f, 0.8f, mottle) * 0.55f)) * left;
                    left -= grus;

                    float duff = LandscapeNoise.Smooth(0.18f, 0.75f, cover + mottle * 0.3f) * 0.92f * left;
                    left -= duff;
                    float sedge = LandscapeNoise.Smooth(0.30f, 0.85f, wet + mottle * 0.25f + patch * 0.18f) * left;
                    left -= sedge;
                    float sage = LandscapeNoise.Smooth(0.05f, 0.45f, patch + mottle * 0.35f) * 0.85f * left;
                    left -= sage;

                    alpha[az, ax, LandscapeMaterials.Meadow] = left;
                    alpha[az, ax, LandscapeMaterials.Sedge] = sedge;
                    alpha[az, ax, LandscapeMaterials.Duff] = duff;
                    alpha[az, ax, LandscapeMaterials.Granite] = graniteW;
                    alpha[az, ax, LandscapeMaterials.Grus] = grus;
                    alpha[az, ax, LandscapeMaterials.Sage] = sage;
                    map.Grass[az, ax] = left + sage;
                    map.Sedge[az, ax] = sedge;
                    map.SageMix[az, ax] = sage;
                }
            });
            data.SetAlphamaps(0, 0, alpha);
        }
    }

    /// <summary>What covers the ground, on a regular grid over the built terrain. Values 0..1.</summary>
    public sealed class SurfaceMap
    {
        public readonly int Resolution;
        public readonly float Half;
        public readonly float[,] Cover, Rock, Grass, Sedge, SageMix; // [z, x]

        public SurfaceMap(int resolution, float half)
        {
            Resolution = resolution;
            Half = half;
            Cover = new float[resolution, resolution];
            Rock = new float[resolution, resolution];
            Grass = new float[resolution, resolution];
            Sedge = new float[resolution, resolution];
            SageMix = new float[resolution, resolution];
        }

        public float Sample(float[,] map, float x, float z)
        {
            float fx = Mathf.Clamp01((x + Half) / (2f * Half)) * (Resolution - 1);
            float fz = Mathf.Clamp01((z + Half) / (2f * Half)) * (Resolution - 1);
            int x0 = Mathf.Min((int)fx, Resolution - 2), z0 = Mathf.Min((int)fz, Resolution - 2);
            float tx = fx - x0, tz = fz - z0;
            float a = map[z0, x0] + (map[z0, x0 + 1] - map[z0, x0]) * tx;
            float b = map[z0 + 1, x0] + (map[z0 + 1, x0 + 1] - map[z0 + 1, x0]) * tx;
            return a + (b - a) * tz;
        }
    }
}
