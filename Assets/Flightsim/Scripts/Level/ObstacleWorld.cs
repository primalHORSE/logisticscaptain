using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Analytic collision shapes for the current level's obstacles. The flight model
    /// has no Unity physics, so it asks this class whether a point on the airframe is
    /// inside any obstacle. Shapes are stored in absolute world coordinates.
    /// </summary>
    public static class ObstacleWorld
    {
        private struct Cylinder { public float x, z, radiusSq, y0, y1; }
        private struct Box { public float cx, cz, cos, sin, halfWidth, halfDepth, y0, y1; }

        private static readonly List<Cylinder> cylinders = new List<Cylinder>();
        private static readonly List<Box> boxes = new List<Box>();
        // Scattered tree trunks live in their own list so Overlaps can bail out
        // quickly: there can be thousands of them, and most points touch none.
        private static readonly List<Cylinder> trunks = new List<Cylinder>();

        public static int Count => cylinders.Count + boxes.Count + trunks.Count;

        // Static state survives play sessions when domain reload is disabled.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() => Clear();

        public static void Clear()
        {
            cylinders.Clear();
            boxes.Clear();
            trunks.Clear();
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

        /// <summary>Adds a scattered tree trunk as a thin collision cylinder.</summary>
        public static void AddTrunk(float x, float z, float radius, float y0, float y1)
            => trunks.Add(new Cylinder { x = x, z = z, radiusSq = radius * radius, y0 = y0, y1 = y1 });

        /// <summary>True when the world-space point lies inside any obstacle.</summary>
        public static bool Overlaps(Vector3 p)
        {
            for (int i = 0; i < trunks.Count; i++)
            {
                Cylinder c = trunks[i];
                if (p.y < c.y0 || p.y > c.y1) continue;
                float dx = p.x - c.x, dz = p.z - c.z;
                if (dx * dx + dz * dz <= c.radiusSq) return true;
            }

            for (int i = 0; i < cylinders.Count; i++)
            {
                Cylinder c = cylinders[i];
                if (p.y < c.y0 || p.y > c.y1) continue;
                float dx = p.x - c.x, dz = p.z - c.z;
                if (dx * dx + dz * dz <= c.radiusSq) return true;
            }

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
    }
}
