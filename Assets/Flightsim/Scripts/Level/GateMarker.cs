using UnityEngine;

namespace LogisticCaptain
{
    public enum GateState { Pending, Next, Passed }

    /// <summary>
    /// A checkpoint ring. Drawn from a ring of cubes (no collision: the craft only
    /// has to pass through it), and tested by checking whether the craft's path
    /// between two frames crosses the ring's disc.
    /// </summary>
    public class GateMarker : MonoBehaviour
    {
        private const int Segments = 28;

        private static readonly Color PendingColor = new Color(0.55f, 0.8f, 1f);
        private static readonly Color NextColor = new Color(1f, 0.85f, 0.1f);
        private static readonly Color PassedColor = new Color(0.2f, 0.5f, 0.25f);

        public Vector3 Center { get; private set; }
        public Vector3 Normal { get; private set; }
        public float Radius { get; private set; }
        public int Index { get; private set; }

        private Material material;

        public void Setup(GateDef def, Vector3 center, int index)
        {
            Center = center;
            Radius = def.radius;
            Index = index;
            Quaternion facing = Quaternion.Euler(0f, def.yawDeg, 0f);
            Normal = facing * Vector3.forward;

            transform.SetPositionAndRotation(center, facing);
            material = MaterialUtil.Create(PendingColor, true);

            float thickness = Mathf.Max(0.6f, Radius * 0.06f);
            float arc = 2f * Mathf.PI * Radius / Segments * 1.08f;
            for (int i = 0; i < Segments; i++)
            {
                float angle = 360f / Segments * i;
                float rad = angle * Mathf.Deg2Rad;
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = "Seg";
                Collider c = seg.GetComponent<Collider>();
                if (c != null) Destroy(c);
                seg.transform.SetParent(transform, false);
                seg.transform.localPosition = new Vector3(Mathf.Cos(rad) * Radius, Mathf.Sin(rad) * Radius, 0f);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, angle + 90f);
                seg.transform.localScale = new Vector3(thickness, arc, thickness);
                var renderer = seg.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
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

        /// <summary>True when the segment a to b crosses the ring's disc (either direction).</summary>
        public bool Crossed(Vector3 a, Vector3 b)
        {
            float da = Vector3.Dot(a - Center, Normal);
            float db = Vector3.Dot(b - Center, Normal);
            if ((da < 0f) == (db < 0f)) return false; // same side: no crossing
            float t = da / (da - db);
            Vector3 hit = a + (b - a) * t;
            return (hit - Center).sqrMagnitude <= Radius * Radius;
        }
    }
}
