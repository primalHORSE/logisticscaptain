using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>Creates the visible parts of a level (pads, gates, obstacles) and registers obstacle collision.</summary>
    public static class LevelBuilder
    {
        private static readonly Color ObstacleColor = new Color(0.44f, 0.40f, 0.36f);

        // Helipad paint: white markings, safety-yellow rim, dark asphalt.
        private static readonly Color PadAsphalt = new Color(0.16f, 0.16f, 0.17f);
        private static readonly Color PadWhite = new Color(0.92f, 0.92f, 0.90f);
        private static readonly Color PadYellow = new Color(0.95f, 0.78f, 0.12f);

        public static float GroundAt(float x, float z)
        {
            return TerrainSampler.Instance != null ? TerrainSampler.Instance.SampleHeight(x, z) : 0f;
        }

        /// <summary>
        /// A helipad on the ground: a thin asphalt disc with a painted safety-yellow
        /// rim and a white "H" with touchdown-circle dots — no beacon column, the
        /// pads are found by HUD navigation instead. The level's pad colour tints
        /// the dots so start and destination pads stay tellable apart.
        /// </summary>
        public static Transform CreatePad(string padName, XZ at, float radius, Color padTint, Transform parent)
        {
            float groundY = GroundAt(at.x, at.z);

            GameObject pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = padName;
            pad.transform.SetParent(parent, false);
            pad.transform.position = new Vector3(at.x, groundY + 0.02f, at.z);
            pad.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            Style(pad, PadAsphalt, false);

            float y = groundY + 0.05f; // just above the asphalt so the paint never z-fights

            // Safety-yellow rim near the edge.
            GameObject rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rim.name = padName + "_Rim";
            rim.transform.SetParent(parent, false);
            rim.transform.position = new Vector3(at.x, y, at.z);
            rim.transform.localScale = new Vector3(radius * 1.76f, 0.005f, radius * 1.76f);
            Style(rim, PadYellow, false);

            // Inner asphalt so the rim reads as a painted ring, not a full disc.
            GameObject inner = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            inner.name = padName + "_Inner";
            inner.transform.SetParent(parent, false);
            inner.transform.position = new Vector3(at.x, y + 0.005f, at.z);
            inner.transform.localScale = new Vector3(radius * 1.56f, 0.005f, radius * 1.56f);
            Style(inner, PadAsphalt, false);

            float paintY = y + 0.01f;
            float bar = radius * 0.16f;          // width of the H strokes
            float hHalf = radius * 0.42f;        // half distance between the vertical bars
            float hLen = radius * 0.84f;         // length of the vertical bars / crossbar

            AddPaintBox(parent, at, "H_Left",  at.x - hHalf, paintY, bar, hLen);
            AddPaintBox(parent, at, "H_Right", at.x + hHalf, paintY, bar, hLen);
            AddPaintBox(parent, at, "H_Cross", at.x,         paintY, hHalf * 2f - bar, bar);

            // Touchdown-circle dots around the paint.
            const int dots = 8;
            for (int i = 0; i < dots; i++)
            {
                float a = 2f * Mathf.PI * i / dots;
                float r = radius * 0.66f;
                GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                dot.name = padName + "_Dot" + i;
                dot.transform.SetParent(parent, false);
                dot.transform.position = new Vector3(at.x + Mathf.Cos(a) * r, paintY, at.z + Mathf.Sin(a) * r);
                dot.transform.localScale = new Vector3(radius * 0.09f, 0.005f, radius * 0.09f);
                Style(dot, padTint, false);
            }
            return pad.transform;
        }

        private static void AddPaintBox(Transform parent, XZ at, string name, float cx, float cy, float widthX, float lengthZ)
        {
            GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name;
            bar.transform.SetParent(parent, false);
            bar.transform.position = new Vector3(cx, cy, at.z);
            bar.transform.localScale = new Vector3(widthX, 0.008f, lengthZ);
            Style(bar, PadWhite, false);
        }

        public static GateMarker CreateGate(GateDef def, int index, Transform parent)
        {
            var go = new GameObject("Gate_" + (index + 1));
            go.transform.SetParent(parent, false);
            var marker = go.AddComponent<GateMarker>();
            float y = GroundAt(def.x, def.z) + def.altitude;
            marker.Setup(def, new Vector3(def.x, y, def.z), index);
            return marker;
        }

        public static void BuildObstacles(LevelDefinition level, Transform parent)
        {
            ObstacleWorld.Clear();
            for (int i = 0; i < level.obstacles.Count; i++)
            {
                ObstacleDef o = level.obstacles[i];
                float groundY = GroundAt(o.x, o.z);
                float y0 = groundY + o.baseHeight;
                float y1 = y0 + o.height;
                // Ground-standing shapes extend below the surface so slopes leave no gap.
                float visualBottom = o.baseHeight <= 0f ? y0 - 3f : y0;
                float collisionBottom = o.baseHeight <= 0f ? y0 - 50f : y0;
                float visualHeight = y1 - visualBottom;
                float visualCentreY = visualBottom + visualHeight * 0.5f;

                switch ((o.type ?? "").ToLowerInvariant())
                {
                    // "pylon" is kept for older level files but no longer drawn:
                    // free-standing pillars read as artificial. Collision remains
                    // for hand-made levels that still reference them.
                    case "box":
                    {
                        ObstacleWorld.AddBox(o.x, o.z, o.width, o.depth, o.yawDeg, collisionBottom, y1);
                        // A rock outcrop: a cube in weathered stone grey, sunk into
                        // the slope so it reads as natural terrain.
                        float taper = 0.86f;
                        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        go.name = "Rock_" + i;
                        go.transform.SetParent(parent, false);
                        go.transform.SetPositionAndRotation(new Vector3(o.x, visualCentreY, o.z), Quaternion.Euler(0f, o.yawDeg, 0f));
                        go.transform.localScale = new Vector3(o.width * taper, visualHeight, o.depth * taper);
                        Style(go, ObstacleColor, false);
                        break;
                    }
                }
            }
        }

        /// <summary>Scatters forest and boulders across the built terrain, as level scenery.</summary>
        public static void SpawnScatter(LevelDefinition level)
        {
            TerrainSampler sampler = TerrainSampler.Instance;
            TerrainGenerator generator = TerrainGenerator.Instance;
            if (sampler == null || generator == null) return;

            ScatterForest forest = Object.FindFirstObjectByType<ScatterForest>();
            if (forest == null)
            {
                var go = new GameObject("ScatterForest");
                forest = go.AddComponent<ScatterForest>();
            }
            forest.Build(sampler, generator.terrainSize, level.terrain.noiseSeed,
                level.terrain.plateHeight, level.terrain.plateBlendRadius,
                level.start.ToVector2(), level.finish.ToVector2(),
                level.gates, level.obstacles, level.terrain.treeLine, level.terrain.solidTrees);
        }

        private static void Style(GameObject go, Color color, bool unlit)
        {
            Collider c = go.GetComponent<Collider>();
            if (c != null) Object.Destroy(c); // visual only; collision is analytic
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer == null) return;
            Material mat = MaterialUtil.Create(color, unlit);
            if (mat != null) renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = unlit ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
        }
    }
}
