using UnityEngine;
using LogisticCaptain.Graphics;

namespace LogisticCaptain
{
    /// <summary>
    /// Builds the helicopter: a lathed fuselage and canopy, tapered tail boom and
    /// fin mesh, airfoil-section rotor blades with warning-band skins, skid gear,
    /// painted panel-lined materials, transparent glazing and emissive navigation
    /// lights. Geometry is laid out around the centre of gravity at the local
    /// origin and matches the dimensions in <see cref="HelicopterConfig"/>.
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

        /// <summary>RPM fraction driving the blades when this visual is a recorded ghost.</summary>
        public float ghostRotorFraction { get; set; }
        /// <summary>Disk attitude (degrees) driving the blade hub when this visual is a recorded ghost.</summary>
        public float ghostDiskPitch { get; set; }
        public float ghostDiskRoll { get; set; }

        private static bool spawningGhost;
        private bool isGhost;
        private FlightState state;
        private Material bodyMat, trimMat, glassMat, bladeMat, strobeMat;
        private Light strobeLight;
        private float spinAngle;
        private float tailSpinAngle;

        /// <summary>Spawns an unbound copy driven by recorded ghost data instead of the live flight state.</summary>
        public static HelicopterVisual CreateGhost(HelicopterConfig cfg)
        {
            var go = new GameObject("Ghost Helicopter");
            spawningGhost = true;
            var visual = go.AddComponent<HelicopterVisual>();
            spawningGhost = false;
            go.SetActive(false);
            return visual;
        }

        private void Awake()
        {
            isGhost = spawningGhost;
            if (isGhost)
            {
                // A ghost is dressed in translucent cyan so it reads as a replay.
                bodyColor = new Color(0.35f, 0.8f, 1f);
                glassColor = new Color(0.2f, 0.5f, 0.7f);
                spinVisuals = true;
            }
            state = GetComponent<FlightState>();
            if (state == null) state = FindFirstObjectByType<FlightState>();
            if (state == null && !isGhost) state = gameObject.AddComponent<FlightState>();

            bodyMat = HeliMaterials.CreatePaint(bodyColor, ProceduralTextures.PaintSkin(bodyColor, 2048), ProceduralTextures.SkinNormal(2048));
            trimMat = HeliMaterials.CreatePaint(trimColor, null, ProceduralTextures.SkinNormal(1024, 8, 3));
            glassMat = HeliMaterials.CreateGlass(glassColor);
            bladeMat = HeliMaterials.CreateBlades(ProceduralTextures.BladeSkin(new Color(0.1f, 0.1f, 0.11f)));
            strobeMat = HeliMaterials.CreateEmissive(new Color(12f, 12f, 12f));
            var navRed = HeliMaterials.CreateEmissive(new Color(9f, 0.15f, 0.15f));
            var navGreen = HeliMaterials.CreateEmissive(new Color(0.15f, 9f, 0.3f));
            var navWhite = HeliMaterials.CreateEmissive(new Color(9f, 9f, 8f));

            HelicopterConfig cfg = null;
            if (state != null) cfg = state.config;
            BuildHeli(cfg ?? new HelicopterConfig(), navRed, navGreen, navWhite);

            if (!isGhost && state != null)
            {
                state.craftRoot = transform;
                state.mainRotor = mainRotor;
                state.tailRotor = tailRotor;
            }
        }

        private void BuildHeli(HelicopterConfig cfg, Material navRed, Material navGreen, Material navWhite)
        {
            float tail = cfg.tailArm;
            float skidX = Mathf.Abs(cfg.gearPoints.Length > 0 ? cfg.gearPoints[0].x : 1.05f);
            float skidY = -cfg.gearHeight + 0.04f; // rail centre; its underside sits on the ground when parked

            // Fuselage and glazing
            AddMesh("Fuselage", HeliMeshes.Fuselage(), new Vector3(0f, -0.05f, 0.15f), Quaternion.identity, Vector3.one, bodyMat);
            AddMesh("Canopy", HeliMeshes.Canopy(), new Vector3(0f, 0.1f, 0.8f), Quaternion.identity, Vector3.one, glassMat);

            // Engine deck, exhaust and intake
            Part(PrimitiveType.Cube, "Cowling", new Vector3(0f, 0.74f, -0.45f), Vector3.zero, new Vector3(0.92f, 0.42f, 2.1f), trimMat);
            Part(PrimitiveType.Cylinder, "Exhaust", new Vector3(0.3f, 0.62f, -1.5f), new Vector3(75f, 0f, 0f), new Vector3(0.09f, 0.35f, 0.09f), trimMat);
            Part(PrimitiveType.Cylinder, "Intake", new Vector3(0f, 0.94f, 0.35f), new Vector3(90f, 0f, 0f), new Vector3(0.16f, 0.3f, 0.16f), trimMat);

            // Tapered tail boom, fin and stabilizer with endplate fences
            float boomStart = -1.2f;
            float boomLen = tail - 1.2f;
            AddMesh("Boom", HeliMeshes.TaperedTube(0.4f, 0.15f, boomLen, 24), new Vector3(0f, 0.28f, boomStart - boomLen), Quaternion.identity, Vector3.one, bodyMat);
            AddMesh("Fin", HeliMeshes.Fin(), new Vector3(0f, 0.3f, -tail - 0.05f), Quaternion.Euler(-12f, 0f, 0f), Vector3.one, bodyMat);
            Part(PrimitiveType.Cube, "Stabilizer", new Vector3(0f, 0.28f, -cfg.stabilizerArm), Vector3.zero, new Vector3(2.2f, 0.05f, 0.5f), bodyMat);
            for (int side = -1; side <= 1; side += 2)
                Part(PrimitiveType.Cube, "StabilizerFence", new Vector3(side * 1.08f, 0.42f, -cfg.stabilizerArm), Vector3.zero, new Vector3(0.04f, 0.32f, 0.55f), trimMat);

            // Skids with upturned front ends
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * skidX;
                Part(PrimitiveType.Cylinder, "Skid", new Vector3(x, skidY, 0.1f), new Vector3(90f, 0f, 0f), new Vector3(0.07f, 1.55f, 0.07f), trimMat);
                Part(PrimitiveType.Sphere, "SkidNose", new Vector3(x, skidY + 0.14f, 1.78f), new Vector3(40f, 0f, 0f), new Vector3(0.07f, 0.32f, 0.07f), trimMat);
                for (int k = 0; k < 2; k++)
                {
                    float z = k == 0 ? -0.75f : 1.1f;
                    Vector3 top = new Vector3(side * 0.5f, -0.55f, z);
                    Vector3 bottom = new Vector3(x, skidY, z);
                    Transform strut = Part(PrimitiveType.Cylinder, "Strut", (top + bottom) * 0.5f, Vector3.zero,
                        new Vector3(0.055f, (bottom - top).magnitude * 0.5f, 0.055f), trimMat);
                    strut.localRotation = Quaternion.FromToRotation(Vector3.up, (bottom - top).normalized);
                }
            }

            // Pitot and antenna
            Part(PrimitiveType.Cylinder, "Pitot", new Vector3(-0.45f, 0.15f, 1.95f), new Vector3(90f, 0f, 0f), new Vector3(0.018f, 0.3f, 0.018f), trimMat);
            Part(PrimitiveType.Cube, "Antenna", new Vector3(0f, 1.02f, -0.25f), new Vector3(0f, 0f, 12f), new Vector3(0.02f, 0.2f, 0.09f), trimMat);

            // Navigation lights on the gear and tail; anti-collision strobe on the fin tip
            LightPod("NavLightL", new Vector3(-skidX - 0.02f, skidY + 0.12f, 0.6f), navRed);
            LightPod("NavLightR", new Vector3(skidX + 0.02f, skidY + 0.12f, 0.6f), navGreen);
            LightPod("TailLight", new Vector3(0f, 0.4f, -tail - 0.4f), navWhite);
            var strobeGo = LightPod("Strobe", new Vector3(0f, 1.55f, -tail - 0.1f), strobeMat);
            strobeLight = strobeGo.AddComponent<Light>();
            strobeLight.type = LightType.Point;
            strobeLight.range = 14f;
            strobeLight.color = Color.red;

            // Main rotor: mast, hub, four airfoil blades
            Part(PrimitiveType.Cylinder, "Mast", new Vector3(0f, (cfg.hubHeight + 0.9f) * 0.5f, 0f), Vector3.zero,
                 new Vector3(0.13f, (cfg.hubHeight - 0.9f) * 0.5f + 0.05f, 0.13f), trimMat);
            mainRotor = new GameObject("MainRotorHub").transform;
            mainRotor.SetParent(transform, false);
            mainRotor.localPosition = new Vector3(0f, cfg.hubHeight, 0f);
            var hub = Part(PrimitiveType.Cylinder, "Hub", Vector3.zero, Vector3.zero, new Vector3(0.24f, 0.08f, 0.24f), trimMat);
            hub.SetParent(mainRotor, false);
            BuildBlades(mainRotor, cfg.rotorRadius, 4, 0.34f, false);

            // Tail rotor beside the fin, spinning about the body X axis
            tailRotor = new GameObject("TailRotorHub").transform;
            tailRotor.SetParent(transform, false);
            tailRotor.localPosition = new Vector3(-0.26f, 0.66f, -tail - 0.12f);
            BuildBlades(tailRotor, 0.95f, 2, 0.15f, true);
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

        private Transform AddMesh(string partName, Mesh mesh, Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return go.transform;
        }

        private GameObject LightPod(string partName, Vector3 localPos, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = partName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * 0.08f;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        /// <summary>
        /// Airfoil-section blades radiating from the hub. Main rotor blades lie in
        /// the hub's XZ plane (hub spins about Y); tail rotor blades in its YZ
        /// plane (hub spins about X). U runs along the span for the warning-band skin.
        /// </summary>
        private void BuildBlades(Transform hub, float radius, int count, float chord, bool tailRotorLayout)
        {
            Mesh mesh = HeliMeshes.Blade(chord);
            for (int i = 0; i < count; i++)
            {
                float angle = 360f / count * i;
                Quaternion q = tailRotorLayout ? Quaternion.Euler(angle, 0f, 0f) : Quaternion.Euler(0f, angle, 0f);
                var go = new GameObject("Blade");
                go.transform.SetParent(hub, false);
                go.transform.localRotation = q;
                go.transform.localPosition = q * Vector3.forward * (radius * 0.5f); // root at hub, tip at radius
                var filter = go.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = bladeMat;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                go.transform.localScale = tailRotorLayout
                    ? new Vector3(0.6f, chord, radius)
                    : new Vector3(chord, 0.6f, radius);
            }
        }

        private void Update()
        {
            // Anti-collision strobe: short double flash a little over once a second.
            if (strobeMat != null)
            {
                float t = Time.time % 1.15f;
                bool on = t < 0.07f || (t > 0.18f && t < 0.25f);
                HeliMaterials.SetEmissiveOn(strobeMat, on);
                if (strobeLight != null) strobeLight.enabled = on;
            }

            if (!spinVisuals || (!isGhost && state == null)) return;

            float rpmFrac = isGhost ? Mathf.Clamp(ghostRotorFraction, 0f, 1.3f) : Mathf.Clamp(state.rotorRPMFraction, 0f, 1.3f);
            float step = rpmFrac * rotorVisualDegPerSec * Time.deltaTime;

            spinAngle = Mathf.Repeat(spinAngle + step, 360f);
            if (mainRotor != null)
            {
                // Tilt the disk with the cyclic, then spin the blades inside it.
                // (+Z rotation banks left in Unity, hence the minus sign on roll.)
                Quaternion tilt = isGhost
                    ? Quaternion.Euler(ghostDiskPitch, 0f, -ghostDiskRoll)
                    : Quaternion.Euler(state.diskPitchDeg, 0f, -state.diskRollDeg);
                mainRotor.localRotation = tilt * Quaternion.Euler(0f, spinAngle, 0f);
            }

            tailSpinAngle = Mathf.Repeat(tailSpinAngle + step * 2.5f, 360f);
            if (tailRotor != null) tailRotor.localRotation = Quaternion.Euler(tailSpinAngle, 0f, 0f);
        }
    }
}