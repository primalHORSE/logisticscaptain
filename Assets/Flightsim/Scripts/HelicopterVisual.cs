using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Builds a lightweight helicopter from primitives (fuselage, boom, tail fin,
    /// main + tail rotors, skids) and spins the rotors from live FlightState rotor RPM.
    /// Also drives a subtle blur via rotor material transparency at high RPM.
    /// Attach to the helicopter root. Exposes mainRotor/tailRotor transforms that
    /// the flight model uses for thrust direction visuals (read-only for physics).
    /// </summary>
    public class HelicopterVisual : MonoBehaviour
    {
        [Header("Rotor spin")]
        public float rotorVisualSpeedScale = 1f; // slows blade for readability
        public bool spinVisuals = true;

        [Header("Rotor disc (blur)")]
        public GameObject mainRotorDisc;
        public Color discColor = new Color(0.6f, 0.6f, 0.6f, 0.0f);

        public Transform mainRotor { get; private set; }
        public Transform tailRotor { get; private set; }

        private FlightState state;
        private Material[] discMats;
        private float spinAngle;
        private float tailSpinAngle;

        private void Awake()
        {
            state = GetComponent<FlightState>() ?? FlightState.Instance;
            if (state == null) state = gameObject.AddComponent<FlightState>();
            BuildHeli();
            WireState();
        }

        private void WireState()
        {
            if (state == null) state = FindFirstObjectByType<FlightState>();
            if (state != null)
            {
                state.craftRoot = transform;
                state.mainRotor = mainRotor;
                state.tailRotor = tailRotor;
            }
        }

        private void BuildHeli()
        {
            Color body = new Color(0.15f, 0.35f, 0.75f);
            Color dark = new Color(0.12f, 0.12f, 0.13f);

            // Cabin
            GameObject cabin = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            cabin.name = "Cabin";
            parentTo(cabin);
            cabin.transform.localScale = new Vector3(1.6f, 1.5f, 3.0f);
            cabin.transform.localPosition = new Vector3(0f, 0f, 0.4f);
            SetColor(cabin, body);
            Destroy(cabin.GetComponent<Collider>());

            // Tail boom
            GameObject boom = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            boom.name = "Boom";
            parentTo(boom);
            boom.transform.localPosition = new Vector3(0f, 0.15f, -2.4f);
            boom.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            boom.transform.localScale = new Vector3(0.35f, 2.2f, 0.35f);
            SetColor(boom, body);
            Destroy(boom.GetComponent<Collider>());

            // Vertical fin + tail rotor mount
            GameObject fin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fin.name = "Fin";
            parentTo(fin);
            fin.transform.localPosition = new Vector3(0f, 0.6f, -4.4f);
            fin.transform.localScale = new Vector3(0.15f, 1.4f, 0.7f);
            SetColor(fin, body);
            Destroy(fin.GetComponent<Collider>());

            // Skids (two rails + struts)
            BuildSkid(-0.9f, dark);
            BuildSkid(0.9f, dark);

            // Main rotor mast + blades
            GameObject mastHolder = new GameObject("MainRotorHub");
            parentTo(mastHolder);
            mastHolder.transform.localPosition = new Vector3(0f, 0.95f, 0.4f);
            mainRotor = mastHolder.transform;
            BuildRotorBlades(mainRotor, 5.15f, 4, dark);

            // Tail rotor (spins on local X)
            GameObject tailHolder = new GameObject("TailRotorHub");
            parentTo(tailHolder);
            tailHolder.transform.localPosition = new Vector3(0.12f, 0.6f, -4.5f);
            tailRotor = tailHolder.transform;
            BuildRotorBlades(tailRotor, 0.9f, 2, dark, onXAxis: true);

            // Optional spin-blur disc (add a Quad that fades in with RPM)
            if (mainRotorDisc == null)
            {
                var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "RotorDisc";
                parentTo(disc);
                disc.transform.localPosition = mainRotor.localPosition;
                disc.transform.localScale = new Vector3(5.15f * 2f, 0.02f, 5.15f * 2f);
                var shader = Shader.Find("HDRP/Lit") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                var dm = disc.GetComponent<MeshRenderer>().sharedMaterial = shader != null ? new Material(shader) : null;
                dm.color = discColor;
                discMats = new[] { dm };
                Destroy(disc.GetComponent<Collider>());
                mainRotorDisc = disc;
            }
        }

        private void BuildSkid(float xOff, Color c)
        {
            GameObject rail = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rail.name = "Skid";
            parentTo(rail);
            rail.transform.localPosition = new Vector3(xOff, -0.9f, 0.2f);
            rail.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            rail.transform.localScale = new Vector3(0.07f, 1.6f, 0.07f);
            SetColor(rail, c);
            Destroy(rail.GetComponent<Collider>());

            for (float z = -0.8f; z <= 0.8f; z += 1.6f)
            {
                GameObject strut = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                strut.name = "Strut";
                parentTo(strut);
                strut.transform.localPosition = new Vector3(xOff * 0.6f, -0.45f, z);
                strut.transform.localScale = new Vector3(0.05f, 0.5f, 0.05f);
                SetColor(strut, c);
                Destroy(strut.GetComponent<Collider>());
            }
        }

        private void BuildRotorBlades(Transform hub, float length, int count, Color c, bool onXAxis = false)
        {
            for (int i = 0; i < count; i++)
            {
                GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
                blade.name = "Blade";
                blade.transform.parent = hub;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.Euler(0f, (360f / count) * i, 0f);
                blade.transform.localScale = new Vector3(0.18f, 0.05f, length * 2f);
                // offset half the blade forward so it looks like it extends from hub
                blade.transform.localPosition = (onXAxis ? Vector3.right : Vector3.forward) * (length * 0.5f);
                SetColor(blade, c);
                Destroy(blade.GetComponent<Collider>());
            }
        }

        private void parentTo(GameObject go) => go.transform.parent = transform;

        private void SetColor(GameObject go, Color c)
        {
            var r = go.GetComponent<MeshRenderer>();
            var shader = Shader.Find("HDRP/Lit") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material m = shader != null ? new Material(shader) : null;
            if (m == null) return;
            m.color = c;
            r.sharedMaterial = m;
        }

        private void Update()
        {
            KickWatch.Probe("HV.Update");
            if (!spinVisuals) return;
            float rpm = state != null ? state.rotorRPM : 0f;
            float nominal = state != null && state.config != null ? state.config.rotorRPMNominal : 390f;
            float radPerSec = rpm * Mathf.Deg2Rad * 6f; // *6 to visually slow blades

            spinAngle += radPerSec * Time.unscaledDeltaTime * rotorVisualSpeedScale;
            if (mainRotor != null) mainRotor.localRotation = Quaternion.Euler(0f, spinAngle, 0f);

            tailSpinAngle += radPerSec * 4.5f * Time.unscaledDeltaTime * rotorVisualSpeedScale;
            if (tailRotor != null) tailRotor.localRotation = Quaternion.Euler(tailSpinAngle, 0f, 0f);

            // Fade in the blur disc as RPM approaches nominal.
            if (mainRotorDisc != null && discMats != null && discMats.Length > 0)
            {
                float t = Mathf.Clamp01(rpm / Mathf.Max(1f, nominal));
                Color c = discMats[0].color; c.a = t * 0.35f; discMats[0].color = c;
                mainRotorDisc.transform.localPosition = mainRotor != null ? mainRotor.localPosition : mainRotorDisc.transform.localPosition;
            }
        }
    }
}