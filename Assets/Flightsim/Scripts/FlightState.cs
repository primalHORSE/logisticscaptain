using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Central flight state shared by every subsystem (physics, HUD, camera, mission).
    /// The flight model writes it once per physics tick; everything else only reads.
    /// Also owns the single <see cref="HelicopterConfig"/> instance.
    /// </summary>
    public class FlightState : MonoBehaviour
    {
        public static FlightState Instance { get; private set; }

        [Header("Configuration (single source of truth)")]
        public HelicopterConfig config = new HelicopterConfig();

        [Header("References (wired at runtime)")]
        public Transform craftRoot;
        public Transform mainRotor;
        public Transform tailRotor;

        // ---- Motion ----
        [System.NonSerialized] public Vector3 velocity;        // m/s, world
        [System.NonSerialized] public Vector3 airspeed;        // m/s, world, relative to the air mass
        [System.NonSerialized] public float ias;               // indicated airspeed, m/s
        [System.NonSerialized] public float groundSpeed;       // m/s, horizontal
        [System.NonSerialized] public float verticalSpeed;     // m/s, + = climbing
        [System.NonSerialized] public float altitudeAGL;       // m, skids above the ground
        [System.NonSerialized] public float altitudeMSL;       // m
        [System.NonSerialized] public float pitchDeg;          // + = nose up
        [System.NonSerialized] public float rollDeg;           // + = right bank
        [System.NonSerialized] public float headingDeg;        // 0..360, 0 = +Z (north)
        [System.NonSerialized] public float gForce;

        // ---- Rotor / engine ----
        [System.NonSerialized] public float rotorRPM;
        [System.NonSerialized] public float rotorRPMFraction;  // 1 = nominal
        [System.NonSerialized] public float collective;        // 0..1
        [System.NonSerialized] public float enginePowerKw;
        [System.NonSerialized] public float torqueFraction;    // 0..1 of max engine torque
        [System.NonSerialized] public float diskPitchDeg;      // + = disk tilted forward
        [System.NonSerialized] public float diskRollDeg;       // + = disk tilted right
        [System.NonSerialized] public float tailRotorCommand;  // -1..1
        [System.NonSerialized] public float fuelKg;
        [System.NonSerialized] public bool engineOn;

        // ---- Pilot input and flight assists ----
        [System.NonSerialized] public float collectiveInput;     // -1..1, 0 = neutral
        [System.NonSerialized] public float cyclicPitch;         // -1..1, + = nose down
        [System.NonSerialized] public float cyclicRoll;          // -1..1, + = right
        [System.NonSerialized] public bool stability, autoHover, envelope, turnCoordination;
        public bool AllAssistsOff => !stability && !autoHover && !envelope && !turnCoordination;

        // ---- Environment ----
        [System.NonSerialized] public Vector3 windAtCraft;     // m/s, world
        [System.NonSerialized] public float turbulence;        // 0..1

        // ---- Flight condition ----
        [System.NonSerialized] public bool grounded;
        [System.NonSerialized] public bool crashed;
        [System.NonSerialized] public string crashReason = "";
        [System.NonSerialized] public bool inAutorotation;
        [System.NonSerialized] public bool lowRotorRpm;
        [System.NonSerialized] public float vrsIntensity;      // vortex ring state 0..1

        // ---- Events ----
        public event System.Action<float> OnCrash;             // severity 0..1
        public event System.Action<float> OnLanded;            // touchdown closing speed, m/s
        public event System.Action OnEngineFailure;
        public event System.Action OnRestart;
        public event System.Action OnRespawn;                  // put back at a checkpoint

        private void Awake()
        {
            Instance = this;
            if (config == null) config = new HelicopterConfig();
            if (craftRoot == null) craftRoot = transform;
            fuelKg = config.fuelCapacityKg;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        [ContextMenu("Reset Config To Code Defaults")]
        private void ResetConfig()
        {
            // Reset in place: the flight model, visuals and ghost cache the reference,
            // so swapping in a new instance would leave them simulating stale values.
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new HelicopterConfig()), config);
        }

        public void NotifyCrash(float severity) => OnCrash?.Invoke(severity);
        public void NotifyLanded(float closingSpeed) => OnLanded?.Invoke(closingSpeed);
        public void NotifyEngineFailure() => OnEngineFailure?.Invoke();
        public void NotifyRestart() => OnRestart?.Invoke();
        public void NotifyRespawn() => OnRespawn?.Invoke();
    }
}
