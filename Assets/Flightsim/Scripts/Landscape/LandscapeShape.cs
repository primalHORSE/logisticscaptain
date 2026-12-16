using System;
using System.Collections.Generic;
using UnityEngine;
using static LogisticCaptain.Landscape.LandscapeNoise;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// The shape of the country around Red Feather Lakes, Colorado, as a function of
    /// world position: open parks on a high plateau, rounded forested hills, and knobs
    /// of pink granite split into blocks by vertical joints, with the Mummy Range
    /// standing on the horizon.
    ///
    /// It is defined everywhere, not only inside the map, so the playable terrain and
    /// the distant backdrop sample the same hills and meet without a seam. Height() is
    /// thread-safe.
    /// </summary>
    public sealed class LandscapeShape
    {
        /// <summary>One granite dome, resolved from a lattice cell.</summary>
        public struct Dome
        {
            public float x, z;          // centre, world metres
            public float a, b;          // half lengths along and across the joint direction
            public float cos, sin;      // joint direction
            public float height;
            public int id;
        }

        public struct Lake
        {
            public float x, z, radius, stretch, cos, sin, depth;
            public int seed;
        }

        private const float DomeCell = 370f;
        private const int DomeSpan = 34; // cells either side of the origin: 12.6 km, past the horizon
        private const float WaterBelowFloor = 2.2f;

        public readonly float PlayHalf;        // half the playable map
        public readonly float ValleyFloor;
        public readonly float WaterLevel;
        public readonly List<Lake> Lakes = new List<Lake>();

        private readonly int seed;
        private readonly float relief, frequency, warp, crag, granite, persistence;
        private readonly int octaves;
        private readonly float surroundHeight, surroundWidth, surroundBlend;
        private readonly float rangeX, rangeZ;
        private readonly List<TerrainMaskDef> masks;
        private readonly Vector2 padA, padB;
        private readonly float padClear, padFlat;
        private readonly Dome[] domes;
        private readonly List<Vector2> route;

        public LandscapeShape(TerrainGenerator g)
        {
            seed = g.noiseSeed;
            PlayHalf = g.terrainSize * 0.5f;
            relief = g.maxHillHeight;
            frequency = Mathf.Max(g.baseFrequency, 0.00002f);
            warp = g.domainWarp;
            crag = Mathf.Clamp01(g.ridgeBias) * Mathf.Clamp01(g.ridgedMultifractal);
            persistence = Mathf.Clamp(g.persistence, 0.1f, 0.9f);
            octaves = Mathf.Clamp(g.octaves, 2, 8);
            granite = Mathf.Clamp(g.granite, 0f, 2f);
            surroundHeight = g.surroundHeight;
            surroundWidth = Mathf.Max(g.surroundWidth, 1f);
            surroundBlend = Mathf.Max(g.surroundBlend, 1f);
            ValleyFloor = g.valleyFloor;
            WaterLevel = g.valleyFloor - WaterBelowFloor;
            float bearing = g.rangeBearing * Mathf.Deg2Rad;
            rangeX = Mathf.Sin(bearing);
            rangeZ = Mathf.Cos(bearing);
            masks = g.masks;
            padA = g.originPlate;
            padB = g.destPlate;
            padClear = g.plateBlendRadius;
            padFlat = g.plateRadius;
            route = g.keepClear != null && g.keepClear.Count > 1 ? new List<Vector2>(g.keepClear) : null;

            if (g.lakes != null)
            {
                for (int i = 0; i < g.lakes.Count; i++)
                {
                    LakeDef l = g.lakes[i];
                    if (l == null || l.radius <= 0f) continue;
                    float yaw = l.yawDeg * Mathf.Deg2Rad;
                    Lakes.Add(new Lake
                    {
                        x = l.x, z = l.z, radius = l.radius,
                        stretch = Mathf.Clamp(l.stretch, 0.4f, 3f),
                        cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw),
                        depth = Mathf.Max(l.depth, 1f), seed = seed + 7001 + i * 17,
                    });
                }
            }

            const int span = DomeSpan * 2 + 1;
            domes = new Dome[span * span];
            if (granite <= 0f) return;
            for (int cz = -DomeSpan; cz <= DomeSpan; cz++)
                for (int cx = -DomeSpan; cx <= DomeSpan; cx++)
                    if (MakeDome(cx, cz, out Dome d)) domes[(cz + DomeSpan) * span + cx + DomeSpan] = d;
        }

        // ============================= HEIGHT =============================

        /// <summary>Ground elevation in metres before erosion and pad levelling.</summary>
        public float Height(float x, float z) => Height(x, z, out _);

        /// <param name="rock">0..1: how much bare granite shows here.</param>
        public float Height(float x, float z, out float rock)
        {
            float broad = Hills(x, z);
            float h = ValleyFloor + broad;

            // Hummocks and swales, so even the parks are never billiard-table flat.
            float roll = Fbm(x * 0.0062f, z * 0.0062f, 3, seed + 41);
            h += (roll + 0.25f) * 3.6f + Noise(x * 0.028f, z * 0.028f, seed + 43) * 0.55f;

            h += MaskHeight(x, z);
            h = SmoothMax(h, ValleyFloor + 0.4f, 5f);

            rock = 0f;
            if (granite > 0f) h = AddGranite(x, z, h, broad, ref rock);
            if (Lakes.Count > 0) h = CarveLakes(x, z, h, ref rock);
            return h;
        }

        /// <summary>Forested hills, the rise at the map edge and the far range, in metres above the valley floor.</summary>
        private float Hills(float x, float z)
        {
            // Bend the sample point so hills lean and branch instead of sitting on a grid.
            float wf = frequency * 1.7f;
            float bend = warp * 0.55f / frequency;
            float px = x + Noise(x * wf + 31.7f, z * wf - 12.3f, seed + 1) * bend * 0.5f;
            float pz = z + Noise(x * wf - 78.1f, z * wf + 45.9f, seed + 2) * bend * 0.5f;

            float big = Fbm(px * frequency * 1.5f, pz * frequency * 1.5f, 3, seed + 3, persistence) * 0.5f + 0.5f;
            float mid = Fbm(px * 0.0021f, pz * 0.0021f, Math.Min(octaves, 5), seed + 5, persistence * 0.9f) * 0.5f + 0.5f;

            // Weathered granite country: broad rounded tops with a steeper shoulder.
            float s = Smooth(0.46f, 0.92f, big * 0.62f + mid * 0.38f);
            float h = relief * s * (0.72f + 0.45f * mid);

            // Draws cut back into the flanks; crests gain some bite where asked to.
            float ridged = Ridged(px * 0.0030f, pz * 0.0030f, 4, seed + 9);
            h += relief * s * (ridged - 0.45f) * (0.16f + 0.40f * crag);

            float edge = Math.Max(Math.Abs(x), Math.Abs(z));
            float ring = Smooth(PlayHalf - surroundBlend, PlayHalf + surroundWidth, edge);
            if (ring > 0f)
            {
                float n = Fbm(x * 0.00075f, z * 0.00075f, 3, seed + 11) * 0.5f + 0.5f;
                float r = Ridged(px * 0.0011f, pz * 0.0011f, 5, seed + 13);
                // Lower toward the plains, higher toward the range, as it is around the lakes.
                float dist = Mathf.Sqrt(x * x + z * z);
                float toRange = (x * rangeX + z * rangeZ) / Math.Max(dist, 1f);
                float side = 0.62f + 0.38f * toRange;
                h += surroundHeight * ring * side * (0.12f + 0.62f * n + 0.55f * r);

                // The Mummy Range: alpine peaks far beyond the forested foothills.
                float reach = dist - PlayHalf;
                float far = Smooth(3000f, 7200f, reach) * Smooth(0.15f, 0.80f, toRange);
                if (far > 0f && surroundHeight > 0f)
                {
                    // Broad shouldered massifs with a few high summits, not a row of teeth.
                    float mass = Fbm(x * 0.00030f, z * 0.00030f, 2, seed + 15) * 0.5f + 0.5f;
                    float peak = Ridged(x * 0.00040f, z * 0.00040f, 6, seed + 17, 0.46f);
                    h += far * (240f + 620f * Smooth(0.2f, 0.85f, mass) + 620f * peak * (0.45f + 0.75f * mass));
                }
            }
            return Math.Max(h, 0f);
        }

        private float MaskHeight(float x, float z)
        {
            if (masks == null) return 0f;
            float total = 0f;
            for (int m = 0; m < masks.Count; m++)
            {
                TerrainMaskDef mask = masks[m];
                if (mask == null || mask.points == null || mask.points.Count < 2) continue;
                float half = Math.Max(mask.widthMeters * 0.5f, 1f);
                // Nearest point on the whole polyline, so joints between segments leave no notch.
                float best = float.MaxValue, along = 0f, length = 0f, bestAlong = 0f;
                for (int p = 0; p < mask.points.Count - 1; p++)
                {
                    float ax = mask.points[p].x, az = mask.points[p].z;
                    float ex = mask.points[p + 1].x - ax, ez = mask.points[p + 1].z - az;
                    float len2 = ex * ex + ez * ez;
                    float t = len2 > 0f ? Clamp01(((x - ax) * ex + (z - az) * ez) / len2) : 0f;
                    float dx = x - ax - ex * t, dz = z - az - ez * t;
                    float d2 = dx * dx + dz * dz;
                    float len = Mathf.Sqrt(len2);
                    if (d2 < best) { best = d2; bestAlong = along + len * t; }
                    along += len;
                    length = along;
                }
                if (best >= half * half) continue;
                // A wandering edge keeps a drawn line from looking ruled.
                float wobble = 1f + 0.22f * Noise(x * 0.011f, z * 0.011f, seed + 61 + m);
                float fall = 1f - Mathf.Sqrt(best) / half * wobble;
                if (fall <= 0f) continue;
                fall = fall * fall * (3f - 2f * fall);
                float ends = Clamp01(Math.Min(bestAlong, length - bestAlong) / Math.Max(half, 1f) + 0.35f);
                float uneven = 1f + 0.25f * Noise(x * 0.006f, z * 0.006f, seed + 71 + m);
                float amount = mask.strength * relief * fall * ends * uneven;
                total += mask.type == "ridge" ? amount : -amount;
            }
            return total;
        }

        // ============================= GRANITE =============================

        /// <summary>The dome living in a lattice cell, if any.</summary>
        public bool TryGetDome(int cx, int cz, out Dome dome)
        {
            // Every height sample asks about nine cells, so answers come from a table.
            int ix = cx + DomeSpan, iz = cz + DomeSpan;
            if (ix < 0 || iz < 0 || ix > DomeSpan * 2 || iz > DomeSpan * 2) { dome = default; return false; }
            dome = domes[iz * (DomeSpan * 2 + 1) + ix];
            return dome.a > 0f;
        }

        private bool MakeDome(int cx, int cz, out Dome dome)
        {
            dome = default;
            float pick = Hash01(cx, cz, seed + 201);
            float jx = (cx + 0.2f + 0.6f * Hash01(cx, cz, seed + 202)) * DomeCell;
            float jz = (cz + 0.2f + 0.6f * Hash01(cx, cz, seed + 203)) * DomeCell;
            // Outcrops run in belts; some country has many, some has none.
            float belt = Fbm(jx * 0.0009f, jz * 0.0009f, 2, seed + 205) * 0.5f + 0.5f;
            if (pick > granite * (0.06f + 0.80f * Smooth(0.40f, 0.72f, belt))) return false;

            float s = Hash01(cx, cz, seed + 206);
            dome.a = 30f + 130f * s * s;
            // From round knobs to long castellated walls.
            float lank = Hash01(cx, cz, seed + 207);
            dome.b = dome.a * Mathf.Lerp(0.26f, 0.85f, lank * lank);
            dome.height = (0.30f + 0.40f * Hash01(cx, cz, seed + 208)) * Mathf.Sqrt(dome.a * dome.b) + 7f;
            // The joint sets share a regional direction, with a little scatter.
            float yaw = 0.6f + (Hash01(cx, cz, seed + 209) - 0.5f) * 1.2f;
            dome.cos = Mathf.Cos(yaw);
            dome.sin = Mathf.Sin(yaw);
            dome.x = jx;
            dome.z = jz;
            dome.id = (int)(Hash(cx, cz, seed + 210) & 0x7fffffff);

            float clear = padClear + dome.a * 1.1f;
            if (Near(padA, jx, jz, clear) || Near(padB, jx, jz, clear)) return false;
            return route == null || RouteDistance(jx, jz) > dome.a * 1.15f + 34f;
        }

        /// <summary>Distance to the line the level asks to keep open, in metres.</summary>
        private float RouteDistance(float x, float z)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < route.Count; i++)
            {
                float ax = route[i].x, az = route[i].y, ex = route[i + 1].x - ax, ez = route[i + 1].y - az;
                float t = Clamp01(((x - ax) * ex + (z - az) * ez) / Math.Max(ex * ex + ez * ez, 0.01f));
                float dx = x - ax - ex * t, dz = z - az - ez * t;
                best = Math.Min(best, dx * dx + dz * dz);
            }
            return Mathf.Sqrt(best);
        }

        private static bool Near(Vector2 p, float x, float z, float r)
        {
            float dx = x - p.x, dz = z - p.y;
            return dx * dx + dz * dz < r * r;
        }

        /// <summary>All domes whose centre lies within the given square half extent.</summary>
        public List<Dome> DomesWithin(float half)
        {
            var list = new List<Dome>();
            int n = Mathf.CeilToInt(half / DomeCell) + 1;
            for (int cz = -n; cz <= n; cz++)
                for (int cx = -n; cx <= n; cx++)
                    if (TryGetDome(cx, cz, out Dome d) && Math.Abs(d.x) < half && Math.Abs(d.z) < half)
                        list.Add(d);
            return list;
        }

        private float AddGranite(float x, float z, float h, float hill, ref float rock)
        {
            int cx = Mathf.FloorToInt(x / DomeCell), cz = Mathf.FloorToInt(z / DomeCell);
            float lift = 0f;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!TryGetDome(cx + dx, cz + dz, out Dome d)) continue;
                    float ox = x - d.x, oz = z - d.z;
                    float u = ox * d.cos + oz * d.sin;
                    float v = -ox * d.sin + oz * d.cos;
                    float q2 = u * u / (d.a * d.a) + v * v / (d.b * d.b);
                    if (q2 > 2.2f) continue;
                    float q = Mathf.Sqrt(q2) * (1f + 0.30f * Noise(x * 0.021f, z * 0.021f, d.id) + 0.12f * Noise(x * 0.07f, z * 0.07f, d.id + 3));
                    if (q >= 1.12f) continue;

                    float body = Clamp01(1.06f - q * q * q);
                    body = Mathf.Sqrt(body);

                    // Two joint sets split the dome into blocks that stand at different heights.
                    float ju = u / 13f + 0.35f * Noise(x * 0.03f, z * 0.03f, d.id + 5);
                    float jv = v / 17f + 0.35f * Noise(x * 0.03f, z * 0.03f, d.id + 6);
                    int iu = Mathf.FloorToInt(ju), iv = Mathf.FloorToInt(jv);
                    float step = Hash01(iu, iv, d.id) - 0.5f;
                    float fu = Math.Abs(ju - iu - 0.5f) * 2f, fv = Math.Abs(jv - iv - 0.5f) * 2f;
                    float crack = Smooth(0.80f, 1f, Math.Max(fu, fv * 0.97f));
                    float blocks = step * 0.30f * d.height * Smooth(0f, 0.35f, body) - crack * 2.6f;

                    float top = d.height * body + blocks * Clamp01(body * 1.6f);
                    if (top > lift) lift = top;
                    rock = Math.Max(rock, Smooth(1.10f, 0.90f, q));
                }
            }
            return h + lift;
        }

        // ============================= LAKES =============================

        /// <summary>
        /// Distance to the nearest shoreline in radii-scaled metres: negative inside a lake.
        /// </summary>
        public float ShoreDistance(float x, float z)
        {
            float best = float.MaxValue;
            for (int i = 0; i < Lakes.Count; i++)
                best = Math.Min(best, ShoreDistance(Lakes[i], x, z));
            return best;
        }

        /// <summary>True when lake <paramref name="index"/> is the nearest one here, so neighbours never lay two sheets of water.</summary>
        public bool BelongsTo(int index, float x, float z)
        {
            float own = ShoreDistance(Lakes[index], x, z);
            for (int i = 0; i < Lakes.Count; i++)
            {
                if (i == index) continue;
                float other = ShoreDistance(Lakes[i], x, z);
                if (other < own || (other == own && i < index)) return false;
            }
            return true;
        }

        private static float ShoreDistance(Lake l, float x, float z)
        {
            float ox = x - l.x, oz = z - l.z;
            float u = (ox * l.cos + oz * l.sin) / l.stretch;
            float v = (-ox * l.sin + oz * l.cos) * l.stretch;
            // Bays and points: a noise field warps the shoreline.
            float k = 1.7f / l.radius;
            float n = Fbm(x * k, z * k, 3, l.seed);
            return Mathf.Sqrt(u * u + v * v) - l.radius * (1f + 0.42f * n);
        }

        private float CarveLakes(float x, float z, float h, ref float rock)
        {
            for (int i = 0; i < Lakes.Count; i++)
            {
                Lake l = Lakes[i];
                float d = ShoreDistance(l, x, z);
                // A tall hill needs a longer run down to the water, or the shore becomes a quarry face.
                float apron = 60f + l.radius * 0.45f + Math.Max(0f, h - WaterLevel - 25f) * 1.7f;
                if (d > apron) continue;

                // Granite that reaches the water stays as points and islands.
                float keep = rock > 0f ? Smooth(0.25f, 0.8f, rock) * 0.85f : 0f;
                float shaped;
                if (d < 0f)
                {
                    float bed = WaterLevel - 0.25f - l.depth * Smooth(0f, l.radius * 0.55f, -d);
                    shaped = bed;
                }
                else
                {
                    float beach = WaterLevel - 0.25f + d * 0.055f + d * d * 0.0016f;
                    shaped = Mathf.Lerp(beach, h, Smooth(apron * 0.25f, apron, d));
                    shaped = Math.Min(shaped, Math.Max(h, WaterLevel + 0.3f));
                }
                h = Mathf.Lerp(shaped, h, keep);
            }
            return h;
        }

        // ============================= VEGETATION =============================

        /// <summary>
        /// Forest cover 0..1 from landform alone: parks stay open, hills are wooded, and
        /// shaded north slopes carry more trees than dry south ones.
        /// </summary>
        public float ForestCover(float x, float z, float height, float slopeX, float slopeZ, float rock, float treeLineMetres)
        {
            float above = height - ValleyFloor;
            float patch = Fbm(x * 0.0034f, z * 0.0034f, 4, seed + 301);
            float north = Mathf.Clamp(slopeZ * -1.6f, -0.5f, 0.5f); // +z is north: ground falling north faces north
            float f = 0.40f + patch * 1.00f + Smooth(2f, 30f, above) * 0.60f + north * 0.45f;
            f = Smooth(0.34f, 0.72f, f);
            float steep = Mathf.Sqrt(slopeX * slopeX + slopeZ * slopeZ);
            f *= 1f - Smooth(1.10f, 1.60f, steep);
            f *= 1f - Smooth(0.15f, 0.6f, rock) * 0.93f;
            f *= 1f - Smooth(treeLineMetres * 0.85f, treeLineMetres * 1.25f, above);
            return f > 0f ? f * Clearing(x, z) : 0f;
        }

        /// <summary>0 on the pads and along the low flight line, so meadow rather than bare needle litter grows there.</summary>
        private float Clearing(float x, float z)
        {
            float a = (x - padA.x) * (x - padA.x) + (z - padA.y) * (z - padA.y);
            float b = (x - padB.x) * (x - padB.x) + (z - padB.y) * (z - padB.y);
            float open = Smooth(padFlat + 6f, padFlat + 26f, Mathf.Sqrt(Math.Min(a, b)));
            if (route != null && open > 0f) open *= Smooth(20f, 46f, RouteDistance(x, z));
            return open;
        }

        /// <summary>Damp ground near lakes and in hollows, 0..1. Aspen, willow and green grass grow here.</summary>
        public float Moisture(float x, float z, float height)
        {
            float m = 0.35f * Smooth(0.15f, 0.8f, Fbm(x * 0.0048f, z * 0.0048f, 3, seed + 311));
            if (Lakes.Count > 0) m += 1f - Smooth(4f, 46f, ShoreDistance(x, z));
            m += 0.25f * Smooth(6f, 0f, height - ValleyFloor);
            return Clamp01(m);
        }

        /// <summary>Aspen groves: distinct clonal patches with soft edges, 0..1.</summary>
        public float AspenGrove(float x, float z)
        {
            return Smooth(0.30f, 0.48f, Fbm(x * 0.0075f + 9.1f, z * 0.0075f - 4.7f, 2, seed + 321));
        }
    }
}
