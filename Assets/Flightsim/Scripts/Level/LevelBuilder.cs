using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>Creates the visible parts of a level (pads, gates, obstacles) and registers obstacle collision.</summary>
    public static class LevelBuilder
    {
        private static readonly Color ObstacleColor = new Color(0.95f, 0.45f, 0.1f);

        public static float GroundAt(float x, float z)
        {
            return TerrainSampler.Instance != null ? TerrainSampler.Instance.SampleHeight(x, z) : 0f;
        }

        /// <summary>A flat disc on the ground, optionally with a tall beacon column to spot it from far away.</summary>
        public static Transform CreatePad(string padName, XZ at, float radius, Color color, float beaconHeight, Transform parent)
        {
            float groundY = GroundAt(at.x, at.z);

            GameObject pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = padName;
            pad.transform.SetParent(parent, false);
            pad.transform.position = new Vector3(at.x, groundY + 0.02f, at.z);
            pad.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            Style(pad, color, false);

            if (beaconHeight > 0f)
            {
                GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                beacon.name = padName + "_Beacon";
                beacon.transform.SetParent(parent, false);
                // Starts above rotor height so it cannot be mistaken for an obstacle on the pad.
                beacon.transform.position = new Vector3(at.x, groundY + 30f + beaconHeight * 0.5f, at.z);
                beacon.transform.localScale = new Vector3(8f, beaconHeight * 0.5f, 8f);
                Style(beacon, color, true);
            }
            return pad.transform;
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
                    case "pylon":
                    {
                        ObstacleWorld.AddCylinder(o.x, o.z, o.radius, collisionBottom, y1);
                        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        go.name = "Pylon_" + i;
                        go.transform.SetParent(parent, false);
                        go.transform.position = new Vector3(o.x, visualCentreY, o.z);
                        go.transform.localScale = new Vector3(o.radius * 2f, visualHeight * 0.5f, o.radius * 2f);
                        Style(go, ObstacleColor, false);
                        break;
                    }
                    case "box":
                    {
                        ObstacleWorld.AddBox(o.x, o.z, o.width, o.depth, o.yawDeg, collisionBottom, y1);
                        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        go.name = "Box_" + i;
                        go.transform.SetParent(parent, false);
                        go.transform.SetPositionAndRotation(new Vector3(o.x, visualCentreY, o.z), Quaternion.Euler(0f, o.yawDeg, 0f));
                        go.transform.localScale = new Vector3(o.width, visualHeight, o.depth);
                        Style(go, ObstacleColor, false);
                        break;
                    }
                }
            }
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
