using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Physical parameters for the helicopter. Defaults are tuned to a light
    /// utility helicopter (AS350-ish): ~1250 kg MTOW, 10.3 m main rotor,
    /// ~390 RPM rotor speed. All SI units.
    /// </summary>
    [System.Serializable]
    public class HelicopterConfig
    {
        [Header("Mass properties")]
        public float mass = 1250f;                 // kg (MTOW, incl. fuel)
        public float inertiaYaw = 2200f;           // kg*m^2 about yaw axis
        public float inertiaPitch = 3200f;
        public float inertiaRoll = 3000f;
        public Vector3 cgOffset = new Vector3(0f, 0.35f, 0.15f);

        [Header("Main rotor")]
        public float rotorRadius = 5.15f;          // m (full radius)
        public float rotorRPMNominal = 390f;       // flight RPM
        public float maxThrust = 19500f;           // N at 100% collective, nominal RPM, SL density
        public float rotorInertia = 1600f;         // kg*m^2 (scaled rotor polar inertia)
        public float cyclicTiltMaxPitch = 24f;     // deg, disk tilt limits
        public float cyclicTiltMaxRoll = 22f;
        public float cyclicAuthority = 2.6f;       // 1/s approach rate of disk tilt

        [Header("Engine / drivetrain")]
        public float engineMaxPower = 900f;        // kW shaft power available
        public float idlePowerFraction = 0.10f;
        public float engineSpoolRate = 0.5f;       // 1/s power approach
        public float governorResponse = 4.0f;      // RPM hold strength

        [Header("Drag areas (Cd*A, m^2)")]
        public float dragAreaFwd = 1.9f;      // frontal: along nose axis (body +Z)
        public float dragAreaSide = 5.0f;     // side-on: along body X (fuselage + skids)
        public float dragAreaVert = 8.0f;     // along local up
        public float rotorProfileDragCoef = 0.011f;
        public float bladeFlappingDragGain = 0.0038f; // profile drag rise with blade pitch
        public float rotorBladeDragCoef = 0.00015f;   // blade airfoil drag → profile shaft power

        [Header("Tail")]
        public float tailBoomLength = 3.6f;       // m, tail rotor arm
        public float tailRotorEfficiency = 0.6f;  // authority fraction over reaction torque
        public float yawDamping = 0.85f;          // vertical fin weathervaning strength
        public float pitchRollStiffness = 1080f;  // N·m/rad: rotor-disk self-leveling (targets ~0.6 rad/s natural freq)
        public float attitudeRateDamping = 3300f; // N·m/(rad/s): pitch/roll rate damping (near-critical for the stiffness above)
        public float yawSasTrim = 1.0f;           // fraction of reaction torque auto-trimmed hands-off
        public float yawSasRateGain = 0.6f;       // tail force per rad/s of yaw-rate error (SAS damping)

        [Header("Environment")]
        public float airDensitySeaLevel = 1.225f;  // kg/m^3
        public float atmosphereScaleHeight = 8500f; // m
        public float groundEffectRange = 2.0f;      // x rotorRadius
        public float groundEffectBonus = 0.2f;      // +20% lift at zero AGL, fading out
        public float gravity = 9.81f;

        [Header("Landing gear")]
        public float gearHeight = 0.95f;           // m, rb origin to ground on skids
        public float gearStiffness = 90000f;       // N/m per skid
        public float gearDamping = 9000f;          // N*s/m per skid
        public float skidFrictionMu = 0.55f;       // skid vs ground
        public Vector3[] gearPoints =              // local-space contact points
        {
            new Vector3( 1.35f, -0.95f, -1.15f),
            new Vector3(-1.35f, -0.95f, -1.15f),
            new Vector3( 1.35f, -0.95f,  1.35f),
            new Vector3(-1.35f, -0.95f,  1.35f),
        };

        [Header("Limits")]
        public float stallWarningRPM = 0.90f;   // rotor low RPM warning fraction
        public float maxIAS = 75f;              // m/s, never-exceed (soft)
        public float crashImpactSpeed = 8.0f;   // m/s into terrain = wreck
        public float landingMaxSinkSpeed = 2.4f; // m/s for a "safe landing" verdict
        public float autorotationRPMMin = 0.55f; // rotor fraction below which R/W is deadly

        public float DensityAt(float altitudeM)
        {
            return airDensitySeaLevel * Mathf.Exp(-altitudeM / atmosphereScaleHeight);
        }

        public float DensityRatioAt(float altitudeM)
        {
            return DensityAt(altitudeM) / airDensitySeaLevel;
        }

        public float MaxThrustAtDensity(float rhoRatio)
        {
            // Thrust scales sub-linearly with density (tip speeds, Reynolds effects)
            return maxThrust * Mathf.Pow(Mathf.Max(rhoRatio, 0.05f), 0.92f);
        }
    }

}