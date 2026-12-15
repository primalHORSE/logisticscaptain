using UnityEngine;
using System.Collections.Generic;

namespace LogisticCaptain
{
    /// <summary>
    /// Central flight state shared by every subsystem (physics, HUD, audio, autopilot).
    /// A plain singleton so scripts can read live flight data without tight wiring.
    /// </summary>
    public class FlightState : MonoBehaviour
    {
        public static FlightState Instance { get; private set; }

        [Header("References")]
        public HelicopterConfig config = new HelicopterConfig();
        public Rigidbody body;
        public Transform craftRoot;
        public Transform mainRotor;
        public Transform tailRotor;

        [Header("Live values (read by HUD / autopilot)")]
        public Vector3 airspeed;          // m/s, relative to air (wind applied)
        public float ias;                 // indicated airspeed m/s (density corrected)
        public float rotorRPM;
        public float collective = 0f;     // 0..1
        [Range(0f, 1f)] public float power = 0f; // engine throttle/power demand
        public float enginePowerKw;       // actual output kW
        public float torqueNm;
        public float gForce;
        public float altitudeAGL = -1f;   // m, -1 when unknown
        public Vector3 windAtCraft;       // m/s
        public float turbulence;          // 0..1 current turbulence intensity
        public float bladeBeta;           // cyclic disk tilt (deg) currently applied
        public float bladeGamma;
        public float bladeD;              // tail rotor pitch -1..1
        public float rotorRhoAir;

        // Fault / event state
        public float vrsIntensity;        // vortex ring state 0..1
        public bool inAutorotation;
        public float stallWarning;        // 0..1, rotor low RPM warning level
        public bool engineOn = true;
        public float fuelKg = 260f;

        // Events
        public event System.Action<float> OnCrash;          // impact severity 0..1
        public event System.Action<float> OnLanded;         // safe landing at < sink limit
        public event System.Action OnEngineFailure;

        private readonly List<RaycastHit> groundHits = new List<RaycastHit>(4);
        private float lastGroundCheck;
        private float groundMaskRadius = 3f;
        private LayerMask groundMask;

        private void Awake()
        {
            Instance = this;
            groundMask = LayerMask.GetMask("Ground");
            // Defensive fallback: subsystems (e.g. MissionManager) read craftRoot and would
            // spam UnassignedReferenceException if the scene left it unassigned.
            if (craftRoot == null && body != null) craftRoot = body.transform;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Returns true if any of the 4 ground sample points hit the Ground layer within maxDist.</summary>
        public bool SampleGround(out float agl, out float sinkSpeed, float maxDist)
        {
            agl = -1f;
            sinkSpeed = 0f;
            float best = float.MaxValue;
            groundHits.Clear();

            Vector3[] points = {
                craftRoot.position + craftRoot.right * groundMaskRadius + craftRoot.up * 0.6f,
                craftRoot.position - craftRoot.right * groundMaskRadius + craftRoot.up * 0.6f,
                craftRoot.position + craftRoot.forward * groundMaskRadius + craftRoot.up * 0.6f,
                craftRoot.position - craftRoot.forward * groundMaskRadius + craftRoot.up * 0.6f,
            };

            float minDist = float.MaxValue;
            for (int i = 0; i < points.Length; i++)
            {
                if (Physics.Raycast(points[i], Vector3.down, out RaycastHit hit, maxDist, groundMask, QueryTriggerInteraction.Ignore))
                {
                    float d = hit.distance;
                    groundHits.Add(hit);
                    if (d < minDist) minDist = d;
                }
            }

            if (groundHits.Count == 0) return false;

            // Contact height: average of the 4 sample hits adjusted back up to the sample origin.
            float sum = 0f;
            for (int i = 0; i < groundHits.Count; i++) sum += groundHits[i].distance;
            agl = minDist;
            if (body != null)
            {
                Vector3 vLocal = craftRoot.InverseTransformDirection(body.linearVelocity);
                sinkSpeed = -vLocal.y; // positive = descending
            }
            return true;
        }

        public void NotifyCrash(float severity) => OnCrash?.Invoke(severity);
        public void NotifyLanded(float sinkSpeed) => OnLanded?.Invoke(sinkSpeed);
        public void NotifyEngineFailure() => OnEngineFailure?.Invoke();
    }
}