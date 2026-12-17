using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// The levels that ship with the game. On first run they are written out as JSON
    /// into the levels folder, where they can be edited or copied as a starting point.
    /// Gold is about the pace of a clean autopilot run; set authorTime to your own best
    /// to add the author medal.
    /// </summary>
    public static class BuiltInLevels
    {
        public static List<LevelDefinition> Create()
        {
            return new List<LevelDefinition> { FirstFlight(), Slalom(), UnderTheBridge(), LongHaul() };
        }

        private static float Heading(XZ from, XZ to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

        /// <summary>Red Feather Lakes country: settings shared by every built-in level.</summary>
        private static LevelDefinition RedFeather(string id, string name, string description, float size, int seed)
        {
            var l = new LevelDefinition { id = id, name = name, author = "Logistic Captain", description = description };
            LevelTerrain t = l.terrain;
            t.size = size;
            t.heightResolution = 1025;
            t.noiseSeed = seed;
            t.maxHillHeight = 130f;
            t.octaves = 5;
            t.baseFrequency = 0.0006f;
            t.persistence = 0.5f;
            t.ridgeBias = 0.35f;
            t.domainWarp = 0.35f;
            t.ridgedMultifractal = 1f;
            t.erosionIterations = 24;
            t.valleyFloor = 36f;
            t.plateHeight = 40f;
            t.plateRadius = 30f;
            t.plateBlendRadius = 85f;
            t.surroundWidth = 900f;
            t.surroundHeight = 380f;
            t.surroundBlend = 300f;
            t.treeLine = 760f;
            t.granite = 1f;
            return l;
        }

        private static TerrainMaskDef Mask(string type, float width, float strength, params float[] xz)
        {
            var m = new TerrainMaskDef { type = type, widthMeters = width, strength = strength };
            for (int i = 0; i + 1 < xz.Length; i += 2) m.points.Add(new XZ(xz[i], xz[i + 1]));
            return m;
        }

        private static LevelDefinition FirstFlight()
        {
            // Two clearings 150 m apart with a wooded hogback between them, a lake off
            // the left skid and the Mummy Range ahead. No gates: the ridge is the course.
            LevelDefinition l = RedFeather("01-first-flight", "First Flight",
                "A short hop between two clearings: climb over the wooded ridge and set her down on the far pad. Dowdy Lake is off to your left.", 3000f, 42);
            l.start = new XZ(-75f, 0f);
            l.finish = new XZ(75f, 0f);
            l.startHeadingDeg = 90f;
            l.bronzeTime = 55f; l.silverTime = 40f; l.goldTime = 30f;

            LevelTerrain t = l.terrain;
            t.plateRadius = 24f;
            t.plateBlendRadius = 62f;
            t.rangeBearing = 105f;
            t.granite = 1.25f;
            t.solidTrees = true; // the forest is a hazard, not decoration
            t.masks.Add(Mask("ridge", 125f, 0.26f, 6f, -300f, -4f, -90f, 2f, 90f, 24f, 250f));
            t.masks.Add(Mask("ridge", 420f, 0.85f, -1250f, -560f, -350f, -640f, 450f, -560f, 1250f, -640f));
            t.lakes.Add(new LakeDef { x = -190f, z = 360f, radius = 150f, stretch = 1.35f, yawDeg = 12f, depth = 7f });
            t.lakes.Add(new LakeDef { x = 640f, z = 250f, radius = 170f, stretch = 1.25f, yawDeg = -28f, depth = 9f });
            t.lakes.Add(new LakeDef { x = 330f, z = -300f, radius = 62f, stretch = 1.2f, yawDeg = 40f, depth = 4f });
            return l;
        }

        private static LevelDefinition Slalom()
        {
            LevelDefinition l = RedFeather("02-gate-slalom", "Gate Slalom",
                "Weave the gates down an open park with the lake on your left. Clean lines, tight turns.", 2400f, 20260616);
            l.start = new XZ(0f, 0f);
            l.finish = new XZ(1050f, 0f);
            l.startHeadingDeg = 90f;
            l.bronzeTime = 98f; l.silverTime = 78f; l.goldTime = 62f;

            LevelTerrain t = l.terrain;
            t.maxHillHeight = 110f;
            t.rangeBearing = 80f;
            t.masks.Add(Mask("valley", 520f, 0.55f, -150f, 0f, 1200f, 0f));
            t.lakes.Add(new LakeDef { x = 520f, z = 255f, radius = 165f, stretch = 1.45f, yawDeg = 4f, depth = 8f });
            t.lakes.Add(new LakeDef { x = 830f, z = -330f, radius = 85f, stretch = 1.2f, yawDeg = 30f, depth = 5f });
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
            LevelDefinition l = RedFeather("03-under-the-bridge", "Under the Bridge",
                "Low under the fallen granite span, then thread the gap in the wall.", 2400f, 777);
            l.start = new XZ(0f, 0f);
            l.finish = new XZ(1000f, 0f);
            l.startHeadingDeg = 90f;
            l.bronzeTime = 80f; l.silverTime = 63f; l.goldTime = 50f;

            LevelTerrain t = l.terrain;
            t.maxHillHeight = 110f;
            t.rangeBearing = 95f;
            t.granite = 1.6f;
            t.masks.Add(Mask("valley", 300f, 0.6f, -120f, 0f, 1150f, 0f));
            // Shoulders that carry the ends of the span, and the ridge the wall grows out of.
            t.masks.Add(Mask("ridge", 175f, 0.54f, 300f, 42f, 312f, 150f, 290f, 420f));
            t.masks.Add(Mask("ridge", 175f, 0.54f, 300f, -42f, 286f, -150f, 310f, -420f));
            t.masks.Add(Mask("ridge", 190f, 0.50f, 650f, 120f, 668f, 480f));
            t.masks.Add(Mask("ridge", 190f, 0.50f, 650f, -120f, 634f, -480f));
            t.lakes.Add(new LakeDef { x = 480f, z = 215f, radius = 70f, stretch = 1.2f, yawDeg = 70f, depth = 5f });
            t.lakes.Add(new LakeDef { x = 900f, z = -260f, radius = 120f, stretch = 1.3f, yawDeg = -15f, depth = 7f });

            // A granite span 22 m up; the gate under it forces a low pass.
            l.obstacles.Add(new ObstacleDef { type = "box", x = 300f, z = 0f, baseHeight = 22f, height = 10f, width = 15f, depth = 150f, yawDeg = 3f });
            l.gates.Add(new GateDef { x = 300f, z = 0f, altitude = 9f, radius = 8f, yawDeg = 90f });

            // A fin of granite crosses the valley in stepped blocks, with one natural gap.
            float[,] blocks =
            {
                // z centre, depth, height, width, yaw
                { 30f, 22f, 44f, 20f, 6f }, { 52f, 26f, 63f, 24f, -4f }, { 79f, 32f, 52f, 21f, 5f }, { 110f, 36f, 71f, 26f, -3f }, { 146f, 40f, 58f, 24f, 4f },
                { -31f, 23f, 55f, 22f, -5f }, { -54f, 27f, 41f, 20f, 4f }, { -82f, 34f, 60f, 25f, -6f }, { -114f, 36f, 49f, 22f, 3f }, { -150f, 42f, 66f, 26f, -4f },
            };
            for (int i = 0; i < blocks.GetLength(0); i++)
                l.obstacles.Add(new ObstacleDef
                {
                    type = "box", x = 650f + (i % 3 - 1) * 2.5f, z = blocks[i, 0], depth = blocks[i, 1],
                    height = blocks[i, 2], width = blocks[i, 3], yawDeg = blocks[i, 4],
                });
            l.gates.Add(new GateDef { x = 650f, z = 0f, altitude = 20f, radius = 16f, yawDeg = 90f });
            return l;
        }

        private static LevelDefinition LongHaul()
        {
            LevelDefinition l = RedFeather("04-long-haul", "Long Haul",
                "Lake to lake across the high country, with the Mummy Range on the nose. No obstacles, just terrain and distance.", 8000f, 20260615);
            l.start = new XZ(0f, 0f);
            l.finish = new XZ(3500f, -3200f);
            l.startHeadingDeg = Heading(l.start, l.finish);
            l.bronzeTime = 155f; l.silverTime = 118f; l.goldTime = 92f;

            LevelTerrain t = l.terrain;
            t.heightResolution = 2049;
            t.maxHillHeight = 175f;
            t.ridgeBias = 0.2f;
            t.baseFrequency = 0.0004f;
            t.plateRadius = 45f;
            t.plateBlendRadius = 120f;
            t.surroundWidth = 800f;
            t.surroundHeight = 400f;
            t.surroundBlend = 600f;
            t.rangeBearing = l.startHeadingDeg + 8f;
            t.lakes.Add(new LakeDef { x = 330f, z = -90f, radius = 190f, stretch = 1.4f, yawDeg = -35f, depth = 9f });
            t.lakes.Add(new LakeDef { x = 1250f, z = -900f, radius = 280f, stretch = 1.3f, yawDeg = 20f, depth = 12f });
            t.lakes.Add(new LakeDef { x = 1900f, z = -2050f, radius = 210f, stretch = 1.2f, yawDeg = 60f, depth = 9f });
            t.lakes.Add(new LakeDef { x = 2750f, z = -2250f, radius = 320f, stretch = 1.5f, yawDeg = -40f, depth = 14f });
            t.lakes.Add(new LakeDef { x = 3250f, z = -3420f, radius = 150f, stretch = 1.2f, yawDeg = 10f, depth = 8f });
            t.lakes.Add(new LakeDef { x = -700f, z = 500f, radius = 230f, stretch = 1.3f, yawDeg = 15f, depth = 9f });
            for (int i = 1; i <= 3; i++)
            {
                float f = i / 4f;
                l.gates.Add(new GateDef
                {
                    x = Mathf.Lerp(l.start.x, l.finish.x, f),
                    z = Mathf.Lerp(l.start.z, l.finish.z, f),
                    altitude = 90f, radius = 45f, yawDeg = l.startHeadingDeg,
                });
            }
            return l;
        }
    }
}
