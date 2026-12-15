using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// The levels that ship with the game. On first run they are written out as JSON
    /// into the levels folder, where they can be edited or copied as a starting point.
    /// Medal times are first guesses; tune them once you have flown each level.
    /// </summary>
    public static class BuiltInLevels
    {
        public static List<LevelDefinition> Create()
        {
            return new List<LevelDefinition> { FirstFlight(), Slalom(), UnderTheBridge(), LongHaul() };
        }

        private static float Heading(XZ from, XZ to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

        private static LevelDefinition FirstFlight()
        {
            var l = new LevelDefinition
            {
                id = "01-first-flight",
                name = "First Flight",
                author = "Logistic Captain",
                description = "Lift off, fly through the ring, land on the far pad.",
                start = new XZ(0f, 0f),
                finish = new XZ(500f, 0f),
                startHeadingDeg = 90f,
                bronzeTime = 90f, silverTime = 60f, goldTime = 45f,
            };
            l.terrain.size = 2000f;
            l.terrain.heightResolution = 257;
            l.terrain.maxHillHeight = 50f;
            l.terrain.plateHeight = 25f;
            l.gates.Add(new GateDef { x = 250f, z = 0f, altitude = 25f, radius = 14f, yawDeg = 90f });
            return l;
        }

        private static LevelDefinition Slalom()
        {
            var l = new LevelDefinition
            {
                id = "02-pylon-slalom",
                name = "Pylon Slalom",
                author = "Logistic Captain",
                description = "Weave through the gates, keep clear of the towers.",
                start = new XZ(0f, 0f),
                finish = new XZ(1050f, 0f),
                startHeadingDeg = 90f,
                bronzeTime = 120f, silverTime = 85f, goldTime = 65f,
            };
            l.terrain.size = 2400f;
            l.terrain.heightResolution = 257;
            l.terrain.maxHillHeight = 40f;
            l.terrain.plateHeight = 25f;
            for (int i = 0; i < 4; i++)
            {
                float x = 250f + i * 200f;
                float side = i % 2 == 0 ? -35f : 35f;
                l.gates.Add(new GateDef { x = x, z = side, altitude = 18f, radius = 14f, yawDeg = 90f });
                l.obstacles.Add(new ObstacleDef { type = "pylon", x = x, z = 0f, height = 70f, radius = 4f });
            }
            return l;
        }

        private static LevelDefinition UnderTheBridge()
        {
            var l = new LevelDefinition
            {
                id = "03-under-the-bridge",
                name = "Under the Bridge",
                author = "Logistic Captain",
                description = "Low under the span, then thread the gap in the wall.",
                start = new XZ(0f, 0f),
                finish = new XZ(1000f, 0f),
                startHeadingDeg = 90f,
                bronzeTime = 120f, silverTime = 90f, goldTime = 70f,
            };
            l.terrain.size = 2400f;
            l.terrain.heightResolution = 257;
            l.terrain.maxHillHeight = 30f;
            l.terrain.plateHeight = 20f;

            // Bridge deck 22 m up; the gate under it forces a low pass.
            l.obstacles.Add(new ObstacleDef { type = "box", x = 300f, z = 0f, baseHeight = 22f, height = 6f, width = 8f, depth = 140f });
            l.gates.Add(new GateDef { x = 300f, z = 0f, altitude = 9f, radius = 8f, yawDeg = 90f });

            // Wall with a 40 m gap in the middle.
            l.obstacles.Add(new ObstacleDef { type = "box", x = 650f, z = -90f, height = 150f, width = 10f, depth = 140f });
            l.obstacles.Add(new ObstacleDef { type = "box", x = 650f, z = 90f, height = 150f, width = 10f, depth = 140f });
            l.gates.Add(new GateDef { x = 650f, z = 0f, altitude = 20f, radius = 16f, yawDeg = 90f });
            return l;
        }

        private static LevelDefinition LongHaul()
        {
            var l = new LevelDefinition
            {
                id = "04-long-haul",
                name = "Long Haul",
                author = "Logistic Captain",
                description = "Cross the mountains to the far pad. No obstacles, just terrain and distance.",
                start = new XZ(0f, 0f),
                finish = new XZ(3500f, -3200f),
                bronzeTime = 240f, silverTime = 180f, goldTime = 140f,
            };
            l.startHeadingDeg = Heading(l.start, l.finish);
            l.terrain.size = 8000f;
            l.terrain.heightResolution = 1025;
            l.terrain.maxHillHeight = 240f;
            l.terrain.plateHeight = 40f;
            l.terrain.plateRadius = 60f;
            l.terrain.plateBlendRadius = 130f;
            for (int i = 1; i <= 3; i++)
            {
                float t = i / 4f;
                l.gates.Add(new GateDef
                {
                    x = Mathf.Lerp(l.start.x, l.finish.x, t),
                    z = Mathf.Lerp(l.start.z, l.finish.z, t),
                    altitude = 90f, radius = 45f, yawDeg = l.startHeadingDeg,
                });
            }
            return l;
        }
    }
}
