using UnityEngine;

namespace LogisticCaptain
{
    public enum GateState { Pending, Next, Passed }

    /// <summary>
    /// A checkpoint, drawn as a giant horseshoe: thick at the toe, tapering to the
    /// heels, with nail heads and a pH emblem on top. It has no collision. The test is
    /// whether the craft's path between two ticks crosses the full disc, so the open
    /// heel counts too.
    /// </summary>
    public class GateMarker : MonoBehaviour
    {
        private const int Segments = 40;
        private const float OpeningDeg = 76f;   // gap between the heels, at the bottom

        private static readonly Color PendingColor = new Color(0.97f, 0.96f, 0.94f); // bright, to stand out against the forest
        private static readonly Color NextColor = Brand.Turquoise;
        private static readonly Color PassedColor = new Color(0.30f, 0.24f, 0.18f);

        public Vector3 Center { get; private set; }
        public Vector3 Normal { get; private set; }
        public float Radius { get; private set; }
        public int Index { get; private set; }

        private Material material, nailMaterial;

        public void Setup(GateDef def, Vector3 center, int index)
        {
            Center = center;
            Radius = def.radius;
            Index = index;
            Quaternion facing = Quaternion.Euler(0f, def.yawDeg, 0f);
            Normal = facing * Vector3.forward;

            transform.SetPositionAndRotation(center, facing);
            material = MaterialUtil.Create(PendingColor, true);

            nailMaterial = MaterialUtil.Create(Brand.NearBlack, true);
            Part("Horseshoe", HorseshoeMesh(Radius), material, Vector3.zero, Vector3.one);

            // Three nail heads down each branch, showing on both faces.
            float web = WebWidth(Radius, 0f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int k = 0; k < 3; k++)
                {
                    float a = (90f + side * (38f + k * 24f)) * Mathf.Deg2Rad;
                    GameObject nail = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    nail.name = "Nail";
                    Collider c = nail.GetComponent<Collider>();
                    if (c != null) Destroy(c);
                    nail.transform.SetParent(transform, false);
                    nail.transform.localPosition = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (Radius + web * 0.4f);
                    nail.transform.localRotation = Quaternion.Euler(0f, 0f, a * Mathf.Rad2Deg);
                    nail.transform.localScale = new Vector3(web * 0.22f, web * 0.42f, web * 0.72f);
                    var nailRenderer = nail.GetComponent<MeshRenderer>();
                    nailRenderer.sharedMaterial = nailMaterial;
                    nailRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            // The emblem rides above the toe, readable from both directions.
            float size = Mathf.Max(3f, Radius * 0.42f);
            Vector3 top = new Vector3(0f, Radius + web + size * 0.62f, 0f);
            Part("Emblem", BrandMark.CreateMesh(), material, top, Vector3.one * size);
            Part("EmblemBack", BrandMark.CreateMesh(), material, top, Vector3.one * size).localRotation = Quaternion.Euler(0f, 180f, 0f);
        }

        private Transform Part(string partName, Mesh mesh, Material mat, Vector3 localPos, Vector3 scale)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        /// <summary>Radial width of the shoe; t is 0 at the toe and 1 at the heels.</summary>
        private static float WebWidth(float radius, float t) => Mathf.Max(0.9f, radius * 0.13f) * Mathf.Lerp(1f, 0.62f, t * t);

        /// <summary>
        /// A flat bar bent into a shoe. The inner edge follows the scoring radius, so
        /// anything that clears the metal scores.
        /// </summary>
        private static Mesh HorseshoeMesh(float radius)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            float halfSweep = 180f - OpeningDeg * 0.5f;
            float halfDepth = WebWidth(radius, 0f) * 0.3f;

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) // clockwise seen from outside
            {
                int n = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                tris.Add(n); tris.Add(n + 1); tris.Add(n + 2);
                tris.Add(n); tris.Add(n + 2); tris.Add(n + 3);
            }

            Vector3 P(float t, bool outer, float z)
            {
                float a = (90f - halfSweep * t) * Mathf.Deg2Rad; // t: -1 left heel, 0 toe, +1 right heel
                float r = radius + (outer ? WebWidth(radius, Mathf.Abs(t)) : 0f);
                return new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, z);
            }

            for (int i = 0; i < Segments; i++)
            {
                float t0 = -1f + 2f * i / Segments, t1 = -1f + 2f * (i + 1) / Segments;
                Quad(P(t0, false, -halfDepth), P(t0, true, -halfDepth), P(t1, true, -halfDepth), P(t1, false, -halfDepth)); // front
                Quad(P(t1, false, halfDepth), P(t1, true, halfDepth), P(t0, true, halfDepth), P(t0, false, halfDepth));     // back
                Quad(P(t0, true, -halfDepth), P(t0, true, halfDepth), P(t1, true, halfDepth), P(t1, true, -halfDepth));     // outer rim
                Quad(P(t1, false, -halfDepth), P(t1, false, halfDepth), P(t0, false, halfDepth), P(t0, false, -halfDepth)); // inner rim
            }
            Quad(P(-1f, false, halfDepth), P(-1f, true, halfDepth), P(-1f, true, -halfDepth), P(-1f, false, -halfDepth));
            Quad(P(1f, false, -halfDepth), P(1f, true, -halfDepth), P(1f, true, halfDepth), P(1f, false, halfDepth));

            var mesh = new Mesh { name = "Horseshoe" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public void SetState(GateState state)
        {
            switch (state)
            {
                case GateState.Next: MaterialUtil.SetColor(material, NextColor); break;
                case GateState.Passed: MaterialUtil.SetColor(material, PassedColor); break;
                default: MaterialUtil.SetColor(material, PendingColor); break;
            }
        }

        /// <summary>
        /// True when the segment a to b crosses the ring's disc (either direction).
        /// <paramref name="fraction"/> says how far along the segment, for exact split times.
        /// </summary>
        public bool Crossed(Vector3 a, Vector3 b, out float fraction)
        {
            fraction = 0f;
            float da = Vector3.Dot(a - Center, Normal);
            float db = Vector3.Dot(b - Center, Normal);
            if ((da < 0f) == (db < 0f)) return false; // same side: no crossing
            fraction = da / (da - db);
            Vector3 hit = a + (b - a) * fraction;
            return (hit - Center).sqrMagnitude <= Radius * Radius;
        }
    }
}
