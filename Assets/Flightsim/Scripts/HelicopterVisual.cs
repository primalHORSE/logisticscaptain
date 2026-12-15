using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Builds a simple helicopter from primitives (cabin, tail boom, fin, stabilizer,
    /// skids, main and tail rotors) and animates the rotors from the live flight
    /// state. Geometry is laid out around the centre of gravity at the local origin
    /// and matches the dimensions in <see cref="HelicopterConfig"/>: hub height,
    /// rotor radius, tail arm and skid positions.
    /// </summary>
    public class HelicopterVisual : MonoBehaviour
    {
        [Header("Rotor animation")]
        [Tooltip("Blade spin at flight RPM, in degrees per second. Kept well below the real rate so the blades stay readable instead of strobing.")]
        public float rotorVisualDegPerSec = 1100f;
        public bool spinVisuals = true;

        [Header("Colours")]
        public Color bodyColor = new Color(0.15f, 0.35f, 0.75f);
        public Color trimColor = new Color(0.12f, 0.12f, 0.13f);
        public Color glassColor = new Color(0.05f, 0.08f, 0.12f);

        public Transform mainRotor { get; private set; }
        public Transform tailRotor { get; private set; }

        private FlightState state;
        private Material bodyMat, trimMat, glassMat;
        private float spinAngle;
        private float tailSpinAngle;

        private void Awake()
        {
            state = GetComponent<FlightState>();
            if (state == null) state = FindFirstObjectByType<FlightState>();
            if (state == null) state = gameObject.AddComponent<FlightState>();

            BuildHeli(state.config);

            state.craftRoot = transform;
            state.mainRotor = mainRotor;
            state.tailRotor = tailRotor;
        }

        private void BuildHeli(HelicopterConfig cfg)
        {
            bodyMat = MaterialUtil.Create(bodyColor);
            trimMat = MaterialUtil.Create(trimColor);
            glassMat = MaterialUtil.Create(glassColor);

            float tail = cfg.tailArm;
            float skidX = Mathf.Abs(cfg.gearPoints.Length > 0 ? cfg.gearPoints[0].x : 1.05f);
            float skidY = -cfg.gearHeight + 0.04f; // rail centre; its underside sits on the ground when parked

            // Cabin and nose glazing
            Part(PrimitiveType.Sphere, "Cabin", new Vector3(0f, -0.05f, 0.3f), Vector3.zero, new Vector3(1.8f, 1.7f, 4.2f), bodyMat);
            Part(PrimitiveType.Sphere, "Canopy", new Vector3(0f, 0.12f, 1.05f), Vector3.zero, new Vector3(1.6f, 1.25f, 2.6f), glassMat);
            // Engine cowling under the rotor
            Part(PrimitiveType.Cube, "Cowling", new Vector3(0f, 0.72f, -0.5f), Vector3.zero, new Vector3(1.0f, 0.5f, 2.4f), bodyMat);

            // Tail boom from the back of the cabin to the tail rotor (cylinder axis laid along Z)
            float boomStart = -1.4f;
            float boomLen = tail - 1.4f;
            Part(PrimitiveType.Cylinder, "Boom", new Vector3(0f, 0.25f, boomStart - boomLen * 0.5f), new Vector3(90f, 0f, 0f),
                 new Vector3(0.32f, boomLen * 0.5f, 0.32f), bodyMat);
            Part(PrimitiveType.Cube, "Fin", new Vector3(0f, 0.75f, -tail), new Vector3(-20f, 0f, 0f), new Vector3(0.1f, 1.7f, 0.7f), bodyMat);
            Part(PrimitiveType.Cube, "Stabilizer", new Vector3(0f, 0.25f, -cfg.stabilizerArm), Vector3.zero, new Vector3(2.2f, 0.06f, 0.5f), bodyMat);

            // Skids: two rails with two struts each
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * skidX;
                Part(PrimitiveType.Cylinder, "Skid", new Vector3(x, skidY, 0.2f), new Vector3(90f, 0f, 0f), new Vector3(0.08f, 1.7f, 0.08f), trimMat);
                for (int k = 0; k < 2; k++)
                {
                    float z = k == 0 ? -0.8f : 1.2f;
                    // Strut leans from the cabin belly out to the rail.
                    Vector3 top = new Vector3(side * 0.55f, -0.6f, z);
                    Vector3 bottom = new Vector3(x, skidY, z);
                    Strut("Strut", top, bottom, 0.06f, trimMat);
                }
            }

            // Main rotor: mast, hub and four blades
            Part(PrimitiveType.Cylinder, "Mast", new Vector3(0f, (cfg.hubHeight + 0.9f) * 0.5f, 0f), Vector3.zero,
                 new Vector3(0.14f, (cfg.hubHeight - 0.9f) * 0.5f + 0.05f, 0.14f), trimMat);
            mainRotor = new GameObject("MainRotorHub").transform;
            mainRotor.SetParent(transform, false);
            mainRotor.localPosition = new Vector3(0f, cfg.hubHeight, 0f);
            BuildBlades(mainRotor, cfg.rotorRadius, 4, 0.32f, false);

            // Tail rotor on the left of the fin, spinning about the body X axis
            tailRotor = new GameObject("TailRotorHub").transform;
            tailRotor.SetParent(transform, false);
            tailRotor.localPosition = new Vector3(-0.22f, 0.6f, -tail);
            BuildBlades(tailRotor, 0.95f, 2, 0.16f, true);
        }

        private Transform Part(PrimitiveType type, string partName, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c); // visuals only; ground contact is handled by the flight model
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go.transform;
        }

        /// <summary>A thin cylinder between two local points.</summary>
        private void Strut(string partName, Vector3 from, Vector3 to, float diameter, Material mat)
        {
            Transform t = Part(PrimitiveType.Cylinder, partName, (from + to) * 0.5f, Vector3.zero,
                               new Vector3(diameter, (to - from).magnitude * 0.5f, diameter), mat);
            t.localRotation = Quaternion.FromToRotation(Vector3.up, (to - from).normalized);
        }

        /// <summary>
        /// Blades radiating from the hub. Main rotor blades lie in the hub's XZ plane
        /// (hub spins about Y); tail rotor blades lie in its YZ plane (hub spins about X).
        /// </summary>
        private void BuildBlades(Transform hub, float radius, int count, float chord, bool tailRotorLayout)
        {
            for (int i = 0; i < count; i++)
            {
                float angle = 360f / count * i;
                Quaternion q = tailRotorLayout ? Quaternion.Euler(angle, 0f, 0f) : Quaternion.Euler(0f, angle, 0f);

                GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
                blade.name = "Blade";
                Collider c = blade.GetComponent<Collider>();
                if (c != null) Destroy(c);
                blade.transform.SetParent(hub, false);
                blade.transform.localRotation = q;
                blade.transform.localPosition = q * Vector3.forward * (radius * 0.5f); // root at the hub, tip at the radius
                blade.transform.localScale = tailRotorLayout
                    ? new Vector3(0.03f, chord, radius)
                    : new Vector3(chord, 0.04f, radius);
                if (trimMat != null) blade.GetComponent<MeshRenderer>().sharedMaterial = trimMat;
            }
        }

        private void Update()
        {
            if (!spinVisuals || state == null) return;

            float rpmFrac = Mathf.Clamp(state.rotorRPMFraction, 0f, 1.3f);
            float step = rpmFrac * rotorVisualDegPerSec * Time.deltaTime;

            spinAngle = Mathf.Repeat(spinAngle + step, 360f);
            if (mainRotor != null)
            {
                // Tilt the disk with the cyclic, then spin the blades inside it.
                // (+Z rotation banks left in Unity, hence the minus sign on roll.)
                Quaternion tilt = Quaternion.Euler(state.diskPitchDeg, 0f, -state.diskRollDeg);
                mainRotor.localRotation = tilt * Quaternion.Euler(0f, spinAngle, 0f);
            }

            tailSpinAngle = Mathf.Repeat(tailSpinAngle + step * 2.5f, 360f);
            if (tailRotor != null) tailRotor.localRotation = Quaternion.Euler(tailSpinAngle, 0f, 0f);
        }
    }
}
