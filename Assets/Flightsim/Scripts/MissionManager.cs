using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// A-to-B mission controller. Spawns a start pad and a destination pad,
    /// tracks the active leg, detects arrival (win), reads crash/engine events
    /// (fail), and offers a respawn. Emits a simple static status the HUD reads.
    /// </summary>
    public class MissionManager : MonoBehaviour
    {
        public enum MissionStatus { Preparing, InFlight, Landed, Crashed, Complete }

        public static MissionManager Instance { get; private set; }

        [Header("Pads")]
        public float startPadY = 0.5f;
        public Color padColorStart = new Color(0.1f, 0.8f, 0.2f, 1f);
        public Color padColorDest = new Color(1f, 0.85f, 0.1f, 1f);
        [Tooltip("Radius (m) the craft must be within, close to the ground, to complete the mission.")]
        public float arrivalRadius = 45f;
        [Tooltip("Max sink rate acceptable for a successful landing.")]
        public float maxLandingSink = 3.5f;

        public MissionStatus status { get; private set; } = MissionStatus.Preparing;
        public Transform startPad { get; private set; }
        public Transform destPad { get; private set; }
        public Vector3 currentObjective => destPad != null ? destPad.position : Vector3.zero;
        public float distanceToObjective { get; private set; }
        public float elapsed { get; private set; }
        public float bestTimeSec = float.MaxValue;

        private FlightState state;
        private Transform craftRoot;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            state = FlightState.Instance;
            craftRoot = state != null ? state.craftRoot : null;

            BuildPads();

            if (state != null)
            {
                state.OnCrash += HandleCrash;
                state.OnLanded += HandleLanded;
            }

            if (craftRoot != null && startPad != null)
                craftRoot.position = startPad.position + Vector3.up * 1.4f;

            KickWatch.Probe("MM.Start");
            status = MissionStatus.InFlight;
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
            Vector2 a = TerrainGenerator.OriginPad;
            Vector2 b = TerrainGenerator.DestPad;
            float agl = state != null ? 0f : 0f;
            Vector3 aPos = new Vector3(a.x, 0f, a.y);
            Vector3 bPos = new Vector3(b.x, 0f, b.y);

            if (TerrainSampler.Instance != null)
            {
                aPos.y = TerrainSampler.Instance.SampleHeight(a) + startPadY;
                bPos.y = TerrainSampler.Instance.SampleHeight(b) + startPadY;
            }

            // Snap both pads to a shared, near-level height so takeoff/landing works.
            float padY = Mathf.Max(aPos.y, bPos.y);
            aPos.y = padY; bPos.y = padY;

            startPad = CreatePad("StartPad", aPos, padColorStart);
            destPad = CreatePad("DestPad", bPos, padColorDest);
        }

        private Transform CreatePad(string name, Vector3 pos, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.position = pos;
            go.transform.localScale = new Vector3(28f, 0.25f, 28f);
            Object.Destroy(go.GetComponent<Collider>()); // pads are visual guides, not physics

            var mf = go.GetComponent<MeshRenderer>();
            var shader = Shader.Find("HDRP/Lit") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = shader != null ? new Material(shader) : null;
            if (mat != null)
            {
                mat.color = color;
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * 0.35f);
                mf.sharedMaterial = mat;
            }
            return go.transform;
        }

        private void Update()
        {
            KickWatch.Probe("MM.Update");
            if (craftRoot == null)
            {
                if (state != null) craftRoot = state.craftRoot;
                else return;
            }
            if (destPad == null) return;

            elapsed += Time.unscaledDeltaTime;
            distanceToObjective = Vector3.Distance(craftRoot.position, destPad.position);

            if (status == MissionStatus.InFlight && state != null)
            {
                // Arrival: within radius AND close to the ground with low sink.
                bool near = distanceToObjective <= arrivalRadius;
                bool grounded = state.altitudeAGL >= 0f; /* physics sets AGL when near ground */
                if (near && grounded && state.altitudeAGL < 6f && Mathf.Abs(state.body ? state.body.linearVelocity.y : 0f) < maxLandingSink)
                {
                    CompleteMission();
                }
            }
        }

        private void HandleLanded(float sinkSpeed)
        {
            // A "landing" event only completes the mission if we are on the destination pad.
            if (status == MissionStatus.InFlight && distanceToObjective <= arrivalRadius)
                CompleteMission();
        }

        private void HandleCrash(float severity)
        {
            if (status == MissionStatus.InFlight)
                status = MissionStatus.Crashed;
        }

        private void CompleteMission()
        {
            status = MissionStatus.Complete;
            bestTimeSec = Mathf.Min(bestTimeSec, elapsed);
            Debug.Log($"[Mission] COMPLETE in {elapsed:F1}s (best {bestTimeSec:F1}s).");
        }

        [ContextMenu("Respawn / Restart Mission")]
        public void Restart()
        {
            elapsed = 0f;
            status = MissionStatus.InFlight;
            if (state != null)
            {
                if (state.craftRoot != null && startPad != null)
                    state.craftRoot.position = startPad.position + Vector3.up * 1.4f;
                if (state.body != null)
                {
                    state.body.linearVelocity = Vector3.zero;
                    state.body.angularVelocity = Vector3.zero;
                }
            }
        }
    }
}