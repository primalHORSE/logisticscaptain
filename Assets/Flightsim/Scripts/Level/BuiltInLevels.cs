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
            // A short mountain crossing: two clearings 150 m apart, split by a
            // forested ridge. Climb out of the first clearing, drop onto the
            // upper pad 20 m above the valley. No gates, no man-made obstacles —
            // the ridge and the forest are the hazards.
            var l = new LevelDefinition
            {
                id = "01-first-flight",
                name = "First Flight",
                author = "Logistic Captain",
                description = "A short mountain crossing with no gates: climb over the forested ridge between the clearings and set her down on the upper pad.",
                start = new XZ(-75f, 0f),
                finish = new XZ(75f, 0f),
                startHeadingDeg = 90f,
                bronzeTime = 90f, silverTime = 60f, goldTime = 40f,
            };
            l.terrain.size = 3000f;
            l.terrain.heightResolution = 513;
            l.terrain.maxHillHeight = 240f;      // real mountains, not foothills
            l.terrain.noiseSeed = 42;
            l.terrain.octaves = 7;
            l.terrain.baseFrequency = 0.0008f;   // long ridges and deep valleys
            l.terrain.ridgeBias = 0.72f;         // sharp crests, steep faces
            l.terrain.domainWarp = 0.35f;        // ridges bend like real ranges
            l.terrain.ridgedMultifractal = 1f;   // sharp crests, detail gathered on the ridgelines
            l.terrain.erosionIterations = 24;    // talus slopes instead of impossible cliffs
            l.terrain.plateHeight = 35f;
            l.terrain.plateRadius = 45f;
            l.terrain.plateBlendRadius = 120f;
            l.terrain.surroundWidth = 1500f;
            l.terrain.surroundHeight = 650f;     // snow-capped ring well above everything
            l.terrain.surroundBlend = 300f;
            l.terrain.valleyFloor = 35f;         // the start clearing sits on a level valley floor
            l.terrain.plateHeight = 55f;         // both pads share the upper elevation; the
            l.terrain.plateRadius = 60f;         // ridge between them is the climb
            l.terrain.plateBlendRadius = 150f;
            l.terrain.treeLine = 260f;           // pines climb the lower flanks below the scree
            l.terrain.solidTrees = true;         // the forest is a hazard, not decoration

            // Designer mask: a shoulder ridge across the flight line forces the
            // climb over the forest between the two clearings, while two parallel
            // ranges frame the crossing and a pass punches a gap through the north
            // ridge for an optional scenic shortcut.
            var middleRidge = new TerrainMaskDef { type = "ridge", widthMeters = 150f, strength = 0.55f };
            middleRidge.points.Add(new XZ(0f, -320f));
            middleRidge.points.Add(new XZ(0f, 320f));
            l.terrain.masks.Add(middleRidge);

            var southRidge = new TerrainMaskDef { type = "ridge", widthMeters = 340f, strength = 0.55f };
            southRidge.points.Add(new XZ(-1200f, -430f));
            southRidge.points.Add(new XZ(-200f, -490f));
            southRidge.points.Add(new XZ(400f, -430f));
            southRidge.points.Add(new XZ(1200f, -360f));
            l.terrain.masks.Add(southRidge);

            var northRidge = new TerrainMaskDef { type = "ridge", widthMeters = 300f, strength = 0.4f };
            northRidge.points.Add(new XZ(-1200f, 400f));
            northRidge.points.Add(new XZ(-300f, 460f));
            northRidge.points.Add(new XZ(500f, 400f));
            northRidge.points.Add(new XZ(1200f, 440f));
            l.terrain.masks.Add(northRidge);

            var pass = new TerrainMaskDef { type = "pass", widthMeters = 170f, strength = 0.9f };
            pass.points.Add(new XZ(60f, 180f));
            pass.points.Add(new XZ(140f, 560f));
            l.terrain.masks.Add(pass);

            return l;
        }

        private static LevelDefinition Slalom()
        {
            var l = new LevelDefinition
            {
                id = "02-gate-slalom",
                name = "Gate Slalom",
                author = "Logistic Captain",
                description = "Weave through the gates along the valley floor. Clean lines, tight turns.",
                start = new XZ(0f, 0f),
                finish = new XZ(1050f, 0f),
                startHeadingDeg = 90f,
                bronzeTime = 120f, silverTime = 85f, goldTime = 65f,
            };
            l.terrain.size = 2400f;
            l.terrain.heightResolution = 257;
            l.terrain.maxHillHeight = 40f;
            l.terrain.plateHeight = 25f;
            l.terrain.surroundWidth = 1000f;
            l.terrain.surroundHeight = 300f;
            l.terrain.surroundBlend = 220f;
            l.terrain.treeLine = 170f;
            for (int i = 0; i < 4; i++)
            {
                float x = 250f + i * 200f;
                float side = i % 2 == 0 ? -35f : 35f;
                l.gates.Add(new GateDef { x = x, z = side, altitude = 18f, radius = 14f, yawDeg = 90f });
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
                description = "Low under the span, then thread the gap in the wall. Mind the peaks above the ridge.",
                start = new XZ(0f, 0f),
                finish = new XZ(1000f, 0f),
                startHeadingDeg = 90f,
                bronzeTime = 120f, silverTime = 90f, goldTime = 70f,
            };
            l.terrain.size = 2400f;
            l.terrain.heightResolution = 257;
            l.terrain.maxHillHeight = 30f;
            l.terrain.plateHeight = 20f;
            l.terrain.surroundWidth = 1000f;
            l.terrain.surroundHeight = 320f;
            l.terrain.surroundBlend = 250f;
            l.terrain.treeLine = 180f;

            // Rock overhang 22 m up; the gate under it forces a low pass.
            l.obstacles.Add(new ObstacleDef { type = "box", x = 300f, z = 0f, baseHeight = 22f, height = 6f, width = 8f, depth = 140f });
            l.gates.Add(new GateDef { x = 300f, z = 0f, altitude = 9f, radius = 8f, yawDeg = 90f });

            // A rock fin splits the ridge, leaving a natural gap in the middle.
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
                description = "Cross the high valley to the far pad. No obstacles, just terrain and distance.",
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
            l.terrain.surroundWidth = 2500f;
            l.terrain.surroundHeight = 500f;
            l.terrain.surroundBlend = 350f;
            l.terrain.treeLine = 220f;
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
