using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Physical parameters for the helicopter. Defaults describe a light utility
    /// helicopter (AS350-class): 1250 kg, 10.3 m main rotor, 390 RPM. All SI units.
    ///
    /// Body axes follow Unity: +X right, +Y up, +Z nose. The transform origin is the
    /// centre of gravity; every offset below is measured from it.
    ///
    /// There is exactly one live instance, owned by <see cref="FlightState.config"/>.
    /// NOTE: values saved in the scene override the defaults written here, so after
    /// retuning in code use the "Reset Config To Code Defaults" context menu on
    /// FlightState (or edit the values in the inspector).
    /// </summary>
    [System.Serializable]
    public class HelicopterConfig
    {
        [Header("Mass properties")]
        public float mass = 1250f;                 // kg
        public float inertiaPitch = 3200f;         // kg*m^2 about body X
        public float inertiaYaw = 2600f;           // kg*m^2 about body Y
        public float inertiaRoll = 1100f;          // kg*m^2 about body Z

        [Header("Main rotor")]
        public float rotorRadius = 5.15f;          // m
        public float rotorRPMNominal = 390f;       // governed flight RPM
        public float maxThrust = 23000f;           // N at full collective, nominal RPM, sea level
        [Range(0f, 0.5f)] public float flatPitchThrustFraction = 0.10f; // thrust left at zero collective
        public float rotorInertia = 1800f;         // kg*m^2, rotor + drivetrain (autorotation energy store)
        public float hubHeight = 1.3f;             // m, rotor hub above the CG
        public float diskTiltMaxDeg = 10f;          // disk tilt at full cyclic
        public float diskResponseTime = 0.12f;     // s, flapping lag
        public float hubStiffness = 32000f;        // N*m/rad of disk tilt (hub spring moment)
        public float rotorPitchDamping = 9000f;    // N*m per rad/s
        public float rotorRollDamping = 5000f;     // N*m per rad/s
        public float flapbackDegPerMs = 0.03f;     // disk blow-back per m/s of airspeed (speed stability)
        public float heaveDamping = 0.7f;          // 1/s, thrust change with flow through the disk
        public float heaveDampingFadeSpeed = 25f;  // m/s of forward speed that halves it
        public float translationalLiftBonus = 0.12f; // extra thrust once in clean air (above ~20 m/s)

        [Header("Engine / drivetrain")]
        public float engineMaxPower = 1400f;        // kW shaft power
        public float engineSpoolRate = 1.5f;       // 1/s, torque slew as a fraction of max torque
        public float rotorStartTime = 12f;         // s from stopped rotor to flight RPM
        public float governorGain = 3f;            // 1/s RPM-hold stiffness
        public float drivetrainEfficiency = 0.97f;
        public float inducedPowerFactor = 1.15f;
        public float profilePowerKw = 140f;        // blade profile power coefficient at nominal RPM
        public float fuelCapacityKg = 260f;
        public float fuelBurnKgPerKwh = 0.32f;

        [Header("Fuselage drag (Cd*A, m^2)")]
        public float dragAreaFwd = 1.0f;          // along the nose axis
        public float dragAreaSide = 5.0f;          // side-on
        public float dragAreaVert = 8.0f;          // vertical

        [Header("Tail")]
        public float tailArm = 6.3f;               // m, tail rotor / fin behind the CG
        public float tailRotorMaxThrust = 5200f;   // N at nominal RPM, sea level
        public float finArea = 1.2f;               // m^2 vertical fin
        public float stabilizerArea = 0.5f;        // m^2 horizontal stabilizer
        public float stabilizerArm = 5.0f;         // m behind the CG
        public float tailLiftSlope = 3.0f;         // per rad

        [Header("Stability augmentation (SAS)")]
        public float pitchRateMaxDeg = 60f;        // deg/s at full stick
        public float rollRateMaxDeg = 85f;
        public float envelopePitchDeg = 32f;       // Envelope Limits: attitude caps
        public float envelopeBankDeg = 55f;
        [Range(0f, 1f)] public float envelopeMinCollective = 0.35f; // lowest lever, as a fraction of hover power
        public float sasAttitudeGain = 4f;         // stick units per rad of attitude error
        public float sasRateGain = 1.2f;           // stick units per rad/s
        public float sasIntegralGain = 1.5f;       // trims out flapback and CG offsets
        public float sasYawRateMax = 1.3f;         // rad/s at full pedal in the hover
        public float sasYawGain = 1.6f;
        public float sasYawIntegralGain = 2.0f;    // heading hold in the hover
        public float hoverAssistDegPerMs = 2f;
        public float hoverAssistMaxDeg = 20f;      // steepest attitude Auto-Hover uses to brake
        public float hoverAssistDelay = 0.6f;      // s hands-off before Auto-Hover takes over
        public float hoverAssistSlewDeg = 45f;     // deg/s it may change the held attitude
        public float heightHoldGain = 0.16f;       // lever per m/s of climb, collective neutral
        public float collectiveLeverSpeed = 2.2f;  // lever travel per second

        [Header("Environment")]
        public float airDensitySeaLevel = 1.225f;  // kg/m^3
        public float atmosphereScaleHeight = 8500f; // m
        public float groundEffectRange = 2.0f;     // x rotor radius
        public float groundEffectBonus = 0.2f;     // +20% thrust with the skids on the ground
        public float gravity = 9.81f;

        [Header("Landing gear")]
        public float gearHeight = 1.2f;            // m, CG above ground when parked
        public float gearStiffness = 30000f;       // N/m per contact point
        public float gearDamping = 6000f;          // N*s/m per contact point
        public float gearLateralStiffness = 80000f; // N/m per point, static-friction grip
        public float gearLateralDamping = 6000f;   // N*s/m per point
        public float skidFrictionMu = 0.6f;
        // Unloaded skid contact points. They sit 0.1 m below the drawn skids so the
        // spring compresses to the drawn height under the parked weight.
        public Vector3[] gearPoints =
        {
            new Vector3( 1.05f, -1.3f, -1.1f),
            new Vector3(-1.05f, -1.3f, -1.1f),
            new Vector3( 1.05f, -1.3f,  1.5f),
            new Vector3(-1.05f, -1.3f,  1.5f),
        };
        // Airframe points that must never touch the ground (nose, tail boom, fin, mast).
        public Vector3[] strikePoints =
        {
            new Vector3(0f, -0.3f,  2.3f),
            new Vector3(0f,  0.3f, -6.4f),
            new Vector3(0f,  1.0f, -6.4f),
            new Vector3(0f,  1.5f,  0f),
        };

        [Header("Limits")]
        public float maxIAS = 95f;                 // m/s, never-exceed (soft)
        public float crashImpactSpeed = 6f;        // m/s closing speed on the skids that wrecks the craft
        public float landingMaxSinkSpeed = 2.4f;   // m/s, above this a touchdown counts as hard
        public float rolloverAngleDeg = 55f;       // tilt on the ground beyond which it rolls over
        public float lowRpmWarning = 0.90f;        // rotor RPM fraction for the warning

        public float RotorOmegaNominal => rotorRPMNominal * 2f * Mathf.PI / 60f;

        public float DensityAt(float altitudeM)
        {
            return airDensitySeaLevel * Mathf.Exp(-altitudeM / atmosphereScaleHeight);
        }

        /// <summary>Thrust falls off slightly slower than density.</summary>
        public float MaxThrustAtDensity(float rhoRatio)
        {
            return maxThrust * Mathf.Pow(Mathf.Max(rhoRatio, 0.05f), 0.92f);
        }

        /// <summary>Collective (0..1) that holds a hover out of ground effect at the given density ratio.</summary>
        public float HoverCollective(float rhoRatio)
        {
            float frac = mass * gravity / Mathf.Max(MaxThrustAtDensity(rhoRatio), 1f);
            return Mathf.Clamp01((frac - flatPitchThrustFraction) / Mathf.Max(1f - flatPitchThrustFraction, 0.01f));
        }
    }
}
