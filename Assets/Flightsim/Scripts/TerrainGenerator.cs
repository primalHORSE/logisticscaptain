using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Builds the world at runtime: a procedural heightfield (layered value noise
    /// with a ridge component) with two flattened landing areas for the origin (A)
    /// and destination (B) pads.
    ///
    /// One metre-height array, indexed [z, x], feeds both consumers:
    ///  - the rendered Unity Terrain (normalised and passed to SetHeights), and
    ///  - <see cref="TerrainSampler"/>, which the flight model uses for all ground
    ///    contact. No physics collider is created; ground contact is analytic.
    ///
    /// The map is centred on the world origin, so world (0, 0) is the map centre.
    /// </summary>
    [DefaultExecutionOrder(-100)] // before the flight model and mission spawn on the terrain
    public class TerrainGenerator : MonoBehaviour
    {
        [Tooltip("Build in Awake. Turn off when a MissionManager builds the terrain from a level file.")]
        public bool buildOnAwake = true;

        [Header("Terrain size / resolution")]
        [Tooltip("Terrain size in metres (square).")]
        public float terrainSize = 8000f;
        [Tooltip("Heightmap resolution. Unity snaps it to 2^n + 1.")]
        [Range(65, 2049)] public int heightResolution = 1025;
        [Tooltip("Peak terrain relief in metres before flattening.")]
        public float maxHillHeight = 240f;

        [Header("Landing plates")]
        public Vector2 originPlate = new Vector2(0f, 0f);      // A (world x, z)
        public Vector2 destPlate = new Vector2(3500f, -3200f); // B (world x, z)
        public float plateRadius = 60f;
        public float plateBlendRadius = 130f;
        public float plateHeight = 40f; // elevation of both pads

        [Header("Mountains around the play area")]
        [Tooltip("How far past the map edge the ring of mountains extends (metres).")]
        public float surroundWidth = 1500f;
        [Tooltip("Height of the mountain tops above the pads, in metres.")]
        public float surroundHeight = 350f;
        [Tooltip("How far the slopes start rising from the map edge (metres).")]
        public float surroundBlend = 250f;
        [Tooltip("The valley floor is levelled to this elevation; peaks rise above it. Set to plateHeight for pads flush with the valley.")]
        public float valleyFloor = 35f;

        [Header("Forest")]
        [Tooltip("Terrain elevation above which the forest thins out to nothing (metres).")]
        public float treeLine = 170f;

        [Header("Noise")]
        public int noiseSeed = 20260615;
        [Range(1, 8)] public int octaves = 5;
        public float baseFrequency = 0.00035f;
        public float persistence = 0.5f;
        [Tooltip("Raise for ridged, mountainous terrain.")]
        public float ridgeBias = 0.15f;

        [Header("Relief shaping")]
        [Tooltip("Bends the ridges with large-scale noise so they read as natural ranges. 0 = off.")]
        public float domainWarp = 0.3f;
        [Tooltip("Sharpens ridgelines: each octave gates the next, like ridged multifractal noise. 0 = off.")]
        [Range(0f, 1f)] public float ridgedMultifractal = 1f;
        [Tooltip("Talus-weathering passes: steep faces collapse to their angle of repose, softening impossible cliffs.")]
        [Range(0, 80)] public int erosionIterations = 24;
        [Tooltip("Designer mask: hand-placed ridges, passes and valleys that shape the noise. See LEVELS.md.")]
        public List<TerrainMaskDef> masks = new List<TerrainMaskDef>();

        private Terrain terrain;

        public static TerrainGenerator Instance { get; private set; }
        public static Vector2 OriginPad => Instance != null ? Instance.originPlate : Vector2.zero;
        public static Vector2 DestPad => Instance != null ? Instance.destPlate : Vector2.zero;

        private void Awake()
        {
            Instance = this;
            if (buildOnAwake) BuildTerrain();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        [ContextMenu("Rebuild Terrain")]
        public void BuildTerrain()
        {
            Instance = this;

            // Remove the previously generated terrain, if any.
            if (terrain != null)
            {
                TerrainData oldData = terrain.terrainData;
                Material oldMat = terrain.materialTemplate;
                SafeDestroy(terrain.gameObject);
                if (oldData != null) SafeDestroy(oldData);
                // The runtime terrain material is not destroyed with the GameObject.
                if (oldMat != null) SafeDestroy(oldMat);
                terrain = null;
            }

            float relief = maxHillHeight + surroundHeight * 1.2f + 20f;
            TerrainData data = new TerrainData();
            data.heightmapResolution = heightResolution;   // must be set before size
            int res = data.heightmapResolution;            // Unity may have snapped it
            data.size = new Vector3(terrainSize, relief, terrainSize);

            float half = terrainSize * 0.5f;
            float cell = terrainSize / (res - 1);

            // ---- Heights in metres, indexed [z, x] (the layout SetHeights expects) ----
            float[] freq = new float[octaves];
            float[] amp = new float[octaves];
            Vector2[] offsets = new Vector2[octaves];
            var rng = new System.Random(noiseSeed);
            float f = baseFrequency, a = 1f;
            for (int o = 0; o < octaves; o++)
            {
                freq[o] = f;
                amp[o] = a;
                offsets[o] = new Vector2(rng.Next(-4096, 4096), rng.Next(-4096, 4096));
                f *= 2.03f;
                a *= persistence;
            }

            float[,] metres = new float[res, res];
            float warpFreq = baseFrequency * 2.7f;
            for (int zi = 0; zi < res; zi++)
            {
                float wz = -half + zi * cell;
                for (int xi = 0; xi < res; xi++)
                {
                    float wx = -half + xi * cell;

                    // Domain warp: offset the sample point with a large-scale noise
                    // field so ridges bend like real ranges instead of running straight.
                    float swx = wx, swz = wz;
                    if (domainWarp > 0f)
                    {
                        float warpAmp = domainWarp * terrainSize * 0.35f;
                        swx += ValueNoise(wx * warpFreq + 311.7f, wz * warpFreq - 122.3f) * warpAmp;
                        swz += ValueNoise(wx * warpFreq - 780.1f, wz * warpFreq + 452.9f) * warpAmp;
                    }

                    float n;
                    float ridge;
                    if (ridgedMultifractal > 0f)
                    {
                        n = FractalNoise(swx, swz, freq, amp, offsets) * (1f - ridgedMultifractal)
                            + RidgedMultifractal(swx, swz, freq, amp, offsets) * ridgedMultifractal;
                        ridge = 1f - Mathf.Abs(FractalNoise(swx + 913f, swz - 517f, freq, amp, offsets));
                    }
                    else
                    {
                        n = FractalNoise(swx, swz, freq, amp, offsets);
                        ridge = 1f - Mathf.Abs(n);
                    }
                    float h = n * (1f - ridgeBias) + ridge * ridgeBias;
                    h = Mathf.InverseLerp(-0.6f, 0.9f, h);
                    float m = h * maxHillHeight;

                    ApplyMasks(ref m, wx, wz);
                    metres[zi, xi] = m;
                }
            }

            RaiseMountains(metres, cell, half);

            // Talus weathering: steep faces shed material down to the angle of
            // repose, so cliffs soften into scree slopes like real ranges.
            if (erosionIterations > 0)
                ThermalErode(metres, cell);

            // Level the valley floor to the neutral plane: everything below the
            // floor becomes flat ground, peaks and ridges keep their full height.
            for (int zi = 0; zi < res; zi++)
                for (int xi = 0; xi < res; xi++)
                    metres[zi, xi] = Mathf.Max(metres[zi, xi], valleyFloor);

            // Pads last, so they always sit flush on the neutral valley floor.
            FlattenDisc(metres, cell, half, originPlate, plateHeight);
            FlattenDisc(metres, cell, half, destPlate, plateHeight);

            float[,] normalized = new float[res, res];
            for (int zi = 0; zi < res; zi++)
            {
                for (int xi = 0; xi < res; xi++)
                {
                    float clamped = Mathf.Clamp(metres[zi, xi], 0f, relief);
                    metres[zi, xi] = clamped;               // keep physics identical to what is drawn
                    normalized[zi, xi] = clamped / relief;
                }
            }
            data.SetHeights(0, 0, normalized);

            ApplySurfaceAppearance(data, metres, cell, relief);

            // ---- Rendered terrain, centred on the world origin ----
            GameObject go = new GameObject("GeneratedTerrain");
            go.transform.SetParent(transform, false);
            Vector3 origin = new Vector3(-half, 0f, -half);
            go.transform.SetPositionAndRotation(origin, Quaternion.identity);
            int groundLayer = LayerMask.NameToLayer("Ground");
            if (groundLayer >= 0) go.layer = groundLayer;

            terrain = go.AddComponent<Terrain>();
            terrain.terrainData = data;
            // The built-in terrain material renders magenta under HDRP.
            Shader terrainShader = Shader.Find("HDRP/TerrainLit");
            if (terrainShader != null) terrain.materialTemplate = new Material(terrainShader);
            terrain.heightmapPixelError = 4f;
            terrain.basemapDistance = 2000f;
            terrain.drawInstanced = true;
            terrain.Flush();

            // ---- Analytic ground for the flight model ----
            TerrainSampler sampler = GetComponent<TerrainSampler>();
            if (sampler == null) sampler = TerrainSampler.Instance;
            if (sampler == null) sampler = gameObject.AddComponent<TerrainSampler>();
            sampler.BindHeightfield(metres, origin, terrainSize);

            Debug.Log($"[TerrainGenerator] Built {terrainSize} m terrain at {res}x{res}; pads A={originPlate} B={destPlate} at {plateHeight} m.");
        }

        private static void SafeDestroy(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        // ============================= SURFACE APPEARANCE =============================

        /// <summary>
        /// Procedural grass / rock / snow splat map: snow on the peaks, rock on steep
        /// slopes and mid elevations, grass elsewhere, with noise-broken borders.
        /// Around the tree line the grass fades into a dark rocky band so the
        /// mountain flanks read as scree and bare rock instead of open meadow.
        /// </summary>
        private void ApplySurfaceAppearance(TerrainData data, float[,] metres, float cell, float relief)
        {
            var grass = MakeTerrainLayer("ProcGrass", new Color(0.24f, 0.36f, 0.16f), new Color(0.31f, 0.45f, 0.20f), 1);
            var rock = MakeTerrainLayer("ProcRock", new Color(0.36f, 0.33f, 0.30f), new Color(0.46f, 0.43f, 0.40f), 2);
            var snow = MakeTerrainLayer("ProcSnow", new Color(0.82f, 0.84f, 0.88f), new Color(0.92f, 0.93f, 0.96f), 3);
            var scree = MakeTerrainLayer("ProcScree", new Color(0.30f, 0.27f, 0.23f), new Color(0.40f, 0.36f, 0.30f), 4);
            data.terrainLayers = new[] { grass, rock, snow, scree };

            // Where the forest gives up, in relief-normalised units.
            float treeLineFrac = Mathf.Clamp01(treeLine / relief);
            float band = 0.10f; // width of the forest/scree transition

            const int texRes = 1024;
            data.alphamapResolution = texRes;
            int res = metres.GetLength(0);
            float[,,] alpha = new float[texRes, texRes, 4]; // [z, x, layer]
            for (int az = 0; az < texRes; az++)
            {
                int sz = Mathf.Clamp(Mathf.RoundToInt((az + 0.5f) / texRes * (res - 1)), 1, res - 2);
                for (int ax = 0; ax < texRes; ax++)
                {
                    int sx = Mathf.Clamp(Mathf.RoundToInt((ax + 0.5f) / texRes * (res - 1)), 1, res - 2);
                    float h = metres[sz, sx] / relief;
                    float hL = metres[sz, sx - 1], hR = metres[sz, sx + 1];
                    float hD = metres[sz - 1, sx], hU = metres[sz + 1, sx];
                    float dhdx = (hR - hL) / (2f * cell);
                    float dhdz = (hU - hD) / (2f * cell);
                    float slopeDeg = Mathf.Atan(Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz)) * Mathf.Rad2Deg;

                    // Concavity (negative Laplacian): hollows collect scree and read
                    // as gullies and drainage lines even on gentle terrain.
                    float lap = (hL + hR + hD + hU - 4f * metres[sz, sx]) / (cell * cell);
                    float concavity = Mathf.Clamp01(lap * cell * 6f); // >0 in hollows

                    float n = Mathf.PerlinNoise(ax * 0.0065f + 95.9f, az * 0.0065f + 51.1f);
                    float snowLine = 0.5f + (n - 0.5f) * 0.08f;
                    float rockLine = 0.24f + (n - 0.5f) * 0.10f;

                    float snowW = Mathf.Clamp01((h - snowLine) / 0.06f);
                    // Bare rock: above the tree line, or on genuinely steep faces.
                    float rockW = Mathf.Max(Mathf.Clamp01((h - rockLine) / 0.08f), Mathf.InverseLerp(18f, 34f, slopeDeg));
                    rockW *= 1f - snowW;

                    // Scree belt around the tree line, plus talus in the gullies.
                    float treeLocal = treeLineFrac + (n - 0.5f) * 0.05f;
                    float screeW = Mathf.Clamp01((h - (treeLocal - band * 0.5f)) / band);
                    screeW = Mathf.Max(screeW * 0.85f, Mathf.Max(rockW, concavity * 0.7f));
                    screeW *= 1f - snowW;

                    float grassW = Mathf.Clamp01(1f - screeW - snowW);
                    float total = Mathf.Max(grassW + screeW + snowW, 0.0001f);

                    alpha[az, ax, 0] = grassW / total;
                    alpha[az, ax, 1] = rockW / total;
                    alpha[az, ax, 2] = snowW / total;
                    alpha[az, ax, 3] = screeW / total;
                }
            }
            data.SetAlphamaps(0, 0, alpha);
        }

        private TerrainLayer MakeTerrainLayer(string layerName, Color baseC, Color detailC, int seed)
        {
            var layer = new TerrainLayer();
            LogisticCaptain.Graphics.ProceduralTextures.MakeTerrainLayerTextures(
                out Texture2D diffuse, out Texture2D normal, baseC, detailC, seed, 1024);
            layer.diffuseTexture = diffuse;
            layer.normalMapTexture = normal;
            layer.tileSize = new Vector2(20f, 20f);
            return layer;
        }

        private Texture2D MakeNoiseTexture(string texName, Color a, Color b, int seed, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = texName;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 4;
            tex.hideFlags = HideFlags.DontSave;

            // Coarse random grid (wrapping, so the tile repeats seamlessly), bilinear
            // upsampled, plus per-pixel jitter for cheap variation.
            var rnd = new System.Random(seed);
            const int g = 16;
            float[,] grid = new float[g, g];
            for (int i = 0; i < g; i++)
                for (int j = 0; j < g; j++)
                    grid[i, j] = (float)rnd.NextDouble();

            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float fx = (float)x / size * g;
                    float fy = (float)y / size * g;
                    int ix = Mathf.FloorToInt(fx) % g;
                    int iy = Mathf.FloorToInt(fy) % g;
                    int ix1 = (ix + 1) % g;
                    int iy1 = (iy + 1) % g;
                    float tx = fx - Mathf.Floor(fx);
                    float ty = fy - Mathf.Floor(fy);
                    float v = Mathf.Lerp(Mathf.Lerp(grid[ix, iy], grid[ix1, iy], tx),
                                         Mathf.Lerp(grid[ix, iy1], grid[ix1, iy1], tx), ty);
                    float jitter = (float)rnd.NextDouble() * 0.15f;
                    v = Mathf.Clamp01(v * (1f - jitter * 0.5f) + jitter);
                    px[y * size + x] = Color.Lerp(a, b, v);
                }
            }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        // ============================= HEIGHT SHAPING =============================

        /// <summary>
        /// Raises a ring of mountains around the map edge so every level sits in a
        /// valley. The rise starts at the map boundary and reaches full height after
        /// <see cref="surroundBlend"/> metres, modulated by a low-frequency noise so
        /// the skyline is peaks and passes instead of a uniform cone.
        /// </summary>
        private void RaiseMountains(float[,] metres, float cell, float half)
        {
            int res = metres.GetLength(0);
            int span = Mathf.CeilToInt((surroundWidth + surroundBlend) / cell) + 1;
            int minI = Mathf.Max(0, res - 1 - span);
            float blend = Mathf.Max(surroundBlend, 1f);

            for (int zi = minI; zi < res; zi++)
            {
                for (int xi = minI; xi < res; xi++)
                {
                    float wx = -half + xi * cell;
                    float wz = -half + zi * cell;
                    float edge = Mathf.Max(Mathf.Abs(wx), Mathf.Abs(wz)); // Chebyshev: all four sides and corners
                    if (edge <= half) continue;

                    float t = Mathf.Clamp01((edge - half) / blend);
                    // Low-frequency modulation, sampled in world space so the pattern
                    // is continuous around all four edges.
                    float n = ValueNoise(wx * 0.0006f, wz * 0.0006f) * 0.5f + 0.5f; // 0..1
                    float height = surroundHeight * (0.45f + 0.75f * n);
                    // Ease into the slope so the valley floor stays flat until the rise begins.
                    float w = t * t * (3f - 2f * t);
                    metres[zi, xi] += height * w;
                }
            }
        }

        /// <summary>Flattens a circular landing area to <paramref name="targetH"/> and blends the rim.</summary>
        private void FlattenDisc(float[,] metres, float cell, float half, Vector2 centerWorld, float targetH)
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
                }
            }
        }

        private float FractalNoise(float wx, float wz, float[] freq, float[] amp, Vector2[] off)
        {
            float sum = 0f;
            for (int o = 0; o < freq.Length; o++)
                sum += ValueNoise(wx * freq[o] + off[o].x, wz * freq[o] + off[o].y) * amp[o];
            return sum * 0.7f; // roughly -1..1
        }

        /// <summary>
        /// Ridged multifractal: each octave's value gates the next, so detail gathers
        /// into sharp ridgelines and fades on the gentle floors between them.
        /// </summary>
        private float RidgedMultifractal(float wx, float wz, float[] freq, float[] amp, Vector2[] off)
        {
            float sum = 0f;
            float weight = 1f;
            for (int o = 0; o < freq.Length; o++)
            {
                float signal = 1f - Mathf.Abs(ValueNoise(wx * freq[o] + off[o].x, wz * freq[o] + off[o].y));
                signal *= signal;                 // sharpen the crest
                signal *= weight;                 // quiet octaves stay quiet near ridges
                weight = Mathf.Clamp01(signal * 2f);
                sum += (signal * 2f - 1f) * amp[o];
            }
            return sum * 0.7f;
        }

        /// <summary>
        /// Thermal (talus) erosion: sweep the grid, sliding any material whose slope
        /// to a neighbour exceeds the angle of repose downhill. Softens impossible
        /// cliffs into scree slopes and is fully deterministic.
        /// </summary>
        private void ThermalErode(float[,] metres, float cell)
        {
            const float talusSlope = 0.75f; // tan(37°)
            float talus = talusSlope * cell;
            int res = metres.GetLength(0);
            // The sweep reads scratch[(zi+1)*res + ...] on the last inner row,
            // so it needs (res+2)*res entries, not res*res.
            float[] scratch = new float[(res + 2) * res];

            for (int iter = 0; iter < erosionIterations; iter++)
            {
                for (int zi = 1; zi < res - 1; zi++)
                {
                    // Row into scratch keeps every neighbour read to pre-pass values.
                    // (Array.Copy does not accept 2D arrays; copy the row explicitly.)
                    for (int xi = 0; xi < res; xi++) scratch[xi] = metres[zi, xi];
                    for (int xi = 1; xi < res - 1; xi++)
                    {
                        float h = metres[zi, xi];
                        float lowest = h;
                        float lowestSum = 0f;
                        int lowestCount = 0;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                float nh = scratch[(zi + dz) * res + (xi + dx)];
                                float diff = h - nh;
                                float limit = (dx != 0 && dz != 0) ? talus * 1.41421356f : talus;
                                if (diff > limit)
                                {
                                    float move = (diff - limit) * 0.5f;
                                    if (nh - move < lowest) { lowest = nh - move; lowestSum = 0f; lowestCount = 0; }
                                    if (nh - move <= lowest + 0.001f) { lowestSum += nh - move; lowestCount++; }
                                }
                            }
                        }
                        if (lowestCount == 0) continue;
                        float drop = (h - lowestSum / lowestCount) * 0.5f;
                        metres[zi, xi] = h - drop;
                    }
                }
            }
        }

        /// <summary>
        /// Designer mask: hand-painted polylines steer the procedural noise.
        /// A ridge adds relief, a pass carves a gap, a valley cuts a low corridor.
        /// Segments fade smoothly at both ends so nothing pops.
        /// </summary>
        private void ApplyMasks(ref float metres, float wx, float wz)
        {
            if (masks == null) return;
            for (int mi = 0; mi < masks.Count; mi++)
            {
                TerrainMaskDef mask = masks[mi];
                if (mask == null || mask.points == null || mask.points.Count < 2) continue;

                float halfWidth = Mathf.Max(mask.widthMeters * 0.5f, 1f);
                float reach = halfWidth * 2f;
                float sign = mask.type == "ridge" ? 1f : -1f;

                for (int p = 0; p < mask.points.Count - 1; p++)
                {
                    float ax = mask.points[p].x, az = mask.points[p].z;
                    float bx = mask.points[p + 1].x, bz = mask.points[p + 1].z;

                    float ex = bx - ax, ez = bz - az;
                    float len2 = ex * ex + ez * ez;
                    float t = len2 > 0f ? Mathf.Clamp01(((wx - ax) * ex + (wz - az) * ez) / len2) : 0f;
                    float dx = wx - (ax + ex * t);
                    float dz = wz - (az + ez * t);
                    float dist2 = dx * dx + dz * dz;
                    if (dist2 >= reach * reach) continue;

                    float dist = Mathf.Sqrt(dist2);
                    float fall = 1f - dist / halfWidth;
                    if (fall <= 0f) continue;
                    fall *= fall * (3f - 2f * fall); // smooth cross-section

                    // Fade the ends of each segment into the surrounding terrain.
                    float segLen = Mathf.Sqrt(len2);
                    float endFade = segLen > 1f ? Mathf.Clamp01(Mathf.Min(t * segLen, (1f - t) * segLen) / (halfWidth * 2f)) : fall;

                    float strength = mask.strength * maxHillHeight * fall * endFade;
                    metres += sign * strength;
                }
            }
        }

        private float ValueNoise(float px, float pz)
        {
            int xi = Mathf.FloorToInt(px);
            int zi = Mathf.FloorToInt(pz);
            float xf = px - xi;
            float zf = pz - zi;
            float u = xf * xf * (3f - 2f * xf);
            float v = zf * zf * (3f - 2f * zf);

            float ab = Mathf.Lerp(Hash01(xi, zi), Hash01(xi + 1, zi), u);
            float cd = Mathf.Lerp(Hash01(xi, zi + 1), Hash01(xi + 1, zi + 1), u);
            return Mathf.Lerp(ab, cd, v) * 2f - 1f; // -1..1
        }

        private float Hash01(int x, int z)
        {
            unchecked
            {
                uint h = (uint)((x * 73856093) ^ (z * 19349663) ^ noiseSeed);
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (h & 0xffffff) / (float)0x1000000; // 0..1
            }
        }
    }
}
