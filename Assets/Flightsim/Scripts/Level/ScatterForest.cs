using System.Collections.Generic;
using System.Threading.Tasks;
using LogisticCaptain.Landscape;
using UnityEngine;
using static LogisticCaptain.Landscape.LandscapeNoise;

namespace LogisticCaptain
{
    /// <summary>
    /// Plants the country: ponderosa parkland, spruce and lodgepole on the shaded slopes,
    /// aspen groves on damp ground, dead standing pines and fallen logs, and granite
    /// boulders around every outcrop and along the lake shores. Placement is a pure
    /// function of the level, so the same file always grows the same forest.
    ///
    /// Everything stays clear of the pads, the gate rings, the obstacles and, on gate
    /// levels, the line between gates. Rocks big enough to matter are always solid; with
    /// solidTrees every trunk is too.
    /// </summary>
    public class ScatterForest : MonoBehaviour
    {
        [Tooltip("Metres between candidate tree spots on small maps. Larger maps space out to hold the tree budget.")]
        public float treeSpacing = 6.4f;
        [Tooltip("Upper bound on candidate spots; lower it on slower machines.")]
        public int treeBudget = 760000;

        // Order of kinds in the tree field.
        private const int PonderosaA = 0, PonderosaB = 1, SpruceA = 2, SpruceB = 3, AspenGold = 4, AspenGreen = 5, Snag = 6, Log = 7, SageBush = 8, RustBush = 9, TreeKinds = 10;
        private const float SolidRock = 1.3f; // half height in metres above which a boulder stops a helicopter

        private struct Placed { public int kind; public Matrix4x4 matrix; public Vector3 foot; public float radius, height; }
        private struct Stone { public int form; public Vector3 pos, size; public Quaternion rot; }

        private GameObject root;
        private readonly List<Object> owned = new List<Object>();

        private TerrainSampler ground;
        private LandscapeShape shape;
        private SurfaceMap surface;
        private Vector2 padA, padB;
        private float padClear, playEdge;
        private IReadOnlyList<GateDef> gates;
        private IReadOnlyList<ObstacleDef> obstacles;
        private readonly List<Vector2> route = new List<Vector2>();

        public int TreeCount { get; private set; }
        public int RockCount { get; private set; }
        public InstancedField Trees { get; private set; }
        public InstancedField Rocks { get; private set; }
        public GroundCover Cover { get; private set; }

        public void Build(LevelDefinition level, TerrainSampler sampler, TerrainGenerator generator)
        {
            DestroySelf();
            ground = sampler;
            shape = generator.Shape;
            surface = generator.Surface;
            padA = level.start.ToVector2();
            padB = level.finish.ToVector2();
            padClear = level.terrain.plateRadius + 12f;
            gates = level.gates;
            obstacles = level.obstacles;
            route.Clear();
            route.AddRange(level.LowRoute());

            root = new GameObject("Forest");
            root.transform.SetParent(transform, false);

            int seed = level.terrain.noiseSeed;
            playEdge = level.terrain.size * 0.5f;
            float playHalf = playEdge + 40f;
            PlantTrees(seed, generator.Extent - 12f, playHalf, level.terrain.solidTrees);
            PlaceRocks(seed, generator.Extent - 30f, playHalf);

            var cover = new GameObject("Ground Cover");
            cover.transform.SetParent(root.transform, false);
            Cover = cover.AddComponent<GroundCover>();
            Cover.Build(sampler, surface, shape.WaterLevel, new[] { padA, padB }, 15.5f);

            Debug.Log($"[ScatterForest] {TreeCount} trees, {RockCount} boulders.");
        }

        private void OnDestroy() => DestroySelf();

        public void DestroySelf()
        {
            if (root != null) Destroy(root);
            root = null;
            foreach (Object o in owned) if (o != null) Destroy(o);
            owned.Clear();
        }

        private T Own<T>(T o) where T : Object
        {
            if (o != null) owned.Add(o);
            return o;
        }

        // ============================= TREES =============================

        private void PlantTrees(int seed, float half, float playHalf, bool solid)
        {
            float spacing = Mathf.Max(treeSpacing, 2f * half / Mathf.Sqrt(treeBudget));
            int n = Mathf.FloorToInt(2f * half / spacing);
            var rows = new List<Placed>[n];
            Parallel.For(0, n, zi =>
            {
                var row = new List<Placed>();
                for (int xi = 0; xi < n; xi++)
                    if (TryPlant(xi, zi, seed, -half, spacing, out Placed p)) row.Add(p);
                rows[zi] = row;
            });

            var warm = Own(LandscapeMaterials.Vegetation(new Color(1.0f, 1.0f, 0.92f)));
            var cool = Own(LandscapeMaterials.Vegetation(new Color(0.80f, 0.90f, 0.86f)));
            var gold = Own(LandscapeMaterials.Vegetation(new Color(1.0f, 1.0f, 1.0f)));
            var green = Own(LandscapeMaterials.Vegetation(new Color(0.66f, 0.86f, 0.62f)));
            var kinds = new List<InstancedField.Kind>(TreeKinds)
            {
                Tree("Ponderosa A", FoliageMeshes.Ponderosa(0), warm), Tree("Ponderosa B", FoliageMeshes.Ponderosa(1), warm),
                Tree("Spruce", FoliageMeshes.Spruce(0), cool), Tree("Lodgepole", FoliageMeshes.Spruce(1), cool),
                Tree("Aspen gold", FoliageMeshes.Aspen(0), gold), Tree("Aspen turning", FoliageMeshes.Aspen(1), green),
                Tree("Snag", FoliageMeshes.Snag(), warm), Tree("Log", FoliageMeshes.Log(), warm),
                Tree("Sage bush", new[] { FoliageMeshes.Tuft(FoliageMeshes.Cell.Sage, 4, 1.9f, 1.0f, 0.12f) }, Own(LandscapeMaterials.Vegetation(new Color(0.78f, 0.80f, 0.70f), 0.38f))),
                Tree("Willow and currant", new[] { FoliageMeshes.Tuft(FoliageMeshes.Cell.Sage, 4, 2.1f, 1.5f, 0.15f) }, Own(LandscapeMaterials.Vegetation(new Color(0.78f, 0.52f, 0.30f), 0.38f))),
            };
            kinds[SageBush].far = kinds[RustBush].far = 1100f;
            kinds[SageBush].shadowDistance = kinds[RustBush].shadowDistance = 160f;
            kinds[Snag].far = 1800f;
            kinds[Log].far = 420f;

            TreeCount = 0;
            foreach (List<Placed> row in rows)
                foreach (Placed p in row)
                {
                    kinds[p.kind].items.Add(p.matrix);
                    if (p.kind < SageBush) TreeCount++;
                    if (solid && p.kind < Log && Mathf.Abs(p.foot.x) < playHalf && Mathf.Abs(p.foot.z) < playHalf)
                        ObstacleWorld.AddTrunk(p.foot.x, p.foot.z, p.radius, p.foot.y - 50f, p.foot.y + p.height * 0.92f);
                }

            var go = new GameObject("Trees");
            go.transform.SetParent(root.transform, false);
            Trees = go.AddComponent<InstancedField>();
            Trees.Build(kinds, Mathf.Max(96f, half / 26f));
        }

        private InstancedField.Kind Tree(string label, Mesh[] lods, Material material)
        {
            foreach (Mesh m in lods) Own(m);
            return new InstancedField.Kind { name = label, lods = lods, material = material, near = 130f, mid = 520f, shadowDistance = 600f };
        }

        private bool TryPlant(int xi, int zi, int seed, float origin, float spacing, out Placed p)
        {
            p = default;
            float R(int k) => Hash01(xi * 16 + k, zi, seed + 601);
            float x = origin + (xi + R(0)) * spacing, z = origin + (zi + R(1)) * spacing;

            float cover = surface.Sample(surface.Cover, x, z);
            // A lone tree here and there in the open parks.
            float chance = Mathf.Max(cover * 0.92f, 0.012f);
            // Beyond the playable edge the woods are only ever seen from afar: fewer, fuller trees.
            float beyond = Smooth(150f, 500f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) - playEdge);
            chance *= 1f - 0.5f * beyond;
            float pick = R(2);
            bool shrub = pick > chance;
            if (shrub)
            {
                // Sagebrush and currant dot the parks in loose drifts.
                if (beyond > 0f) return false;
                float drift = Smooth(-0.1f, 0.5f, Fbm(x * 0.016f, z * 0.016f, 2, seed + 631));
                if (R(14) > 0.05f + 0.34f * drift * (1f - cover)) return false;
            }

            float h = ground.SampleHeight(x, z);
            if (h < shape.WaterLevel + 0.5f) return false;
            Vector3 normal = ground.SampleNormal(x, z, 3f);
            if (normal.y < 0.58f) return false;
            if (surface.Sample(surface.Rock, x, z) > 0.62f && R(3) > 0.16f) return false;

            if (TooClose(padA, x, z, padClear) || TooClose(padB, x, z, padClear)) return false;
            if (NearGameplay(x, z, 14f)) return false;
            if (route.Count > 0 && RouteDistance(x, z) < 24f) return false;

            float wet = shape.Moisture(x, z, h);
            if (shrub)
            {
                p.kind = R(4) < 0.16f + wet * 0.6f ? RustBush : SageBush;
                float s = Mathf.Lerp(0.55f, 1.35f, R(5) * R(6) + 0.2f);
                p.foot = new Vector3(x, h, z);
                p.matrix = Matrix4x4.TRS(new Vector3(x, h - 0.08f, z), Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, R(11) * 360f, 0f), new Vector3(s, s * Mathf.Lerp(0.8f, 1.15f, R(10)), s));
                return true;
            }
            float north = Mathf.Clamp(normal.z * 2.2f, -1f, 1f); // a north-facing slope leans its normal toward +z
            float stand = Fbm(x * 0.006f, z * 0.006f, 2, seed + 611);
            float climb = Mathf.Clamp01((h - shape.ValleyFloor) / 260f);

            float aspen = shape.AspenGrove(x, z) * Smooth(0.05f, 0.45f, wet + 0.22f) * (1f - climb);
            float spruce = Smooth(0.30f, 0.85f, 0.34f + north * 0.36f + stand * 0.55f + wet * 0.30f + climb * 0.45f);
            float which = R(4), size = R(5) * 0.55f + R(6) * 0.45f;
            float edge = 1f - Smooth(0.2f, 0.7f, cover); // stands feather out into young trees

            float nominal, scale;
            if (R(7) < 0.035f)
            {
                bool down = R(8) < 0.4f;
                p.kind = down ? Log : Snag;
                nominal = down ? 1f : 15f;
                scale = Mathf.Lerp(0.55f, 1.15f, size);
            }
            else if (which < aspen * 0.92f)
            {
                p.kind = R(8) < 0.72f ? AspenGold : AspenGreen;
                nominal = 12f;
                scale = Mathf.Lerp(0.55f, 1.20f, size);
            }
            else if (which < aspen * 0.92f + (1f - aspen) * spruce)
            {
                p.kind = stand > 0.1f ? SpruceB : SpruceA;
                nominal = 18f;
                scale = Mathf.Lerp(0.42f, 1.12f, size);
            }
            else
            {
                p.kind = R(8) < 0.5f ? PonderosaA : PonderosaB;
                nominal = 17f;
                scale = Mathf.Lerp(0.50f, 1.15f, size);
            }
            if (R(9) < 0.10f + edge * 0.30f && p.kind != Log) scale *= 0.42f;
            if (surface.Sample(surface.Rock, x, z) > 0.4f) scale *= 0.62f; // stunted in the cracks

            scale *= 1f + 0.22f * beyond;
            scale *= Mathf.Lerp(1f, 1.22f, (spacing - treeSpacing) / 5f); // wider spacing, fuller trees
            float stout = scale * (1f + 0.15f * beyond) * Mathf.Lerp(0.90f, 1.15f, R(10));
            float yaw = R(11) * 360f;
            Quaternion rot = p.kind == Log
                ? Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, yaw, 0f)
                : Quaternion.Euler((R(12) - 0.5f) * 5f, yaw, (R(13) - 0.5f) * 5f);
            p.foot = new Vector3(x, h, z);
            p.matrix = Matrix4x4.TRS(p.foot, rot, new Vector3(stout, scale, stout));
            p.height = nominal * scale;
            p.radius = Mathf.Max(0.45f, stout * (p.kind == Snag ? 0.5f : 1.1f)); // trunk and stout lower boughs, not the needle tips
            return true;
        }

        // ============================= ROCKS =============================

        private void PlaceRocks(int seed, float half, float playHalf)
        {
            var stones = new List<Stone>();
            foreach (LandscapeShape.Dome d in shape.DomesWithin(half)) DressDome(d, stones);
            ScatterBoulders(seed, half, stones);
            LineShores(seed, stones);

            // Three weatherings of the same stone, so a pile never reads as one casting.
            var granite = new[]
            {
                Own(LandscapeMaterials.Rock(new Color(1.0f, 0.95f, 0.86f))),
                Own(LandscapeMaterials.Rock(new Color(0.80f, 0.77f, 0.72f))),
                Own(LandscapeMaterials.Rock(new Color(1.0f, 0.88f, 0.74f))),
            };
            var forms = new[]
            {
                RockMeshes.Form.Corestone, RockMeshes.Form.Corestone, RockMeshes.Form.Block, RockMeshes.Form.Block,
                RockMeshes.Form.Slab, RockMeshes.Form.Pillar, RockMeshes.Form.Egg, RockMeshes.Form.Egg,
            };
            var kinds = new List<InstancedField.Kind>();
            for (int i = 0; i < forms.Length; i++)
            {
                Mesh[] lods = RockMeshes.Build(forms[i], 900 + i * 13);
                foreach (Mesh m in lods) Own(m);
                kinds.Add(new InstancedField.Kind { name = forms[i].ToString(), lods = lods, material = granite[(i * 2 + i / 3) % 3], near = 120f, mid = 700f, shadowDistance = 600f });
            }

            foreach (Stone s in stones)
            {
                kinds[s.form].items.Add(Matrix4x4.TRS(s.pos, s.rot, s.size));
                if (s.size.y * 0.5f > SolidRock && Mathf.Abs(s.pos.x) < playHalf && Mathf.Abs(s.pos.z) < playHalf)
                    ObstacleWorld.AddRock(s.pos, s.size * 0.47f, s.rot);
            }
            RockCount = stones.Count;

            var go = new GameObject("Rocks");
            go.transform.SetParent(root.transform, false);
            Rocks = go.AddComponent<InstancedField>();
            Rocks.Build(kinds, Mathf.Max(96f, half / 26f));
        }

        private bool RockAllowed(float x, float z, float reach)
        {
            if (TooClose(padA, x, z, padClear + reach) || TooClose(padB, x, z, padClear + reach)) return false;
            if (NearGameplay(x, z, 10f + reach)) return false;
            return route.Count == 0 || RouteDistance(x, z) > 20f + reach;
        }

        /// <summary>
        /// Breaks a dome's silhouette: jointed blocks and pillars banked against its walls,
        /// balanced corestones on top, and a skirt of fallen boulders.
        /// </summary>
        private void DressDome(LandscapeShape.Dome d, List<Stone> into)
        {
            float R(int i, int k) => Hash01(i * 12 + k, d.id, 4001);
            float yawDeg = -Mathf.Atan2(d.sin, d.cos) * Mathf.Rad2Deg;
            float ring = Mathf.PI * (d.a + d.b);
            int walls = Mathf.RoundToInt(ring / 6.5f), tops = Mathf.RoundToInt(d.a * d.b / 210f) + 3, fallen = Mathf.RoundToInt(ring / 5f);

            for (int i = 0; i < walls + tops + fallen; i++)
            {
                float a = R(i, 0) * Mathf.PI * 2f, q, scale, sink, tall = 1f;
                int form;
                bool aligned;
                float big = R(i, 2) * R(i, 2);
                if (i < walls)
                {
                    q = Mathf.Lerp(0.66f, 1.0f, R(i, 1));
                    scale = Mathf.Lerp(0.14f, 0.42f, big) * d.height + 3f;
                    form = R(i, 3) < 0.30f ? 5 : (R(i, 3) < 0.88f ? 2 + (i & 1) : i & 1);
                    tall = form == 5 ? 1.35f : 1.0f;
                    sink = 0.30f; aligned = true;
                }
                else if (i < walls + tops)
                {
                    q = Mathf.Sqrt(R(i, 1)) * 0.74f;
                    scale = Mathf.Lerp(0.08f, 0.30f, big) * d.height + 2f;
                    float f = R(i, 3);
                    form = f < 0.22f ? i & 1 : (f < 0.50f ? 4 : (f < 0.56f ? 6 + (i & 1) : 2 + (i & 1)));
                    sink = 0.20f; aligned = R(i, 4) < 0.75f;
                }
                else
                {
                    q = Mathf.Lerp(1.0f, 1.55f, R(i, 1) * R(i, 4));
                    scale = Mathf.Lerp(1.2f, 6.5f, R(i, 2) * R(i, 2));
                    form = R(i, 3) < 0.5f ? i & 1 : 2 + (i % 2) + (R(i, 5) < 0.4f ? 4 : 0);
                    sink = 0.25f; aligned = false;
                }
                float u = Mathf.Cos(a) * d.a * q, v = Mathf.Sin(a) * d.b * q;
                float x = d.x + u * d.cos - v * d.sin, z = d.z + u * d.sin + v * d.cos;
                if (!RockAllowed(x, z, scale * 0.7f)) continue;

                var size = new Vector3(scale * Mathf.Lerp(0.85f, 1.35f, R(i, 6)), scale * tall * Mathf.Lerp(0.85f, 1.25f, R(i, 7)), scale * Mathf.Lerp(0.8f, 1.2f, R(i, 8)));
                float h = ground.SampleBed(x, z);
                // On a wall, sit on the downhill side so the stone reads as part of the face.
                float tilt = aligned ? 7f : 26f;
                Quaternion rot = Quaternion.Euler((R(i, 9) - 0.5f) * tilt, aligned ? yawDeg + (R(i, 10) - 0.5f) * 16f : R(i, 10) * 360f, (R(i, 11) - 0.5f) * tilt);
                into.Add(new Stone { form = form, pos = new Vector3(x, h + size.y * (0.5f - sink) * HalfHeight(form), z), size = size, rot = rot });
            }
        }

        /// <summary>Height of a form relative to its unit box, so slabs and eggs rest on the ground rather than above it.</summary>
        private static float HalfHeight(int form) => form == 4 ? 0.45f : (form >= 6 ? 0.75f : 0.95f);

        /// <summary>Half-buried boulders through the parks and woods, thickest near bedrock.</summary>
        private void ScatterBoulders(int seed, float half, List<Stone> into)
        {
            float spacing = Mathf.Max(13f, 2f * half / 420f);
            int n = Mathf.FloorToInt(2f * half / spacing);
            for (int zi = 0; zi < n; zi++)
                for (int xi = 0; xi < n; xi++)
                {
                    float R(int k) => Hash01(xi * 16 + k, zi, seed + 701);
                    float x = -half + (xi + R(0)) * spacing, z = -half + (zi + R(1)) * spacing;
                    float field = Smooth(0.1f, 0.7f, Fbm(x * 0.008f, z * 0.008f, 2, seed + 703));
                    float rock = surface.Sample(surface.Rock, x, z);
                    if (R(2) > 0.045f + field * 0.20f + Smooth(0.1f, 0.6f, rock) * 0.35f) continue;
                    float h = ground.SampleBed(x, z);
                    float s = Mathf.Lerp(0.7f, 4.6f, R(3) * R(3) * R(4)) * (1f + field * 0.5f);
                    if (!RockAllowed(x, z, s * 0.6f)) continue;
                    int form = R(5) < 0.5f ? 6 + (xi & 1) : (R(5) < 0.8f ? xi & 1 : 4);
                    var size = new Vector3(s * Mathf.Lerp(0.9f, 1.5f, R(6)), s * Mathf.Lerp(0.8f, 1.1f, R(7)), s);
                    Vector3 normal = ground.SampleNormal(x, z, 2f);
                    Quaternion rot = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler((R(8) - 0.5f) * 18f, R(9) * 360f, (R(10) - 0.5f) * 18f);
                    into.Add(new Stone { form = form, pos = new Vector3(x, h + size.y * 0.12f, z), size = size, rot = rot });
                }
        }

        /// <summary>Rounded granite at the water's edge: knots of big stones on the points, with small ones strung between.</summary>
        private void LineShores(int seed, List<Stone> into)
        {
            for (int li = 0; li < shape.Lakes.Count; li++)
            {
                LandscapeShape.Lake l = shape.Lakes[li];
                float R(int i, int k) => Hash01(i * 12 + k, li, seed + 801);
                int knots = Mathf.Clamp(Mathf.RoundToInt(l.radius / 13f), 5, 40);
                for (int k = 0; k < knots; k++)
                {
                    float a = (k + R(k, 0) * 0.8f) / knots * Mathf.PI * 2f;
                    if (!FindShore(l, a, out float sx, out float sz)) continue;
                    bool grand = R(k, 1) < 0.42f;
                    int count = grand ? 6 + (int)(R(k, 2) * 8f) : 3 + (int)(R(k, 2) * 4f);
                    float spread = grand ? 11f : 8f;
                    for (int i = 0; i < count; i++)
                    {
                        int id = 1000 + k * 40 + i;
                        float ang = R(id, 0) * Mathf.PI * 2f, dist = spread * Mathf.Sqrt(R(id, 1));
                        float x = sx + Mathf.Cos(ang) * dist, z = sz + Mathf.Sin(ang) * dist;
                        float s = grand ? (i == 0 ? Mathf.Lerp(7f, 12f, R(id, 2)) : Mathf.Lerp(1.8f, 6.5f, R(id, 2) * R(id, 3))) : Mathf.Lerp(0.8f, 3.2f, R(id, 2));
                        if (!RockAllowed(x, z, s * 0.6f)) continue;
                        int form = R(id, 4) < 0.62f ? 6 + (i & 1) : (R(id, 4) < 0.85f ? i & 1 : 4);
                        var size = new Vector3(s * Mathf.Lerp(1f, 1.5f, R(id, 5)), s * Mathf.Lerp(0.75f, 1.05f, R(id, 6)), s * Mathf.Lerp(0.9f, 1.2f, R(id, 7)));
                        float foot = Mathf.Max(ground.SampleBed(x, z), shape.WaterLevel - s * 0.12f);
                        Quaternion rot = Quaternion.Euler((R(id, 8) - 0.5f) * 14f, R(id, 9) * 360f, (R(id, 10) - 0.5f) * 14f);
                        into.Add(new Stone { form = form, pos = new Vector3(x, foot + size.y * 0.22f, z), size = size, rot = rot });
                    }
                }
            }
        }

        /// <summary>Walks outward from the lake centre along a bearing to the waterline.</summary>
        private bool FindShore(LandscapeShape.Lake l, float angle, out float x, out float z)
        {
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            x = l.x; z = l.z;
            float limit = l.radius * 1.7f * Mathf.Max(l.stretch, 1f / l.stretch);
            bool wasWet = false;
            for (float r = 0f; r < limit; r += 2f)
            {
                x = l.x + c * r; z = l.z + s * r;
                bool wet = ground.IsWater(x, z);
                if (wasWet && !wet && shape.ShoreDistance(x, z) > -6f) return true;
                wasWet = wet;
            }
            return false;
        }

        // ============================= KEEPING CLEAR =============================

        private static bool TooClose(Vector2 p, float x, float z, float r)
        {
            float dx = x - p.x, dz = z - p.y;
            return dx * dx + dz * dz < r * r;
        }

        private bool NearGameplay(float x, float z, float margin)
        {
            for (int i = 0; i < gates.Count; i++)
            {
                GateDef g = gates[i];
                if (g != null && TooClose(new Vector2(g.x, g.z), x, z, g.radius + margin)) return true;
            }
            for (int i = 0; i < obstacles.Count; i++)
            {
                ObstacleDef o = obstacles[i];
                if (o == null) continue;
                // Distance to the oriented footprint, so a long wall keeps trees off its whole length.
                float yaw = o.yawDeg * Mathf.Deg2Rad, c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
                float dx = x - o.x, dz = z - o.z;
                float hw = Mathf.Max(o.width * 0.5f, o.radius), hd = Mathf.Max(o.depth * 0.5f, o.radius);
                float lx = Mathf.Max(Mathf.Abs(dx * c - dz * s) - hw, 0f), lz = Mathf.Max(Mathf.Abs(dx * s + dz * c) - hd, 0f);
                float keep = margin * 0.5f;
                if (lx * lx + lz * lz < keep * keep) return true;
            }
            return false;
        }

        private float RouteDistance(float x, float z)
        {
            float best = float.MaxValue;
            for (int i = 0; i < route.Count - 1; i++)
            {
                Vector2 a = route[i], e = route[i + 1] - a;
                float t = Mathf.Clamp01(((x - a.x) * e.x + (z - a.y) * e.y) / Mathf.Max(e.sqrMagnitude, 0.01f));
                float dx = x - a.x - e.x * t, dz = z - a.y - e.y * t;
                best = Mathf.Min(best, dx * dx + dz * dz);
            }
            return Mathf.Sqrt(best);
        }
    }
}
