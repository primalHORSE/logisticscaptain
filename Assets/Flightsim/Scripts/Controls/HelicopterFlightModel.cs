using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Helicopter flight model: a self-contained 6-DOF rigid-body simulation,
    /// integrated with sub-stepped semi-implicit Euler at the physics rate.
    ///
    ///  - Main rotor: thrust from collective and RPM, applied at the hub along the
    ///    tilted disk, so cyclic produces real pitch / roll moments (hub offset plus
    ///    hub spring). Includes flapping lag, flapback, heave damping, ground effect,
    ///    translational lift, vortex ring state and a soft never-exceed limit.
    ///  - Drivetrain: torque-limited turboshaft with an RPM governor. Rotor speed is
    ///    integrated from the torque balance, so an engine failure leads naturally
    ///    into autorotation (descent drives the rotor, a flare recovers RPM).
    ///  - Tail: tail rotor against main-rotor torque, vertical fin and horizontal
    ///    stabilizer applied as forces at their arms.
    ///  - Flight assists, named and behaving as in WARDOGS: Stability (the stick
    ///    commands a rotation rate and the attitude stays where you leave it),
    ///    Auto-Hover (hands off, the craft returns to a hover), Envelope Limits
    ///    (caps pitch, bank and sink rate) and Turn Coordination (yaws into banked
    ///    turns). The collective is sprung: neutral holds height, up climbs, down sinks.
    ///    Like flight assist in Elite Dangerous, one key turns the whole lot off.
    ///  - Skid gear: four spring/damper contact points on the sampled terrain with
    ///    static/kinetic friction, so the craft parks on slopes and can run on.
    ///  - Crash detection: hard touchdown, rollover, airframe or blade strike.
    ///
    /// The model owns position, attitude and velocities itself. Unity physics is not
    /// used (the Rigidbody, if present, is switched to kinematic); the transform is
    /// interpolated between physics ticks for smooth rendering.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public class HelicopterFlightModel : MonoBehaviour
    {
        public enum FlightPhase { Grounded, Airborne, Crashed }

        [Header("References")]
        public FlightState state;

        [Header("Simulation")]
        [Range(1, 16)] public int physicsSubsteps = 8;
        public bool simEnabled = true;

        // Pilot commands, written by FlightControls (or an autopilot).
        [System.NonSerialized] public float collectiveCmd;   // -1..1, 0 = neutral (hover power), + = climb
        [System.NonSerialized] public float cyclicPitchCmd;  // +1 = stick forward (nose down)
        [System.NonSerialized] public float cyclicRollCmd;   // +1 = stick right
        [System.NonSerialized] public float pedalCmd;        // +1 = right pedal (nose right)

        /// <summary>Master switch for all four assists (Elite calls this flight assist).</summary>
        [System.NonSerialized] public bool assistsOn = true;
        public bool Stability => assistsOn && FlightSettings.StabilityAssist;
        public bool AutoHover => assistsOn && FlightSettings.AutoHoverAssist;
        public bool Envelope => assistsOn && FlightSettings.EnvelopeLimits;
        public bool TurnCoordination => assistsOn && FlightSettings.TurnCoordination;

        /// <summary>While true the craft is frozen in place with the rotor at flight RPM (start countdown).</summary>
        [System.NonSerialized] public bool held;

        public FlightPhase Phase { get; private set; } = FlightPhase.Grounded;
        public Vector3 Velocity => vel;
        /// <summary>Simulated (not render-interpolated) pose, for recording.</summary>
        public Vector3 SimPosition => pos;
        public Quaternion SimRotation => rot;

        private HelicopterConfig cfg;

        // Rigid-body state (world space; position is the centre of gravity).
        private Vector3 pos, vel, omega;
        private Quaternion rot = Quaternion.identity;
        private Vector3 prevPos;
        private Quaternion prevRot = Quaternion.identity;

        // Rotor / engine
        private float rotorOmega;       // rad/s
        private float rotorTarget;      // rad/s, governor reference (ramped during start)
        private float engineTorque;     // N*m at the rotor shaft
        private float diskA1, diskB1;   // rad: disk tilt forward / right
        private float tailCommand;      // -1..1
        private bool engineRequested = true;

        // Stability assist: the attitude it is holding, and its trim integrators.
        private float targetPitch, targetBank;   // rad, + = nose down / right wing down
        private float sasIntPitch, sasIntRoll, sasIntYaw;
        private float handsOffTime;              // s since the pilot last asked for anything
        private float leverPos;                  // 0..1, the collective actually applied
        private float simTime;                   // s since the restart; drives gusts so every attempt gets the same air

        // Ground contact. Sized with the config whenever it is picked up so Step can
        // never index past the arrays, whatever the gearPoints count is at the time.
        private Vector3[] gearAnchors = new Vector3[0];
        private bool[] gearGripped = new bool[0];
        private int contactCount;
        private float airTime, groundTime;
        private float touchdownClosing;

        // Per-tick bookkeeping
        private Vector3 wind;
        private Vector3 velAtTickStart;

        // ============================= LIFECYCLE =============================

        private void Awake()
        {
            if (state == null) state = GetComponent<FlightState>();
            if (state == null) state = FindFirstObjectByType<FlightState>();
            if (state == null) state = gameObject.AddComponent<FlightState>();
            cfg = state.config;
            EnsureGearArrays();

            // The simulation integrates itself; keep Unity physics out of it.
            var body = GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = true;
                body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.None;
            }

            pos = prevPos = transform.position;
            rot = prevRot = transform.rotation;
        }

        private void Start()
        {
            // With a MissionManager the level (terrain, spawn) is built in its Start,
            // and it restarts the craft itself. Standalone, spawn on the origin pad.
            if (MissionManager.Instance == null) Restart();
        }

        /// <summary>Puts the craft back on the origin pad, rotor at flight RPM and ready to go.</summary>
        public void Restart()
        {
            cfg = state.config;
            EnsureGearArrays();
            for (int i = 0; i < gearGripped.Length; i++) gearGripped[i] = false;

            Vector2 pad = TerrainGenerator.OriginPad;
            float heading = MissionManager.Instance != null ? MissionManager.Instance.StartHeadingDeg : 0f;
            pos = new Vector3(pad.x, GroundHeight(pad.x, pad.y) + cfg.gearHeight + 0.02f, pad.y);
            rot = Quaternion.Euler(0f, heading, 0f);
            vel = Vector3.zero;
            omega = Vector3.zero;
            prevPos = pos;
            prevRot = rot;
            transform.SetPositionAndRotation(pos, rot);

            SpinUpInstantly();
            ResetControlLaws();
            simTime = 0f;
            collectiveCmd = cyclicPitchCmd = cyclicRollCmd = pedalCmd = 0f;
            engineRequested = true;

            contactCount = 0;
            airTime = 0f;
            groundTime = 0f;
            touchdownClosing = 0f;
            velAtTickStart = Vector3.zero;
            Phase = FlightPhase.Grounded;

            state.engineOn = true;
            state.fuelKg = cfg.fuelCapacityKg;
            state.crashed = false;
            state.crashReason = "";
            state.vrsIntensity = 0f;
            state.inAutorotation = false;
            state.lowRotorRpm = false;
            PublishState(Time.fixedDeltaTime);
            state.NotifyRestart();
        }

        /// <summary>Engine master switch. Shutting down in flight means autorotation.</summary>
        public void ToggleEngine()
        {
            if (Phase == FlightPhase.Crashed) return;
            engineRequested = !engineRequested;
        }

        private void SpinUpInstantly()
        {
            rotorOmega = rotorTarget = cfg.RotorOmegaNominal;
            engineTorque = 0f;
        }

        private void ResetControlLaws()
        {
            diskA1 = diskB1 = 0f;
            tailCommand = 0f;
            sasIntPitch = sasIntRoll = sasIntYaw = 0f;
            handsOffTime = 0f;
            leverPos = 0f;
            targetPitch = Mathf.Asin(Mathf.Clamp(-(rot * Vector3.forward).y, -1f, 1f));
            targetBank = Mathf.Atan2(-(rot * Vector3.right).y, (rot * Vector3.up).y);
        }

        // ============================= CHECKPOINT RESPAWN =============================

        /// <summary>Everything needed to carry on from a checkpoint.</summary>
        public struct Snapshot
        {
            public Vector3 pos, vel, omega;
            public Quaternion rot;
            public float lever, targetPitch, targetBank, diskA1, diskB1, engineTorque;
        }

        public Snapshot Capture() => new Snapshot
        {
            pos = pos, vel = vel, omega = omega, rot = rot, lever = leverPos,
            targetPitch = targetPitch, targetBank = targetBank,
            diskA1 = diskA1, diskB1 = diskB1, engineTorque = engineTorque,
        };

        /// <summary>
        /// Puts the craft back at a checkpoint. Flying: exactly as it crossed, speed
        /// included. Standing: level and stationary at <paramref name="standAt"/>.
        /// </summary>
        public void Respawn(Snapshot s, bool standing, Vector3 standAt)
        {
            Vector3 flat = Vector3.ProjectOnPlane(s.rot * Vector3.forward, Vector3.up);
            pos = standing ? standAt : s.pos;
            rot = standing && flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized, Vector3.up) : s.rot;
            vel = standing ? Vector3.zero : s.vel;
            omega = standing ? Vector3.zero : s.omega;
            prevPos = pos;
            prevRot = rot;
            velAtTickStart = vel;
            transform.SetPositionAndRotation(pos, rot);

            SpinUpInstantly();
            ResetControlLaws();
            leverPos = standing ? cfg.HoverCollective(cfg.DensityAt(pos.y) / cfg.airDensitySeaLevel) : s.lever;
            if (!standing)
            {
                targetPitch = s.targetPitch; targetBank = s.targetBank;
                diskA1 = s.diskA1; diskB1 = s.diskB1; engineTorque = s.engineTorque;
            }

            for (int i = 0; i < gearGripped.Length; i++) gearGripped[i] = false;
            contactCount = 0;
            groundTime = 0f;
            airTime = 1f;
            Phase = FlightPhase.Airborne;
            engineRequested = true;
            state.engineOn = true;
            state.crashed = false;
            state.crashReason = "";
            PublishState(Time.fixedDeltaTime);
            state.NotifyRespawn();
        }

        /// <summary>(Re)sizes the per-gear-point arrays to match the live config.
        /// Step indexes them by cfg.gearPoints every tick, so a config edit in the
        /// Inspector between restarts must never leave them short.</summary>
        private void EnsureGearArrays()
        {
            if (gearAnchors.Length == cfg.gearPoints.Length) return;
            gearAnchors = new Vector3[cfg.gearPoints.Length];
            gearGripped = new bool[cfg.gearPoints.Length];
        }

        private void FixedUpdate()
        {
            if (!simEnabled) return;
            // Configs are edited live in the Inspector; keep the arrays in step.
            EnsureGearArrays();

            prevPos = pos;
            prevRot = rot;
            velAtTickStart = vel;
            float tick = Time.fixedDeltaTime;

            if (Phase == FlightPhase.Crashed)
            {
                // Wreck: the rotor just winds down.
                rotorOmega = Mathf.MoveTowards(rotorOmega, 0f, cfg.RotorOmegaNominal * 0.25f * tick);
                PublishState(tick);
                return;
            }

            if (held)
            {
                SpinUpInstantly();
                PublishState(tick);
                return;
            }

            simTime += tick;
            float turb = 0f;
            wind = WindSampler.Instance != null ? WindSampler.Instance.GetWind(pos, simTime, out turb) : Vector3.zero;
            state.windAtCraft = wind;
            state.turbulence = turb;

            int n = Mathf.Clamp(physicsSubsteps, 1, 16);
            float dt = tick / n;
            for (int i = 0; i < n && Phase != FlightPhase.Crashed; i++)
                Step(dt);

            if (Phase != FlightPhase.Crashed) CheckAirframeStrike();
            if (Phase != FlightPhase.Crashed && ObstacleWorld.Count > 0) CheckObstacles();
            PublishState(tick);
        }

        private void Update()
        {
            // Render between the last two physics states.
            float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Mathf.Max(Time.fixedDeltaTime, 1e-5f));
            transform.SetPositionAndRotation(
                Vector3.Lerp(prevPos, pos, alpha),
                Quaternion.Slerp(prevRot, rot, alpha));
        }

        // ============================= CORE STEP =============================

        private void Step(float dt)
        {
            Quaternion inv = Quaternion.Inverse(rot);
            float omegaNom = cfg.RotorOmegaNominal;
            float rpmFrac = rotorOmega / omegaNom;
            float rpm01 = Mathf.Clamp01(rpmFrac);
            float rpmSq01 = Mathf.Clamp01(rpmFrac * rpmFrac);

            float rho = cfg.DensityAt(pos.y);
            float rhoRatio = rho / cfg.airDensitySeaLevel;

            Vector3 airVel = vel - wind;
            Vector3 vL = inv * airVel;      // body-frame air velocity
            Vector3 wL = inv * omega;       // body-frame angular velocity
            Vector3 up = rot * Vector3.up;
            Vector3 fwd = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;

            float pitchDown = Mathf.Asin(Mathf.Clamp(-fwd.y, -1f, 1f));   // rad, + = nose down
            float bankRight = Mathf.Atan2(-right.y, up.y);                // rad, + = right wing down
            float hSpeed = Mathf.Sqrt(vL.x * vL.x + vL.z * vL.z);         // airspeed in the disk plane
            bool grounded = contactCount > 0;

            // ---------------- Stability augmentation -> cyclic ----------------
            float cycP = Mathf.Clamp(cyclicPitchCmd, -1f, 1f);
            float cycR = Mathf.Clamp(cyclicRollCmd, -1f, 1f);
            float uP, uR;
            if (grounded)
            {
                // On the skids the stick moves the disk directly, with reduced travel.
                uP = cycP * 0.35f;
                uR = cycR * 0.35f;
                sasIntPitch = sasIntRoll = 0f;
                targetPitch = pitchDown;
                targetBank = bankRight;
                handsOffTime = 0f;
            }
            else if (!Stability)
            {
                // No augmentation: the stick moves the swashplate directly.
                // Only the rotor's own flapback remains, exactly like a real
                // helicopter with the stability system off.
                uP = cycP;
                uR = cycR;
                sasIntPitch = sasIntRoll = 0f;
                targetPitch = pitchDown;
                targetBank = bankRight;
                handsOffTime = 0f;
            }
            else
            {
                StabilityAssist(dt, cycP, cycR, pitchDown, bankRight, wL, fwd, out uP, out uR);
            }
            uP = Mathf.Clamp(uP, -1f, 1f);
            uR = Mathf.Clamp(uR, -1f, 1f);

            // ---------------- Rotor disk tilt (flapping lag + flapback) ----------------
            float auth = Mathf.Clamp01(rpmFrac * 1.1f);
            float tiltMax = cfg.diskTiltMaxDeg * Mathf.Deg2Rad;
            float flapback = cfg.flapbackDegPerMs * Mathf.Deg2Rad;
            float a1Target = Mathf.Clamp((uP * tiltMax - flapback * vL.z) * auth, -tiltMax * 1.3f, tiltMax * 1.3f);
            float b1Target = Mathf.Clamp((uR * tiltMax - flapback * vL.x) * auth, -tiltMax * 1.3f, tiltMax * 1.3f);
            float lag = 1f - Mathf.Exp(-dt / Mathf.Max(cfg.diskResponseTime, 0.01f));
            diskA1 += (a1Target - diskA1) * lag;
            diskB1 += (b1Target - diskB1) * lag;

            // ---------------- Main rotor thrust ----------------
            float collective = CollectiveLever(dt, rhoRatio, hSpeed, up.y, grounded);
            float tMaxRho = cfg.MaxThrustAtDensity(rhoRatio);
            float thrustFrac = cfg.flatPitchThrustFraction + (1f - cfg.flatPitchThrustFraction) * collective;
            float tNominal = thrustFrac * tMaxRho;
            float thrust = tNominal * rpmFrac * rpmFrac;

            // Heave damping: flow up through the disk (climb) unloads the blades.
            // Eased off with forward speed, so full nose-down is a fast cruise and not a dive.
            thrust -= cfg.heaveDamping * cfg.mass * rpmFrac * vL.y / (1f + hSpeed / cfg.heaveDampingFadeSpeed);

            // Translational lift: clean air through the disk once moving.
            thrust *= 1f + cfg.translationalLiftBonus * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 22f, hSpeed));

            // Ground effect, fading with height and with forward speed.
            float agl = Mathf.Max(0f, pos.y - cfg.gearHeight - GroundHeight(pos.x, pos.z));
            float geRange = cfg.rotorRadius * cfg.groundEffectRange;
            if (agl < geRange)
            {
                float p = 1f - agl / geRange;
                thrust *= 1f + cfg.groundEffectBonus * p * p * (1f - Mathf.Clamp01(hSpeed / 20f));
            }

            // Vortex ring state: fast vertical descent at low airspeed into own downwash.
            float diskArea = Mathf.PI * cfg.rotorRadius * cfg.rotorRadius;
            float viHover = Mathf.Sqrt(Mathf.Max(tNominal, 1f) / (2f * rho * diskArea)) * Mathf.Max(rpmFrac, 0.05f);
            float sink = Mathf.Max(0f, -vL.y);
            float vrs = Mathf.Clamp01((sink / Mathf.Max(viHover * 1.6f, 3f) - 0.55f) * 1.6f)
                      * Mathf.Clamp01(1f - hSpeed / 12f) * rpm01;
            if (Envelope) vrs = 0f; // the limiter keeps the sink rate clear of it
            state.vrsIntensity = vrs;
            thrust *= 1f - 0.35f * vrs;

            // Soft never-exceed limit (retreating-blade stall / compressibility).
            float ias = airVel.magnitude * Mathf.Sqrt(Mathf.Max(rhoRatio, 0.05f));
            float over = Mathf.Clamp01((ias / cfg.maxIAS - 0.9f) / 0.25f);
            thrust *= 1f - 0.25f * over * over;

            thrust = Mathf.Clamp(thrust, 0f, tMaxRho * 1.3f * rpmFrac * rpmFrac);

            Vector3 diskAxis = new Vector3(
                Mathf.Sin(diskB1),
                Mathf.Cos(diskA1) * Mathf.Cos(diskB1),
                Mathf.Sin(diskA1)).normalized;
            Vector3 rotorForceL = diskAxis * thrust;
            Vector3 forceL = rotorForceL;
            Vector3 torqueL = Vector3.Cross(new Vector3(0f, cfg.hubHeight, 0f), rotorForceL);
            // Hub spring moment and aerodynamic rotor damping.
            torqueL.x += cfg.hubStiffness * diskA1 * rpmSq01 - cfg.rotorPitchDamping * wL.x * rpm01;
            torqueL.z += -cfg.hubStiffness * diskB1 * rpmSq01 - cfg.rotorRollDamping * wL.z * rpm01;

            // ---------------- Rotor power and engine ----------------
            float viEff = viHover / Mathf.Sqrt(1f + Mathf.Pow(hSpeed / Mathf.Max(viHover, 1f), 2f));
            float pInduced = cfg.inducedPowerFactor * thrust * viEff;
            float pClimb = thrust * vL.y;   // negative in descent: the airflow drives the rotor
            float pProfile = cfg.profilePowerKw * 1000f * rhoRatio * (0.45f + 2.4f * collective) * rpmFrac * rpmFrac * rpmFrac;
            float pParasite = 0.5f * rho * cfg.dragAreaFwd * Mathf.Abs(vL.z * vL.z * vL.z);
            float pAero = pInduced + pClimb + pProfile + pParasite;
            float qAero = pAero / Mathf.Max(rotorOmega, omegaNom * 0.2f);

            float tauMax = cfg.engineMaxPower * 1000f / omegaNom;
            bool engineRunning = engineRequested && state.fuelKg > 0f;
            if (state.engineOn && !engineRunning)
            {
                state.engineOn = false;
                if (state.fuelKg <= 0f) state.NotifyEngineFailure();
            }
            else if (!state.engineOn && engineRunning)
            {
                state.engineOn = true;
            }

            float torqueCmd = 0f;
            if (engineRunning)
            {
                // Governor: ramp the RPM reference up during start, then hold it.
                rotorTarget = Mathf.Min(omegaNom,
                    Mathf.Max(rotorTarget, rotorOmega) + omegaNom / Mathf.Max(cfg.rotorStartTime, 1f) * dt);
                torqueCmd = Mathf.Max(qAero, 0f) / cfg.drivetrainEfficiency
                          + cfg.rotorInertia * cfg.governorGain * (rotorTarget - rotorOmega);
                torqueCmd = Mathf.Clamp(torqueCmd, 0f, tauMax);
            }
            else
            {
                rotorTarget = rotorOmega;
            }
            engineTorque = Mathf.MoveTowards(engineTorque, torqueCmd, tauMax * cfg.engineSpoolRate * dt);
            float shaftTorque = engineTorque * cfg.drivetrainEfficiency;
            rotorOmega = Mathf.Clamp(rotorOmega + (shaftTorque - qAero) / cfg.rotorInertia * dt, 0f, omegaNom * 1.25f);

            float powerKw = engineTorque * rotorOmega / 1000f;
            state.enginePowerKw = powerKw;
            state.torqueFraction = Mathf.Clamp01(engineTorque / tauMax);
            state.fuelKg = Mathf.Max(0f, state.fuelKg - powerKw * cfg.fuelBurnKgPerKwh * dt / 3600f);

            // ---------------- Tail rotor (anti-torque + yaw SAS) ----------------
            float tailAvail = cfg.tailRotorMaxThrust * rpmSq01 * rhoRatio;
            float trim = shaftTorque / cfg.tailArm / Mathf.Max(tailAvail, 1f);
            float pedal = Mathf.Clamp(pedalCmd, -1f, 1f);
            float yawRateCmd = (grounded && rpmFrac < 0.5f) ? 0f : pedal * cfg.sasYawRateMax / (1f + hSpeed / 25f);
            // Turn coordination: in a banked turn at speed the nose must follow the turn.
            float yawAssist = Stability ? 1f : 0f;
            float coordinated = (TurnCoordination ? 1f : 0f) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 18f, hSpeed))
                              * cfg.gravity * Mathf.Tan(Mathf.Clamp(bankRight, -1f, 1f)) / Mathf.Max(hSpeed, 8f);
            float yawErr = yawRateCmd + coordinated - wL.y;
            float headingHold = yawAssist * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 18f, hSpeed)));
            if (grounded) sasIntYaw = 0f;
            else sasIntYaw = Mathf.Clamp(
                (sasIntYaw + yawErr * cfg.sasYawIntegralGain * dt) * (1f - (1f - headingHold) * dt * 2f), -0.3f, 0.3f);
            tailCommand = Mathf.Clamp(trim + cfg.sasYawGain * (Stability ? 1f : 0.35f) * yawErr + sasIntYaw * headingHold + pedal * 0.15f, -1f, 1f);
            torqueL.y += -shaftTorque + tailCommand * tailAvail * cfg.tailArm;

            // ---------------- Fuselage aerodynamics ----------------
            forceL.x += -0.5f * rho * cfg.dragAreaSide * vL.x * Mathf.Abs(vL.x);
            forceL.y += -0.5f * rho * cfg.dragAreaVert * vL.y * Mathf.Abs(vL.y);
            forceL.z += -0.5f * rho * cfg.dragAreaFwd * vL.z * Mathf.Abs(vL.z);

            // Vertical fin: side force at the tail -> weathervaning and yaw damping.
            Vector3 rFin = new Vector3(0f, 0.6f, -cfg.tailArm);
            Vector3 vFin = vL + Vector3.Cross(wL, rFin);
            float finLimit = 0.5f * rho * cfg.finArea * 1.2f * vFin.sqrMagnitude + 50f;
            float finForce = Mathf.Clamp(
                -0.5f * rho * cfg.finArea * vFin.x * (cfg.tailLiftSlope * Mathf.Abs(vFin.z) + Mathf.Abs(vFin.x)),
                -finLimit, finLimit);
            Vector3 finF = new Vector3(finForce, 0f, 0f);
            forceL += finF;
            torqueL += Vector3.Cross(rFin, finF);

            // Horizontal stabilizer: pitch stability and pitch damping.
            Vector3 rStab = new Vector3(0f, 0f, -cfg.stabilizerArm);
            Vector3 vStab = vL + Vector3.Cross(wL, rStab);
            float stabLimit = 0.5f * rho * cfg.stabilizerArea * 1.2f * vStab.sqrMagnitude + 50f;
            float stabForce = Mathf.Clamp(
                -0.5f * rho * cfg.stabilizerArea * vStab.y * (cfg.tailLiftSlope * Mathf.Abs(vStab.z) + Mathf.Abs(vStab.y)),
                -stabLimit, stabLimit);
            Vector3 stabF = new Vector3(0f, stabForce, 0f);
            forceL += stabF;
            torqueL += Vector3.Cross(rStab, stabF);

            // Vortex ring buffet.
            if (vrs > 0.01f)
            {
                float t = simTime;
                forceL += new Vector3(
                    Mathf.PerlinNoise(t * 9.7f, 0.3f) - 0.5f,
                    Mathf.PerlinNoise(t * 7.3f, 10.1f) - 0.5f,
                    Mathf.PerlinNoise(t * 8.9f, 7.7f) - 0.5f) * (vrs * 2500f);
                torqueL += new Vector3(
                    Mathf.PerlinNoise(t * 11.1f, 20.2f) - 0.5f,
                    0f,
                    Mathf.PerlinNoise(t * 10.0f, 30.4f) - 0.5f) * (vrs * 1800f);
            }

            Vector3 force = rot * forceL;
            Vector3 torque = rot * torqueL;
            force += Vector3.down * (cfg.mass * cfg.gravity);

            // ---------------- Landing gear ----------------
            int contacts = 0;
            float maxClosing = 0f;
            for (int i = 0; i < cfg.gearPoints.Length; i++)
            {
                Vector3 r = rot * cfg.gearPoints[i];
                Vector3 p = pos + r;
                float pen = GroundHeight(p.x, p.z) - p.y;
                if (pen <= 0f)
                {
                    gearGripped[i] = false;
                    continue;
                }

                contacts++;
                Vector3 n = GroundNormal(p.x, p.z);
                Vector3 vP = vel + Vector3.Cross(omega, r);
                float vn = Vector3.Dot(vP, n);
                if (!gearGripped[i])
                {
                    gearGripped[i] = true;
                    gearAnchors[i] = p;
                    maxClosing = Mathf.Max(maxClosing, -vn);
                }

                float normalLoad = Mathf.Max(0f, cfg.gearStiffness * pen * n.y - cfg.gearDamping * vn);

                // Friction: a spring from the grip point holds the skid still (static
                // friction); past mu*N the grip point is dragged along (sliding).
                Vector3 stretch = p - gearAnchors[i];
                stretch -= n * Vector3.Dot(stretch, n);
                Vector3 vt = vP - n * vn;
                Vector3 friction = -cfg.gearLateralStiffness * stretch - cfg.gearLateralDamping * vt;
                float frictionMag = friction.magnitude;
                float frictionMax = cfg.skidFrictionMu * normalLoad;
                if (frictionMag > frictionMax)
                {
                    friction *= frictionMax / Mathf.Max(frictionMag, 1e-6f);
                    gearAnchors[i] = p + friction.normalized * (frictionMax / cfg.gearLateralStiffness);
                }

                Vector3 f = n * normalLoad + friction;
                force += f;
                torque += Vector3.Cross(r, f);
            }

            // ---------------- Touchdown / crash verdicts ----------------
            if (contacts > 0 && contactCount == 0 && airTime > 0.5f)
                touchdownClosing = maxClosing;
            contactCount = contacts;

            if (maxClosing > cfg.crashImpactSpeed)
            {
                Crash("HARD IMPACT", maxClosing / (cfg.crashImpactSpeed * 2f));
                return;
            }
            if (contacts > 0 && up.y < Mathf.Cos(cfg.rolloverAngleDeg * Mathf.Deg2Rad))
            {
                Crash("ROLLOVER", 0.6f);
                return;
            }

            if (contacts > 0) { airTime = 0f; groundTime += dt; }
            else { groundTime = 0f; airTime += dt; }

            if (Phase == FlightPhase.Grounded && airTime > 0.5f)
            {
                Phase = FlightPhase.Airborne;
            }
            else if (Phase == FlightPhase.Airborne && groundTime > 0.25f)
            {
                Phase = FlightPhase.Grounded;
                state.NotifyLanded(touchdownClosing);
            }

            // ---------------- Integrate (semi-implicit Euler, body-frame inertia) ----------------
            vel += force / cfg.mass * dt;

            Vector3 tL = inv * torque;
            float ix = cfg.inertiaPitch, iy = cfg.inertiaYaw, iz = cfg.inertiaRoll;
            // Euler's rigid-body equations, including gyroscopic coupling.
            Vector3 wNew = new Vector3(
                wL.x + (tL.x - (iz - iy) * wL.y * wL.z) / ix * dt,
                wL.y + (tL.y - (ix - iz) * wL.z * wL.x) / iy * dt,
                wL.z + (tL.z - (iy - ix) * wL.x * wL.y) / iz * dt);
            wNew = Vector3.ClampMagnitude(wNew, 8f); // guards the integrator, far above any flyable rate
            omega = rot * wNew;

            pos += vel * dt;
            float spin = omega.magnitude;
            if (spin > 1e-7f)
                rot = (Quaternion.AngleAxis(spin * dt * Mathf.Rad2Deg, omega / spin) * rot).normalized;
        }

        /// <summary>Anything other than the skids touching the ground ends the flight.</summary>
        private void CheckAirframeStrike()
        {
            for (int i = 0; i < cfg.strikePoints.Length; i++)
            {
                Vector3 p = pos + rot * cfg.strikePoints[i];
                if (p.y < GroundHeight(p.x, p.z))
                {
                    Crash("AIRFRAME STRIKE", Mathf.Clamp01(vel.magnitude / 20f));
                    return;
                }
            }

            if (rotorOmega < cfg.RotorOmegaNominal * 0.15f) return;
            float tipRadius = cfg.rotorRadius * 0.95f;
            for (int k = 0; k < 4; k++)
            {
                float ang = k * Mathf.PI * 0.5f;
                Vector3 local = new Vector3(Mathf.Cos(ang) * tipRadius, cfg.hubHeight, Mathf.Sin(ang) * tipRadius);
                Vector3 p = pos + rot * local;
                if (p.y < GroundHeight(p.x, p.z))
                {
                    Crash("BLADE STRIKE", 1f);
                    return;
                }
            }
        }

        /// <summary>Airframe, skids and the rotor disc (sampled on two rings) must stay clear of obstacles.</summary>
        private void CheckObstacles()
        {
            for (int i = 0; i < cfg.strikePoints.Length; i++)
                if (ObstacleWorld.Overlaps(pos + rot * cfg.strikePoints[i])) { Crash("OBSTACLE", 1f); return; }
            for (int i = 0; i < cfg.gearPoints.Length; i++)
                if (ObstacleWorld.InWater(pos + rot * cfg.gearPoints[i])) { Crash("DITCHED", 0.6f); return; }
            for (int i = 0; i < cfg.gearPoints.Length; i++)
                if (ObstacleWorld.Overlaps(pos + rot * cfg.gearPoints[i])) { Crash("OBSTACLE", 1f); return; }

            const int ringPoints = 16;
            for (int ring = 0; ring < 2; ring++)
            {
                float radius = cfg.rotorRadius * (ring == 0 ? 0.95f : 0.5f);
                for (int k = 0; k < ringPoints; k++)
                {
                    float ang = k * (2f * Mathf.PI / ringPoints);
                    Vector3 local = new Vector3(Mathf.Cos(ang) * radius, cfg.hubHeight, Mathf.Sin(ang) * radius);
                    if (ObstacleWorld.Overlaps(pos + rot * local)) { Crash("ROTOR STRIKE", 1f); return; }
                }
            }
        }

        public void Crash(string reason, float severity)
        {
            if (Phase == FlightPhase.Crashed) return;
            Phase = FlightPhase.Crashed;

            vel = Vector3.zero;
            omega = Vector3.zero;
            engineRequested = false;
            engineTorque = 0f;

            // Keep the wreck on the surface rather than buried in the hill.
            float minY = GroundHeight(pos.x, pos.z) + cfg.gearHeight * 0.5f;
            if (pos.y < minY) pos.y = minY;
            prevPos = pos;
            prevRot = rot;

            state.engineOn = false;
            state.crashed = true;
            state.crashReason = reason;
            state.NotifyCrash(Mathf.Clamp01(severity));
        }

        // ============================= CONTROL LAWS =============================

        /// <summary>
        /// The sprung collective: turns the pilot's -1..1 input into lever position.
        /// Neutral gives hover power. With Auto-Hover on, neutral also holds height at
        /// low speed; at speed a nose-down craft needs a bump of collective, as in WARDOGS.
        /// </summary>
        private float CollectiveLever(float dt, float rhoRatio, float hSpeed, float upY, bool grounded)
        {
            float input = Mathf.Clamp(collectiveCmd, -1f, 1f);
            bool neutral = Mathf.Abs(input) < 0.05f;
            float hover = cfg.HoverCollective(rhoRatio);
            float target;
            if (grounded && input < 0.05f)
            {
                target = 0f; // sit firmly on the skids
            }
            else if (input >= 0f)
            {
                target = Mathf.Lerp(hover, 1f, input);
            }
            else
            {
                float low = Envelope ? hover * cfg.envelopeMinCollective : 0f;
                target = Mathf.Lerp(hover, low, -input);
            }

            if (neutral && !grounded && AutoHover)
            {
                float slow = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 22f, hSpeed));
                // Hands off the cyclic as well: braking to a hover should not balloon.
                slow = Mathf.Max(slow, Mathf.Clamp01((handsOffTime - cfg.hoverAssistDelay) / 0.8f));
                float tilt = hover * (1f / Mathf.Clamp(upY, 0.6f, 1f) - 1f);
                target += slow * (Mathf.Clamp(-cfg.heightHoldGain * vel.y, -0.35f, 0.35f) + tilt);
            }
            leverPos = Mathf.MoveTowards(leverPos, Mathf.Clamp01(target), cfg.collectiveLeverSpeed * dt);
            return leverPos;
        }

        /// <summary>
        /// Stability assist: the stick moves the attitude being held, at a set rate,
        /// and releasing it leaves the attitude where it is. Auto-Hover then takes
        /// over once the pilot has been hands-off for a moment, braking to a hover.
        /// </summary>
        private void StabilityAssist(float dt, float stickPitch, float stickRoll, float pitchDown, float bankRight,
                                     Vector3 wL, Vector3 fwd, out float uP, out float uR)
        {
            targetPitch += stickPitch * cfg.pitchRateMaxDeg * Mathf.Deg2Rad * dt;
            targetBank += stickRoll * cfg.rollRateMaxDeg * Mathf.Deg2Rad * dt;

            bool handsOff = Mathf.Abs(stickPitch) < 0.03f && Mathf.Abs(stickRoll) < 0.03f && Mathf.Abs(collectiveCmd) < 0.05f;
            handsOffTime = handsOff ? handsOffTime + dt : 0f;
            if (AutoHover && handsOffTime > cfg.hoverAssistDelay)
            {
                Vector3 flatFwd = new Vector3(fwd.x, 0f, fwd.z);
                if (flatFwd.sqrMagnitude > 1e-6f)
                {
                    flatFwd.Normalize();
                    Vector3 flatRight = new Vector3(flatFwd.z, 0f, -flatFwd.x);
                    float lim = cfg.hoverAssistMaxDeg * Mathf.Deg2Rad;
                    float kv = cfg.hoverAssistDegPerMs * Mathf.Deg2Rad;
                    float ease = Mathf.Clamp01((handsOffTime - cfg.hoverAssistDelay) / 0.8f);
                    float slew = cfg.hoverAssistSlewDeg * Mathf.Deg2Rad * ease * dt;
                    targetPitch = Mathf.MoveTowards(targetPitch, Mathf.Clamp(-kv * Vector3.Dot(vel, flatFwd), -lim, lim), slew);
                    // At speed just level the wings; leaning against sideslip there would start a turn.
                    float side = Mathf.Clamp(-kv * Vector3.Dot(vel, flatRight), -lim, lim)
                               * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 20f, Mathf.Abs(Vector3.Dot(vel, flatFwd)))));
                    targetBank = Mathf.MoveTowards(targetBank, side, slew);
                }
            }

            // Without the envelope limiter only the gimbal-lock poses are off limits.
            float maxPitch = (Envelope ? cfg.envelopePitchDeg : 80f) * Mathf.Deg2Rad;
            float maxBank = (Envelope ? cfg.envelopeBankDeg : 80f) * Mathf.Deg2Rad;
            targetPitch = Mathf.Clamp(targetPitch, -maxPitch, maxPitch);
            targetBank = Mathf.Clamp(targetBank, -maxBank, maxBank);
            // Never let the held attitude run far ahead of the airframe.
            const float lead = 25f * Mathf.Deg2Rad;
            targetPitch = Mathf.Clamp(targetPitch, pitchDown - lead, pitchDown + lead);
            targetBank = Mathf.Clamp(targetBank, bankRight - lead, bankRight + lead);

            float eP = targetPitch - pitchDown;
            float eR = targetBank - bankRight;
            // Trim only near the target: winding up during a big swing would overshoot the limits.
            // Unwinding is always allowed.
            const float trimZone = 15f * Mathf.Deg2Rad;
            if (Mathf.Abs(eP) < trimZone || eP * sasIntPitch < 0f) sasIntPitch = Mathf.Clamp(sasIntPitch + eP * cfg.sasIntegralGain * dt, -0.8f, 0.8f);
            if (Mathf.Abs(eR) < trimZone || eR * sasIntRoll < 0f) sasIntRoll = Mathf.Clamp(sasIntRoll + eR * cfg.sasIntegralGain * dt, -0.8f, 0.8f);
            uP = cfg.sasAttitudeGain * eP + sasIntPitch - cfg.sasRateGain * wL.x;
            uR = cfg.sasAttitudeGain * eR + sasIntRoll + cfg.sasRateGain * wL.z;
        }

        // ============================= HELPERS =============================

        private static float GroundHeight(float x, float z)
        {
            return TerrainSampler.Instance != null ? TerrainSampler.Instance.SampleHeight(x, z) : 0f;
        }

        private static Vector3 GroundNormal(float x, float z)
        {
            return TerrainSampler.Instance != null ? TerrainSampler.Instance.SampleNormal(x, z) : Vector3.up;
        }

        private void PublishState(float tick)
        {
            Vector3 fwd = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;
            Vector3 up = rot * Vector3.up;
            float rhoRatio = cfg.DensityAt(pos.y) / cfg.airDensitySeaLevel;
            Vector3 airVel = vel - wind;

            state.velocity = vel;
            state.airspeed = airVel;
            state.ias = airVel.magnitude * Mathf.Sqrt(Mathf.Max(rhoRatio, 0.05f));
            state.groundSpeed = new Vector2(vel.x, vel.z).magnitude;
            state.verticalSpeed = vel.y;
            state.altitudeMSL = pos.y;
            state.altitudeAGL = Mathf.Max(0f, pos.y - cfg.gearHeight - GroundHeight(pos.x, pos.z));
            state.pitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            state.rollDeg = Mathf.Atan2(-right.y, up.y) * Mathf.Rad2Deg;
            float heading = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            state.headingDeg = heading < 0f ? heading + 360f : heading;

            // Load factor felt on board: acceleration minus gravity, in g.
            Vector3 accel = (vel - velAtTickStart) / Mathf.Max(tick, 1e-4f);
            state.gForce = Phase == FlightPhase.Crashed ? 1f : (accel + Vector3.up * cfg.gravity).magnitude / cfg.gravity;

            float rpmFrac = rotorOmega / cfg.RotorOmegaNominal;
            state.rotorRPM = rpmFrac * cfg.rotorRPMNominal;
            state.rotorRPMFraction = rpmFrac;
            state.collective = leverPos;
            state.collectiveInput = Mathf.Clamp(collectiveCmd, -1f, 1f);
            state.cyclicPitch = cyclicPitchCmd;
            state.cyclicRoll = cyclicRollCmd;
            state.diskPitchDeg = diskA1 * Mathf.Rad2Deg;
            state.diskRollDeg = diskB1 * Mathf.Rad2Deg;
            state.tailRotorCommand = tailCommand;
            state.stability = Stability;
            state.autoHover = AutoHover;
            state.envelope = Envelope;
            state.turnCoordination = TurnCoordination;

            state.grounded = Phase == FlightPhase.Grounded;
            state.inAutorotation = !state.engineOn && Phase == FlightPhase.Airborne;
            state.lowRotorRpm = Phase == FlightPhase.Airborne && rpmFrac < cfg.lowRpmWarning;
            if (Phase == FlightPhase.Crashed)
            {
                state.enginePowerKw = 0f;
                state.torqueFraction = 0f;
                state.vrsIntensity = 0f;
            }
        }
    }
}
