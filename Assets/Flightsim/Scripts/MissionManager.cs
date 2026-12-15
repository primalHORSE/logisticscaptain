using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// A-to-B mission controller. Places the start and destination pads on the
    /// terrain, times the flight from lift-off, and decides the outcome:
    /// complete when the craft is settled on its skids inside the destination pad,
    /// failed on a crash. Restart() puts everything back on the origin pad.
    /// </summary>
    public class MissionManager : MonoBehaviour
    {
        public enum MissionStatus { Preparing, InFlight, Crashed, Complete }

        public static MissionManager Instance { get; private set; }

        [Header("Pads")]
        public float padRadius = 14f;
        public Color padColorStart = new Color(0.1f, 0.8f, 0.2f, 1f);
        public Color padColorDest = new Color(1f, 0.85f, 0.1f, 1f);
        [Tooltip("Height of the beacon column that marks the destination from a distance.")]
        public float beaconHeight = 250f;

        [Header("Arrival")]
        [Tooltip("The craft must come to rest within this distance of the destination pad centre.")]
        public float arrivalRadius = 30f;
        [Tooltip("Seconds the craft must sit still on the pad before the mission completes.")]
        public float settleTime = 1.5f;

        public MissionStatus status { get; private set; } = MissionStatus.Preparing;
        public Transform startPad { get; private set; }
        public Transform destPad { get; private set; }
        public Vector3 currentObjective => destPad != null ? destPad.position : Vector3.zero;
        public float distanceToObjective { get; private set; }
        public float elapsed { get; private set; }
        public float bestTimeSec { get; private set; } = float.MaxValue;
        public float lastTouchdownSpeed { get; private set; }
        public bool lastLandingHard { get; private set; }

        private FlightState state;
        private HelicopterFlightModel flightModel;
        private float settledFor;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            state = FlightState.Instance;
            flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            BuildPads();

            if (state != null)
            {
                state.OnCrash += HandleCrash;
                state.OnLanded += HandleLanded;
            }
        }

        private void OnDestroy()
        {
            if (state != null)
            {
                state.OnCrash -= HandleCrash;
                state.OnLanded -= HandleLanded;
            }
            if (Instance == this) Instance = null;
        }

        private void BuildPads()
        {
            startPad = CreatePad("StartPad", TerrainGenerator.OriginPad, padColorStart, false);
            destPad = CreatePad("DestPad", TerrainGenerator.DestPad, padColorDest, true);
        }

        private Transform CreatePad(string padName, Vector2 xz, Color color, bool withBeacon)
        {
            float groundY = TerrainSampler.Instance != null ? TerrainSampler.Instance.SampleHeight(xz) : 0f;

            // A thin disc lying just above the ground. Purely visual: the skids rest
            // on the terrain underneath.
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = padName;
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(xz.x, groundY + 0.02f, xz.y);
            go.transform.localScale = new Vector3(padRadius * 2f, 0.01f, padRadius * 2f);
            RemoveCollider(go);
            ApplyColor(go, color, false);

            if (withBeacon && beaconHeight > 0f)
            {
                GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                beacon.name = padName + "_Beacon";
                beacon.transform.SetParent(transform, false);
                // Starts above rotor height so it cannot be mistaken for an obstacle on the pad.
                beacon.transform.position = new Vector3(xz.x, groundY + 30f + beaconHeight * 0.5f, xz.y);
                beacon.transform.localScale = new Vector3(8f, beaconHeight * 0.5f, 8f);
                RemoveCollider(beacon);
                ApplyColor(beacon, color, true);
            }
            return go.transform;
        }

        private static void RemoveCollider(GameObject go)
        {
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
        }

        private static void ApplyColor(GameObject go, Color color, bool unlit)
        {
            Material mat = MaterialUtil.Create(unlit);
            if (mat == null) return;
            MaterialUtil.SetColor(mat, color);
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = mat;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void Update()
        {
            if (state == null || state.craftRoot == null || destPad == null) return;

            Vector3 craft = state.craftRoot.position;
            Vector3 dest = destPad.position;
            distanceToObjective = new Vector2(craft.x - dest.x, craft.z - dest.z).magnitude;

            switch (status)
            {
                case MissionStatus.Preparing:
                    // The clock starts at lift-off.
                    if (!state.grounded && !state.crashed) status = MissionStatus.InFlight;
                    break;

                case MissionStatus.InFlight:
                    elapsed += Time.deltaTime;
                    bool settled = state.grounded && !state.crashed
                                && distanceToObjective <= arrivalRadius
                                && state.groundSpeed < 0.5f;
                    settledFor = settled ? settledFor + Time.deltaTime : 0f;
                    if (settledFor >= settleTime) CompleteMission();
                    break;
            }
        }

        private void HandleLanded(float closingSpeed)
        {
            lastTouchdownSpeed = closingSpeed;
            lastLandingHard = state != null && closingSpeed > state.config.landingMaxSinkSpeed;
        }

        private void HandleCrash(float severity)
        {
            if (status != MissionStatus.Complete) status = MissionStatus.Crashed;
        }

        private void CompleteMission()
        {
            status = MissionStatus.Complete;
            bestTimeSec = Mathf.Min(bestTimeSec, elapsed);
            Debug.Log($"[Mission] Complete in {elapsed:F1} s (best {bestTimeSec:F1} s), touchdown {lastTouchdownSpeed:F1} m/s.");
        }

        [ContextMenu("Restart Mission")]
        public void Restart()
        {
            elapsed = 0f;
            settledFor = 0f;
            lastTouchdownSpeed = 0f;
            lastLandingHard = false;
            status = MissionStatus.Preparing;
            if (flightModel == null) flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            if (flightModel != null) flightModel.Restart();
        }
    }
}
