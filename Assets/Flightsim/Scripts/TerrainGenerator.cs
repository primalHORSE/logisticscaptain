using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Builds a procedural heightfield terrain at runtime: rolling hills carved by
    /// layered value-noise, with two flat landing plates flattened in for the
    /// origin (A) and destination (B) helipads. Also stamps a matching Tree Layer
    /// and assigns the terrain GameObject to the "Ground" layer so the physics
    /// craft's ground rays and collision checks resolve against it.
    ///
    /// The terrain is purely analytic + a Unity Terrain used only for height
    /// sampling and ground collision; there is no tree/mesh scattering to keep
    /// the scene light and the crash-detection deterministic.
    /// </summary>
    [DefaultExecutionOrder(-100)] // run before FlightState/physics subsystems
    public class TerrainGenerator : MonoBehaviour
    {
        [Header("Terrain size / resolution")]
        [Tooltip("Terrain size in metres (square).")]
        public float terrainSize = 8000f;
        [Range(64, 2048)] public int heightResolution = 1025;
        [Tooltip("Grid resolution of the physics MeshCollider baked for collisions.")]
        [Range(65, 2048)] public int physicsMeshResolution = 513;
        [Tooltip("Peak terrain relief in metres before flattening.")]
        public float maxHillHeight = 240f;

        [Header("Landing plates")]
        public Vector2 originPlate = new Vector2(0f, 0f);      // A
        public Vector2 destPlate = new Vector2(3500f, -3200f); // B
        public float plateRadius = 60f;
        public float plateBlendRadius = 130f;
        public float plateHeight = 40f; // absolute elevation the pads sit near

        [Header("Noise")]
        public int noiseSeed = 20260615;
        [Range(1, 8)] public int octaves = 5;
        public float baseFrequency = 0.00035f;
        public float persistence = 0.5f;
        [Tooltip("Raise for ridged, mountainous terrain.")]
        public float ridgeBias = 0.15f;

        private Terrain terrain;
        private float[,] rawMetreHeights;

        public static Vector2 OriginPad => Instance != null ? Instance.originPlate : Vector2.zero;
        public static Vector2 DestPad => Instance != null ? Instance.destPlate : Vector2.zero;
        public static TerrainGenerator Instance { get; private set; }

        public void Awake()
        {
            Instance = this;
            BuildTerrain();
        }

        [ContextMenu("Rebuild Terrain")]
        public void BuildTerrain()
        {
            // Wipe any previous generated terrain under this root.
            if (terrain != null)
            {
                TerrainData oldData = terrain.terrainData;
                Destroy(terrain.gameObject);
                if (oldData != null) Destroy(oldData);
            }

            TerrainData data = new TerrainData
            {
                heightmapResolution = heightResolution,
                size = new Vector3(terrainSize, maxHillHeight + 20f, terrainSize)
            };

            int res = heightResolution;
            float[,] heights = new float[res, res];
            Random.InitState(noiseSeed);

            // Precompute octave frequencies/amplitudes.
            float[] freq = new float[octaves];
            float[] amp = new float[octaves];
            float f = baseFrequency, a = 1f, aSum = 0f;
            for (int o = 0; o < octaves; o++)
            {
                freq[o] = f; amp[o] = a; aSum += a;
                f *= 2.03f; a *= persistence;
            }

            Vector2Int[] offsets = new Vector2Int[octaves];
            for (int o = 0; o < octaves; o++)
                offsets[o] = new Vector2Int(Random.Range(-4096, 4096), Random.Range(-4096, 4096));

            float cell = terrainSize / (res - 1);
            float halfSize = terrainSize * 0.5f;

            for (int y = 0; y < res; y++)
            {
                float wz = -halfSize + y * cell;
                for (int x = 0; x < res; x++)
                {
                    float wx = -halfSize + x * cell;
                    float n = FractalNoise(wx, wz, freq, amp, offsets);
                    // Ridge component for mountain silhouettes.
                    float ridge = 1f - Mathf.Abs(FractalNoise(wx + 913f, wz - 517f, freq, amp, offsets));
                    float h = (n * (1f - ridgeBias) + ridge * ridgeBias);
                    h = Mathf.InverseLerp(-0.6f, 0.9f, h); // normalize to 0..1-ish
                    heights[x, y] = h * maxHillHeight;
                }
            }

            FlattenPlates(heights, cell, halfSize);

            // Snapshot in metres for the physics collider (SetHeights normalizes in place).
            rawMetreHeights = (float[,])heights.Clone();

            // SetHeights expects normalized 0..1 values; ours are in metres.
            float sizeY = data.size.y;
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                    heights[x, y] = Mathf.Clamp01(heights[x, y] / sizeY);

            data.SetHeights(0, 0, heights);

            GameObject go = new GameObject("GeneratedTerrain");
            terrain = go.AddComponent<Terrain>();
            terrain.terrainData = data;
            go.transform.position = Vector3.zero;

            // Physics: a runtime TerrainCollider is unreliable — Unity bakes its
            // own internal physics heightmap that stays stale across rebuilds
            // (ray at map centre kept hitting 113.32 m instead of the 40 m pad).
            // Bake an explicit physics MeshCollider from the metre heights instead;
            // it is generated fresh on every BuildTerrain, so geometry always matches.
            var meshFilter = go.GetComponent<MeshFilter>();
            if (meshFilter == null) meshFilter = go.AddComponent<MeshFilter>();
            var phys = BuildPhysicsMesh();
            meshFilter.sharedMesh = phys;
            var tc = go.GetComponent<MeshCollider>();
            if (tc == null) tc = go.AddComponent<MeshCollider>();
            tc.sharedMesh = phys;
            tc.convex = false;

            // Visuals: give the heightfield a grass/rock/snow splat so it
            // doesn't render as a featureless grey sheet.
            ApplySurfaceAppearance(data);

            // Assign Ground layer so flight-model raycasts hit it.
            int groundLayer = LayerMask.NameToLayer("Ground");
            if (groundLayer >= 0) go.layer = groundLayer;

            // Bind to the sampler so physics/hud read from this exact heightfield.
            var sampler = TerrainSampler.Instance != null ? TerrainSampler.Instance : go.AddComponent<TerrainSampler>();
            if (sampler != null) sampler.BindHeightfield(terrain);

            Debug.Log($"[TerrainGenerator] Built {terrainSize}m terrain at {heightResolution}x{heightResolution}, pads A={originPlate} B={destPlate}.");
        }

        /// <summary>
        /// Builds a procedural splat map and terrain layers (grass / rock / snow)
        /// with simple detail noise, so the terrain reads as ground instead of
        /// flat grey. Runs at terrain-build time only.
        /// </summary>
        /// <summary>
        /// Triangulated ground-height mesh (physicsMeshResolution grid) used as the
        /// collision geometry. Built from the freshly computed metre heights, so it
        /// never goes stale the way a runtime TerrainCollider's baked heightmap does.
        /// </summary>
        private Mesh BuildPhysicsMesh()
        {
            var src = rawMetreHeights;
            int n = src.GetLength(0);
            // Field initializers don't run for new serialized fields on existing
            // scene components, so 0 can show up here — treat it as the default.
            int g = physicsMeshResolution < 65 ? 513 : physicsMeshResolution;
            g = Mathf.Min(g, n);

            float size = terrainSize;
            float half = size * 0.5f;
            float cell = size / (n - 1);
            float cellG = cell * (n - 1) / (g - 1);

            var verts = new Vector3[g * g];
            var tris = new int[(g - 1) * (g - 1) * 6];
            int idx = 0;
            var h = new float[g, g];
            for (int z = 0; z < g; z++)
            {
                int fz = Mathf.RoundToInt((n - 1) * (float)z / (g - 1));
                for (int x = 0; x < g; x++)
                {
                    int fx = Mathf.RoundToInt((n - 1) * (float)x / (g - 1));
                    h[x, z] = src[fx, fz];
                    verts[z * g + x] = new Vector3(-half + x * cellG, src[fx, fz], -half + z * cellG);
                }
            }
            for (int z = 0; z < g - 1; z++)
            {
                for (int x = 0; x < g - 1; x++)
                {
                    int i0 = z * g + x, i1 = z * g + x + 1, i2 = (z + 1) * g + x, i3 = (z + 1) * g + x + 1;
                    tris[idx++] = i0; tris[idx++] = i2; tris[idx++] = i1;
                    tris[idx++] = i1; tris[idx++] = i2; tris[idx++] = i3;
                }
            }
            var mesh = new Mesh { name = "TerrainPhysics" };
            mesh.SetVertices(verts);
            // Unity 6000.3 silently clamps script-built index buffers to ushort
            // range (any index > 65535 wraps/truncates, corrupting the mesh).
            // Request a UInt32 index buffer BEFORE setting triangles.
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            return mesh;
        }

        private void ApplySurfaceAppearance(TerrainData data)
        {
            var grass = MakeTerrainLayer("ProcGrass", new Color(0.24f, 0.36f, 0.16f), new Color(0.31f, 0.45f, 0.20f), seed: 1);
            var rock = MakeTerrainLayer("ProcRock", new Color(0.36f, 0.33f, 0.30f), new Color(0.46f, 0.43f, 0.40f), seed: 2);
            var snow = MakeTerrainLayer("ProcSnow", new Color(0.82f, 0.84f, 0.88f), new Color(0.92f, 0.93f, 0.96f), seed: 3);
            data.treePrototypes = new TreePrototype[0];

            var layers = new[] { grass, rock, snow };
            data.terrainLayers = layers;

            // Splat control: grass low, rock on mids, snow on peaks (with noise-broken borders).
            int texRes = 512;
            float[,] hmap = data.GetHeights(0, 0, data.heightmapResolution, data.heightmapResolution);
            var px = new Color[texRes * texRes];
            for (int y = 0; y < texRes; y++)
            {
                for (int x = 0; x < texRes; x++)
                {
                    int sx = x * data.heightmapResolution / texRes;
                    int sy = y * data.heightmapResolution / texRes;
                    float h = hmap[sx, sy];
                    float n = Noise01(x * 0.13f, y * 0.13f, 7);
                    float snowLine = 0.62f + (n - 0.5f) * 0.08f;
                    float rockLine = 0.30f + (n - 0.5f) * 0.10f;
                    // channels: r=grass g=rock b=snow, a=unused(weight)
                    float snowW = Mathf.Clamp01((h - snowLine) / 0.06f);
                    float rockW = Mathf.Clamp01((h - rockLine) / 0.06f) * (1f - snowW);
                    float grassW = Mathf.Clamp01(1f - rockW - snowW);
                    float tot = Mathf.Max(grassW + rockW + snowW, 0.0001f);
                    px[y * texRes + x] = new Color(grassW / tot, rockW / tot, snowW / tot, 1f);
                }
            }
            float[,,] alpha = new float[texRes, texRes, layers.Length];
            for (int y = 0; y < texRes; y++)
                for (int x = 0; x < texRes; x++)
                {
                    Color c = px[y * texRes + x];
                    alpha[y, x, 0] = c.r; // grass
                    alpha[y, x, 1] = c.g; // rock
                    alpha[y, x, 2] = c.b; // snow
                }
            data.SetAlphamaps(0, 0, alpha);
        }

        private TerrainLayer MakeTerrainLayer(string name, Color baseC, Color detailC, int seed)
        {
            var tex = MakeNoiseTexture(name + "_base", baseC, detailC, seed, 256, 24f);
            var layer = new TerrainLayer();
            layer.diffuseTexture = tex;
            layer.tileSize = new Vector2(20f, 20f);
            return layer;
        }

        private Texture2D MakeNoiseTexture(string name, Color a, Color b, int seed, int size, float scale)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 4;
            var px = new Color[size * size];
            var rnd = new System.Random(seed);
            // coarse random grid, bilinear upsampled + jitter for cheap variation
            int g = 16;
            float[,] grid = new float[g + 1, g + 1];
            for (int i = 0; i <= g; i++)
                for (int j = 0; j <= g; j++)
                    grid[i, j] = (float)rnd.NextDouble();
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float fx = (float)x / size * g;
                    float fy = (float)y / size * g;
                    int ix = Mathf.Min(Mathf.FloorToInt(fx), g - 1);
                    int iy = Mathf.Min(Mathf.FloorToInt(fy), g - 1);
                    float tx = fx - ix, ty = fy - iy;
                    float v = Mathf.Lerp(Mathf.Lerp(grid[ix, iy], grid[ix + 1, iy], tx),
                                         Mathf.Lerp(grid[ix, iy + 1], grid[ix + 1, iy + 1], tx), ty);
                    float j = (float)rnd.NextDouble() * 0.15f;
                    v = Mathf.Clamp01(v * (1f - j * 0.5f) + j);
                    px[y * size + x] = Color.Lerp(a, b, v);
                }
            }
            tex.SetPixels(px);
            tex.Apply(true);
            tex.name = name;
            tex.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
            return tex;
        }

        private float Noise01(float x, float y, int seed)
        {
            float n = Mathf.PerlinNoise(x * 0.05f + seed * 13.7f, y * 0.05f + seed * 7.3f);
            return n;
        }

        /// <summary>Flatten circular landing areas and blend the rims.</summary>
        private void FlattenPlates(float[,] heights, float cell, float halfSize)
        {
            FlattenDisc(heights, cell, halfSize, originPlate, plateHeight);
            FlattenDisc(heights, cell, halfSize, destPlate, plateHeight);
        }

        private void FlattenDisc(float[,] heights, float cell, float halfSize, Vector2 centerWorld, float targetH)
        {
            int res = heightResolution;
            int cx = Mathf.RoundToInt((centerWorld.x + halfSize) / cell);
            int cy = Mathf.RoundToInt((centerWorld.y + halfSize) / cell);
            int rIn = Mathf.CeilToInt(plateRadius / cell);
            int rBlend = Mathf.CeilToInt(plateBlendRadius / cell);

            for (int y = cy - rBlend; y <= cy + rBlend; y++)
            {
                if (y < 0 || y >= res) continue;
                for (int x = cx - rBlend; x <= cx + rBlend; x++)
                {
                    if (x < 0 || x >= res) continue;
                    float dx = (x - cx) * cell;
                    float dz = (y - cy) * cell;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist > plateBlendRadius) continue;

                    float t;
                    if (dist <= plateRadius) t = 0f;               // fully flat
                    else t = Mathf.SmoothStep(0f, 1f, (dist - plateRadius) / (plateBlendRadius - plateRadius));
                    heights[x, y] = Mathf.Lerp(targetH, heights[x, y], t);
                }
            }
        }

        private float FractalNoise(float wx, float wz, float[] freq, float[] amp, Vector2Int[] off)
        {
            float sum = 0f;
            for (int o = 0; o < freq.Length; o++)
            {
                Vector2 p = new Vector2(wx * freq[o], wz * freq[o]) + off[o];
                sum += ValueNoise(p) * amp[o];
            }
            // Normalize roughly to -1..1
            return sum * 0.7f;
        }

        private float ValueNoise(Vector2 p)
        {
            int xi = Mathf.FloorToInt(p.x);
            int zi = Mathf.FloorToInt(p.y);
            float xf = p.x - xi;
            float zf = p.y - zi;
            float u = xf * xf * (3f - 2f * xf);
            float v = zf * zf * (3f - 2f * zf);

            float a = Hash01(xi, zi);
            float b = Hash01(xi + 1, zi);
            float c = Hash01(xi, zi + 1);
            float d = Hash01(xi + 1, zi + 1);

            float ab = Mathf.Lerp(a, b, u);
            float cd = Mathf.Lerp(c, d, u);
            float n = Mathf.Lerp(ab, cd, v);
            return n * 2f - 1f; // -1..1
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