using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Analytic collision shapes for the current level. The flight model has no Unity
    /// physics, so it asks this class whether a point on the airframe is inside any
    /// obstacle. Shapes are stored in absolute world coordinates.
    ///
    /// Trees and boulders can number in the tens of thousands, so they are filed in a
    /// hash grid: a query only looks at what stands in its own cell.
    /// </summary>
    public static class ObstacleWorld
    {
        private struct Cylinder { public float x, z, radiusSq, y0, y1; }
        private struct Box { public float cx, cz, cos, sin, halfWidth, halfDepth, y0, y1; }
        private struct Rock { public Vector3 centre, half; public Quaternion inverse; }

        private sealed class Cell { public readonly List<Cylinder> trunks = new List<Cylinder>(); public readonly List<Rock> rocks = new List<Rock>(); }

        private const float CellSize = 24f;

        private static readonly List<Cylinder> cylinders = new List<Cylinder>();
        private static readonly List<Box> boxes = new List<Box>();
        private static readonly Dictionary<long, Cell> grid = new Dictionary<long, Cell>();
        private static int scattered;
        private static bool hasWater;

        public static int Count => cylinders.Count + boxes.Count + scattered + (hasWater ? 1 : 0);

        // Static state survives play sessions when domain reload is disabled.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() => Clear();

        public static void Clear()
        {
            cylinders.Clear();
            boxes.Clear();
            grid.Clear();
            scattered = 0;
            hasWater = false;
        }

        public static void AddCylinder(float x, float z, float radius, float y0, float y1)
        {
            cylinders.Add(new Cylinder { x = x, z = z, radiusSq = radius * radius, y0 = y0, y1 = y1 });
        }

        public static void AddBox(float cx, float cz, float width, float depth, float yawDeg, float y0, float y1)
        {
            float yaw = yawDeg * Mathf.Deg2Rad;
            boxes.Add(new Box
            {
                cx = cx, cz = cz,
                cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw),
                halfWidth = width * 0.5f, halfDepth = depth * 0.5f,
                y0 = y0, y1 = y1,
            });
        }

        /// <summary>Tells the flight model this level has lakes, so it checks for ditching.</summary>
        public static void EnableWater() => hasWater = true;

        /// <summary>True when the point touches the surface of a lake.</summary>
        public static bool InWater(Vector3 p)
        {
            TerrainSampler ground = TerrainSampler.Instance;
            return hasWater && ground != null && p.y < ground.WaterLevel + 0.1f && ground.IsWater(p.x, p.z);
        }

        /// <summary>Adds a scattered tree trunk as a thin collision cylinder.</summary>
        public static void AddTrunk(float x, float z, float radius, float y0, float y1)
        {
            var c = new Cylinder { x = x, z = z, radiusSq = radius * radius, y0 = y0, y1 = y1 };
            foreach (Cell cell in Covering(x, z, radius)) cell.trunks.Add(c);
            scattered++;
        }

        /// <summary>Adds a boulder as a rotated ellipsoid with the given half axes.</summary>
        public static void AddRock(Vector3 centre, Vector3 half, Quaternion rotation)
        {
            var r = new Rock { centre = centre, half = half, inverse = new Quaternion(-rotation.x, -rotation.y, -rotation.z, rotation.w) };
            float reach = Mathf.Max(half.x, Mathf.Max(half.y, half.z));
            foreach (Cell cell in Covering(centre.x, centre.z, reach)) cell.rocks.Add(r);
            scattered++;
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        private static IEnumerable<Cell> Covering(float x, float z, float reach)
        {
            int x0 = Mathf.FloorToInt((x - reach) / CellSize), x1 = Mathf.FloorToInt((x + reach) / CellSize);
            int z0 = Mathf.FloorToInt((z - reach) / CellSize), z1 = Mathf.FloorToInt((z + reach) / CellSize);
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    long key = Key(cx, cz);
                    if (!grid.TryGetValue(key, out Cell cell)) grid[key] = cell = new Cell();
                    yield return cell;
                }
        }

        /// <summary>True when the world-space point lies inside any obstacle.</summary>
        public static bool Overlaps(Vector3 p)
        {
            if (scattered > 0 && grid.TryGetValue(Key(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize)), out Cell cell))
            {
                for (int i = 0; i < cell.trunks.Count; i++)
                    if (Inside(cell.trunks[i], p)) return true;
                for (int i = 0; i < cell.rocks.Count; i++)
                {
                    Rock r = cell.rocks[i];
                    Vector3 l = r.inverse * (p - r.centre);
                    float x = l.x / r.half.x, y = l.y / r.half.y, z = l.z / r.half.z;
                    if (x * x + y * y + z * z <= 1f) return true;
                }
            }

            for (int i = 0; i < cylinders.Count; i++)
                if (Inside(cylinders[i], p)) return true;

            for (int i = 0; i < boxes.Count; i++)
            {
                Box b = boxes[i];
                if (p.y < b.y0 || p.y > b.y1) continue;
                float dx = p.x - b.cx, dz = p.z - b.cz;
                // The box is rotated by yaw about Y: its local X axis is (cos, -sin), local Z is (sin, cos).
                float lx = dx * b.cos - dz * b.sin;
                float lz = dx * b.sin + dz * b.cos;
                if (Mathf.Abs(lx) <= b.halfWidth && Mathf.Abs(lz) <= b.halfDepth) return true;
            }
            return false;
        }

        private static bool Inside(Cylinder c, Vector3 p)
        {
            if (p.y < c.y0 || p.y > c.y1) return false;
            float dx = p.x - c.x, dz = p.z - c.z;
            return dx * dx + dz * dz <= c.radiusSq;
        }
    }
}
