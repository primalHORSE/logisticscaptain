#define LS_TMPDEBUG
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Helicopter flight model. Fixed-step, sub-stepped semi-implicit integration
    /// of 6-DOF rigid body dynamics with:
    ///  - turboshaft engine + governor (collective is the power lever)
    ///  - rotor RPM / drivetrain energy dynamics (torque reaction)
    ///  - thrust vector from tilted rotor disk (cyclic) with ground effect
    ///  - vortex ring state, near-Vne soft limit, windmill braking
    ///  - autorotation when the engine quits
    ///  - tail surfaces for weathervaning and pendulum stability
    ///  - tail rotor yaw authority (pedals) against main rotor reaction torque
    ///  - skid gear springs, skidding friction, crash / safe-landing detection
    /// Terrain is NOT a physical blocker: the craft uses an explicit gear/raycast
    /// ground model, and its collider is a trigger (hard-hit detection only).
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class HelicopterFlightModel : MonoBehaviour
    {
        public enum FlightPhase { SpinningUp, Airborne, Grounded, Crashed }

        [Header("References")]
        public FlightState state;
        public HelicopterConfig cfg;

        [Header("Simulation")]
        public int subSteps = 4;
        public bool simEnabled = true;

        // Pilot commands (written by FlightControls / autopilot)
        public float collectiveCmd;      // 0..1
        public float cyclicPitchCmd;     // +1 = forward cyc (nose down, fly forward)
        public float cyclicRollCmd;      // +1 = roll right
        public float pedalCmd;           // +1 = right pedal (nose right)
        public bool engineMaster = true;

        public FlightPhase Phase { get; private set; } = FlightPhase.SpinningUp;

        // ---- Debug recording (DevTools / stability analysis) ----
        // When enabled, Step() stashes its last-substep force breakdown and
        // FixedUpdate() appends one CSV-ish line per physics tick so a crash
        // sequence can be inspected after the fact.
        public bool recordDebugSamples;
        [System.NonSerialized] public System.Text.StringBuilder DebugLog;
        private Vector3 dbgForceW, dbgTorqueW, dbgWind;
        // Force components (world) from the last substep, for divergence forensics
        private Vector3 dbgThrustW, dbgDragW;
        // Torque term contributions (world) from the last substep
        private float dbgTailY, dbgFinY, dbgStabX, dbgDampX, dbgDampY, dbgDampZ, dbgLevelX, dbgLevelZ;
        private float dbgDiskPitch, dbgDiskRoll, dbgWLocalX, dbgWLocalY, dbgWLocalZ;

        public void ClearDebugLog()
        {
            if (DebugLog == null) DebugLog = new System.Text.StringBuilder();
            else DebugLog.Clear();
        }

        // Rotor state
        private float rotorRPM;
        private float diskPitchDeg;      // + = disk tilted forward
        private float diskRollDeg;
        private float powerKw;
        private float tailRotorPitch;    // -1..1

        private Rigidbody rb;
        private Vector3 airVel;
        private Vector3 prevVelocity;
        private float airTime;
        private bool groundedThisStep;
        private float crashCooldown;
        private bool landingAnnounced;
        private float gearYawBrakeY;   // world-yaw-rate brake torque accumulated by gear contact this step

        private const float FullCollectiveCt = 0.62f; // CurrentThrustCoefficient at 100% coll., nominal RPM

        private void Awake()
        {
            if (state == null) state = FindObjectOfType<FlightState>();
            if (cfg == null) cfg = state != null ? state.config : new HelicopterConfig();
            rb = GetComponent<Rigidbody>();
            if (state != null) state.body = rb; // mission & HUD read state.body.linearVelocity
            rb.mass = cfg.mass;
            rb.useGravity = false;               // gravity applied in integration
            rb.angularDamping = 0f;
            rb.linearDamping = 0f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.centerOfMass = cfg.cgOffset;
            // Terrain contact is handled by the analytic gear model, so any collider
            // on this body must not double-collide: use a disabled trigger proxy.
            var proxy = GetComponent<SphereCollider>();
            if (proxy == null) proxy = gameObject.AddComponent<SphereCollider>();
            proxy.isTrigger = true;              // no physical resolution against terrain
            proxy.enabled = false;               // physics handled analytically (gear/terrain raycasts)

            rotorRPM = cfg.rotorRPMNominal * 0.05f; // starts cold; governor spools it up
            powerKw = 0f;
            Phase = FlightPhase.Grounded;
        }

        private void Start()
        {
            if (state == null) state = FindObjectOfType<FlightState>();
            state.engineOn = true;
            // Spawn on the origin landing pad. The terrain is built in Awake
            // (TerrainGenerator has execution order -100), so it is ready here.
            // Without this the craft simulates from wherever the scene left it
            // (e.g. underground at the origin), and the gear model tumbles it
            // before the pilot ever touches the controls.
            Restart();
        }

        public void Restart()
        {
            Vector2 pad = TerrainGenerator.OriginPad; // flattened origin pad (0,0)
            float y = TerrainSampler.Instance != null
                ? TerrainSampler.Instance.SampleHeight(pad) + cfg.gearHeight + 0.05f
                : cfg.gearHeight + 0.05f;
            transform.SetPositionAndRotation(new Vector3(pad.x, y, pad.y), Quaternion.identity);
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rotorRPM = cfg.rotorRPMNominal * 0.05f;
            powerKw = 0f;
            diskPitchDeg = diskRollDeg = tailRotorPitch = 0f;
            collectiveCmd = 0f; cyclicPitchCmd = 0f; cyclicRollCmd = 0f; pedalCmd = 0f;
            engineMaster = true;
            state.engineOn = true;
            state.fuelKg = 260f;
            state.vrsIntensity = 0f;
            state.stallWarning = 1f;
            crashCooldown = 1f;
            airTime = 0f;
            landingAnnounced = false;
            Phase = GroundedPhase();
        }

        private HelicopterFlightModel.FlightPhase GroundedPhase() => HelicopterFlightModel.FlightPhase.Grounded;

        private void FixedUpdate()
        {
            if (!simEnabled) return;
            float dt = Time.fixedDeltaTime / subSteps;
#if LS_TMPDEBUG
            var _rbD = rb; var _vBefore = _rbD.linearVelocity; var _wBefore = _rbD.angularVelocity; var _pBefore = _rbD.position; var _t0 = Time.time;
#endif
            for (int i = 0; i < subSteps && Phase != FlightPhase.Crashed; i++)
                Step(dt);
#if LS_TMPDEBUG
            if (Time.time < 2f)
            {
                System.IO.File.AppendAllText("/tmp/ls_eval/fixdbg.log", string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "FixedUpdate t={0:F3} dt={1:F4} sub={2} mass={3} I={4},{5},{6} vBefore=({7:F3},{8:F3},{9:F3}) vAfter=({10:F3},{11:F3},{12:F3}) dv=({13:F3},{14:F3},{15:F3}) wBefore=({16:F3},{17:F3},{18:F3}) wAfter=({19:F3},{20:F3},{21:F3}) dw=({22:F3},{23:F3},{24:F3}) posBefore=({25:F2},{26:F2},{27:F2}) posAfter=({28:F2},{29:F2},{30:F2})\n",
                    Time.time, Time.fixedDeltaTime, subSteps, _rbD.mass, cfg.inertiaPitch, cfg.inertiaYaw, cfg.inertiaRoll,
                    _vBefore.x, _vBefore.y, _vBefore.z, _rbD.linearVelocity.x, _rbD.linearVelocity.y, _rbD.linearVelocity.z,
                    _rbD.linearVelocity.x - _vBefore.x, _rbD.linearVelocity.y - _vBefore.y, _rbD.linearVelocity.z - _vBefore.z,
                    _wBefore.x, _wBefore.y, _wBefore.z, _rbD.angularVelocity.x, _rbD.angularVelocity.y, _rbD.angularVelocity.z,
                    _rbD.angularVelocity.x - _wBefore.x, _rbD.angularVelocity.y - _wBefore.y, _rbD.angularVelocity.z - _wBefore.z,
                    _pBefore.x, _pBefore.y, _pBefore.z, _rbD.position.x, _rbD.position.y, _rbD.position.z));
            }
#endif
            KickWatch.Probe("FM.FixedUpdate");
            if (recordDebugSamples && Phase != FlightPhase.Crashed)
            {
                if (DebugLog == null) DebugLog = new System.Text.StringBuilder();
                var v = rb.linearVelocity;
                var w = rb.angularVelocity;
                var e = transform.localEulerAngles;
                DebugLog.AppendLine(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "t={0:F3} ph={1} pos={2:F1},{3:F1},{4:F1} agl={5:F1} vel={6:F2},{7:F2},{8:F2} rate={9:F3},{10:F3},{11:F3} eul={12:F1},{13:F1},{14:F1} wind={15:F2},{16:F2},{17:F2} frc={18:F0},{19:F0},{20:F0} trq={21:F0},{22:F0},{23:F0} vrs={24:F2} ias={25:F1} col={26:F2} rpm={27:F0} thr={28:F0},{29:F0},{30:F0} drg={31:F0},{32:F0},{33:F0} dsk={34:F1},{35:F1} wl={36:F3},{37:F3},{38:F3} tqp={39:F0},{40:F0},{41:F0},{42:F0},{43:F0},{44:F0},{45:F0},{46:F0} dly={47:F2},dcr={48:F2},dpd={49:F2}",
                    Time.time, Phase, transform.position.x, transform.position.y, transform.position.z,
                    state.altitudeAGL, v.x, v.y, v.z, w.x, w.y, w.z, e.x, e.z, e.y,
                    dbgWind.x, dbgWind.y, dbgWind.z, dbgForceW.x, dbgForceW.y, dbgForceW.z,
                    dbgTorqueW.x, dbgTorqueW.y, dbgTorqueW.z, state.vrsIntensity, state.ias, collectiveCmd, state.rotorRPM,
                    dbgThrustW.x, dbgThrustW.y, dbgThrustW.z, dbgDragW.x, dbgDragW.y, dbgDragW.z,
                    dbgDiskPitch, dbgDiskRoll, dbgWLocalX, dbgWLocalY, dbgWLocalZ,
                    dbgTailY, dbgFinY, dbgStabX, dbgDampX, dbgDampY, dbgDampZ, dbgLevelX, dbgLevelZ,
                    cyclicPitchCmd, cyclicRollCmd, pedalCmd));
            }
            PublishState();
        }

        // ============================= CORE INTEGRATION =============================

        private void Step(float dt)
        {
            if (crashCooldown > 0f) crashCooldown -= dt;

            UpdateEngine(dt);
            UpdateCyclic(dt);
            tailRotorPitch = Mathf.MoveTowards(tailRotorPitch, Mathf.Clamp(pedalCmd, -1f, 1f), dt * 5f);

            Vector3 pos = transform.position;
            float rho = cfg.DensityAt(pos.y);
            float rhoRatio = rho / cfg.airDensitySeaLevel;
            state.rotorRhoAir = rhoRatio;

            float turb = 0f;
            Vector3 wind = WindSampler.Instance != null ? WindSampler.Instance.GetWind(pos, out turb) : Vector3.zero;
            state.turbulence = turb;
            state.windAtCraft = wind;
            airVel = rb.linearVelocity - wind;
            state.airspeed = airVel;
            state.ias = airVel.magnitude * Mathf.Sqrt(Mathf.Max(rhoRatio, 0.05f));

            // ---- Ground proximity / contact (analytic) ----
            ComputeContactInfo(out float agl, out float sinkRate, out bool anyContact);
            state.altitudeAGL = agl;
            // NOTE: airTime is cleared only after ComputeGearForces below, so the
            // touchdown verdict there can see how long the craft was airborne.
            groundedThisStep = anyContact;
            if (!anyContact)
                airTime += dt;

            // Takeoff: clean lift-off (no contact) for a moment → Airborne
            if (Phase != FlightPhase.Crashed && Phase != FlightPhase.Airborne && !anyContact && airTime > 1.5f)
            {
                Phase = FlightPhase.Airborne;
                landingAnnounced = false; // allow the next touchdown to announce
            }

            // ---- Forces ----
            Vector3 thrustLocal = ComputeRotorThrust(rhoRatio, agl, sinkRate, out float vrs);
            state.vrsIntensity = vrs;
            state.inAutorotation = !state.engineOn && Phase != FlightPhase.Crashed && Phase != FlightPhase.Grounded;

            Vector3 force = transform.rotation * thrustLocal;
            force += Vector3.down * (cfg.mass * cfg.gravity);
            force += ComputeAeroDrag(rho);
            gearYawBrakeY = 0f;
            if (anyContact) force += ComputeGearForces(dt);
            if (anyContact) airTime = 0f;
            force += SampleBuffetForce(vrs);

            // ---- Torques ----
            Vector3 torque = ComputeTailYawTorque();
            torque += ComputeStabilityTorques(rho);
            torque += SampleBuffetTorque(vrs);
            torque.y += gearYawBrakeY; // skid friction against residual yaw while grounded

            if (recordDebugSamples)
            {
                dbgForceW = force;
                dbgTorqueW = torque;
                dbgWind = wind;
                dbgThrustW = transform.rotation * thrustLocal;
                dbgDragW = ComputeAeroDrag(rho); // logged again for decomposition; cheap
                Vector3 wl = transform.InverseTransformDirection(rb.angularVelocity);
                dbgDiskPitch = diskPitchDeg; dbgDiskRoll = diskRollDeg;
                dbgWLocalX = wl.x; dbgWLocalY = wl.y; dbgWLocalZ = wl.z;
            }

            // ---- Semi-implicit Euler ----
            prevVelocity = rb.linearVelocity;
            // If this substep's force evaluation ended the flight (Crash anchored and
            // zeroed the rigidbody), do not apply forces on top of the wreck.
            if (Phase != FlightPhase.Crashed)
            {
                rb.linearVelocity += (force / cfg.mass) * dt;
                // Unity axes: x = pitch, y = yaw, z = roll.
                rb.angularVelocity += new Vector3(
                    torque.x / cfg.inertiaPitch,
                    torque.y / cfg.inertiaYaw,
                    torque.z / cfg.inertiaRoll) * dt;
                // Hard rate governor: protects the integrator from runaway states.
                const float maxRate = 6f; // rad/s per axis
                rb.angularVelocity = Vector3.ClampMagnitude(rb.angularVelocity, maxRate);
            }
        }

        private void ComputeContactInfo(out float agl, out float sinkRate, out bool anyContact)
        {
            agl = -1f;
            sinkRate = 0f;
            anyContact = false;

            if (TerrainSampler.Instance == null) return;

            for (int i = 0; i < cfg.gearPoints.Length; i++)
            {
                Vector3 gp = transform.TransformPoint(cfg.gearPoints[i]);
                float groundY = TerrainSampler.Instance.SampleHeight(gp.x, gp.z);
                // Gear points are already the skid-tip contacts (local y = -gearHeight),
                // so penetration is simply ground minus gear-point height. Adding
                // gearHeight here as well double-counted it and buried the craft
                // ~0.95 m in the ground at rest.
                if (groundY - gp.y > 0f)
                {
                    anyContact = true;
                    break;
                }
            }

            Vector3 vAtCraft = rb.linearVelocity + Vector3.Cross(rb.angularVelocity, transform.position - rb.worldCenterOfMass);
            sinkRate = Mathf.Max(0f, -Vector3.Dot(vAtCraft, Vector3.up));

            if (!anyContact)
            {
                float groundH = TerrainSampler.Instance.SampleHeight(transform.position.x, transform.position.z);
                agl = Mathf.Max(transform.position.y - (groundH + cfg.gearHeight), 0f);
            }
            else
            {
                agl = 0f;
            }
        }

        // ============================= ENGINE / GOVERNOR =============================

        private void UpdateEngine(float dt)
        {
            float rotorOmega = rotorRPM * 2f * Mathf.PI / 60f;
            float pRequired = ComputeRotorPowerDemand();

            if (state.engineOn && Phase != FlightPhase.Crashed)
            {
                // Fuel burn, ~0.32 kg/MWh at cruise power
                state.fuelKg = Mathf.Max(0f, state.fuelKg - powerKw * 0.32f * (dt / 3600f));
                if (state.fuelKg <= 0f)
                {
                    state.engineOn = false;
                    state.NotifyEngineFailure();
                }
            }

            float engineRunning = state.engineOn && engineMaster && Phase != FlightPhase.Crashed ? 1f : 0f;

            float targetPower;
            if (engineRunning < 0.5f)
            {
                targetPower = 0f;
            }
            else
            {
                // Governor: hold nominal RPM against aerodynamic load.
                float rpmErr = (cfg.rotorRPMNominal - rotorRPM) / cfg.rotorRPMNominal;
                float demand = pRequired * (1.02f + collectiveCmd * 0.15f) + rpmErr * cfg.engineMaxPower * 1000f * 0.5f;
                targetPower = Mathf.Clamp(demand / 1000f, cfg.engineMaxPower * cfg.idlePowerFraction, cfg.engineMaxPower);
            }

            powerKw = Mathf.MoveTowards(powerKw, targetPower, cfg.engineMaxPower * cfg.engineSpoolRate * dt);
            state.enginePowerKw = powerKw;

            // Drivetrain energy balance: I*omega*omegaDot = P_engine*eta - P_aero
            float pNet = engineRunning * powerKw * 1000f * 0.97f - pRequired;

            // Autorotation: descending air through the disk drives the rotor back up
            if (state.inAutorotation)
            {
                float sink = Mathf.Max(0f, -rb.linearVelocity.y);
                pNet += sink * (0.4f + collectiveCmd) * pRequired * 1.2f;
            }

            if (rotorOmega > 1f)
            {
                float omegaDot = pNet / (cfg.rotorInertia * 9.8f * rotorOmega);
                rotorRPM = Mathf.Clamp(rotorRPM + omegaDot * 60f / (2f * Mathf.PI) * dt, 0f, cfg.rotorRPMNominal * 1.3f);
            }

            state.rotorRPM = rotorRPM;
            state.torqueNm = pRequired / Mathf.Max(rotorOmega, 1f) / 1000f; // kNm for display
            float rpmFrac = rotorRPM / cfg.rotorRPMNominal;
            state.stallWarning = Mathf.Clamp01((cfg.stallWarningRPM - rpmFrac) / 0.2f);
        }

        /// <summary>Aerodynamic shaft power the rotor must absorb (W).</summary>
        private float ComputeRotorPowerDemand()
        {
            float rho = cfg.DensityAt(transform.position.y);
            float rhoRatio = rho / cfg.airDensitySeaLevel;
            float area = Mathf.PI * cfg.rotorRadius * cfg.rotorRadius;
            float tipSpeed = cfg.rotorRadius * cfg.rotorRPMNominal * 2f * Mathf.PI / 60f;
            float rpmFrac = Mathf.Clamp(rotorRPM / cfg.rotorRPMNominal, 0.05f, 1.3f);

            float ct = CurrentThrustCoefficient();
            float thrust = ct / FullCollectiveCt * cfg.maxThrust * rhoRatio * rpmFrac * rpmFrac;

            // Induced power (momentum theory)
            float inducedVel = Mathf.Sqrt(Mathf.Max(thrust, 0f) / (2f * rho * area));
            float pInduced = thrust * inducedVel;

            // Profile power (blade drag), grows rapidly with pitch and tip speed
            float pProfile = cfg.rotorBladeDragCoef * rho * area * Mathf.Pow(tipSpeed, 3)
                             * Mathf.Pow(rpmFrac, 3) * (0.45f + collectiveCmd * 2.4f);

            return pInduced + pProfile;
        }

        /// <summary>Non-dimensional thrust coefficient from blade pitch (collective + RPM).
        /// Normalized so 100% collective at nominal RPM equals exactly FullCollectiveCt.</summary>
        private float CurrentThrustCoefficient()
        {
            float beta = 4f + collectiveCmd * 16f; // effective blade pitch, deg
            float t = beta / 20f;                  // 0.2 at idle .. 1.0 at full collective
            t *= Mathf.Pow(Mathf.Clamp(rotorRPM / cfg.rotorRPMNominal, 0f, 1.3f), 1.6f);
            return t * FullCollectiveCt;
        }

        // ============================= ROTOR DISK (CYCLIC) =============================

        private void UpdateCyclic(float dt)
        {
            float targetPitch = Mathf.Clamp(cyclicPitchCmd, -1f, 1f) * cfg.cyclicTiltMaxPitch * 0.35f;
            float targetRoll = Mathf.Clamp(cyclicRollCmd, -1f, 1f) * cfg.cyclicTiltMaxRoll * 0.35f;

            // Authority fades with low rotor RPM
            float auth = Mathf.Clamp01(rotorRPM / cfg.rotorRPMNominal * 1.15f);
            float step = cfg.cyclicAuthority * dt;
            diskPitchDeg = Mathf.MoveTowards(diskPitchDeg, targetPitch * auth, cfg.cyclicTiltMaxPitch * step);
            diskRollDeg = Mathf.MoveTowards(diskRollDeg, targetRoll * auth, cfg.cyclicTiltMaxRoll * step);

            state.bladeBeta = diskPitchDeg;
            state.bladeGamma = diskRollDeg;
        }

        /// <summary>Thrust vector in body space from the tilted rotor disk.</summary>
        private Vector3 ComputeRotorThrust(float rhoRatio, float agl, float sink, out float vrs)
        {
            float tMax = cfg.MaxThrustAtDensity(rhoRatio);
            float thrust = CurrentThrustCoefficient() / FullCollectiveCt * tMax;
            thrust = Mathf.Clamp(thrust, 0f, tMax * 1.2f);

            // Ground effect: extra lift from reduced induced flow
            float ge = 1f;
            float geRange = cfg.rotorRadius * cfg.groundEffectRange;
            if (agl >= 0f && agl < geRange)
            {
                float proximity = 1f - agl / geRange;
                ge = 1f + cfg.groundEffectBonus * proximity * proximity;
            }

            // Vortex ring state: descending into own downwash column
            float discArea = Mathf.PI * cfg.rotorRadius * cfg.rotorRadius;
            float inducedVel = Mathf.Sqrt(Mathf.Max(thrust, 0f) / (2f * cfg.airDensitySeaLevel * rhoRatio * discArea));
            float sinkRatio = sink / Mathf.Max(inducedVel * 1.6f, 3f);
            float speed = rb.linearVelocity.magnitude;
            vrs = Mathf.Clamp01((sinkRatio - 0.55f) * 1.6f)
                * Mathf.Clamp01(1f - speed / 28f)
                * Mathf.Clamp01(1.05f - collectiveCmd * 0.8f);

            // Near-Vne soft limit (retreating blade compressibility)
            float iasFrac = state.ias / cfg.maxIAS;
            thrust *= 1f - Mathf.Pow(Mathf.Clamp01((iasFrac - 0.85f) / 0.25f), 2f) * 0.25f;

            Quaternion diskTilt = Quaternion.Euler(diskPitchDeg, 0f, diskRollDeg);
            return diskTilt * Vector3.up * (thrust * ge * (1f - vrs * 0.35f));
        }

        // ============================= AERODYNAMICS =============================

        private Vector3 ComputeAeroDrag(float rho)
        {
            Vector3 vLocal = transform.InverseTransformDirection(airVel);

            // Root drag, quadratic per body axis (fuselage + skids).
            // Body-local axes here: x = lateral, y = up, z = nose-forward (nose is +Z).
            // Side-on area (x) covers fuselage + skid rails; frontal area (z) is smaller.
            Vector3 f = Vector3.zero;
            f.x = -Mathf.Sign(vLocal.x) * 0.5f * rho * cfg.dragAreaSide * vLocal.x * vLocal.x;
            f.y = -Mathf.Sign(vLocal.y) * 0.5f * rho * cfg.dragAreaVert * vLocal.y * vLocal.y;
            f.z = -Mathf.Sign(vLocal.z) * 0.5f * rho * cfg.dragAreaFwd * vLocal.z * vLocal.z * 0.55f;

            // Rotor windmill-brake drag: in descent steeper than inflow the disk acts as a
            // drag plate, limiting autorotation descent to ~20 m/s instead of free-fall.
            // Thresholded so it never fights climb or shallow powered descents.
            float sinkExcess = Mathf.Max(0f, -vLocal.y - 5f) * Mathf.Max(0.2f, 1.4f - collectiveCmd);
            float discArea = Mathf.PI * cfg.rotorRadius * cfg.rotorRadius;
            f.y += 0.5f * rho * sinkExcess * sinkExcess * discArea * 0.85f;

            return transform.TransformDirection(f);
        }

        /// <summary>Tail surfaces give weathervaning; angular damping keeps rates sane.</summary>
        private Vector3 ComputeStabilityTorques(float rho)
        {
            Vector3 vLocal = transform.InverseTransformDirection(airVel);
            Vector3 torqueLocal = Vector3.zero;

            float tailArm = cfg.tailBoomLength * 0.55f; // m behind CG

            // Vertical fin: resists sideslip (aligns nose with relative wind in yaw).
            // Body axes: x = lateral, z = nose-forward — a fin feels SIDEWAYS flow.
            // Sign: slipping right (vLocal.x > 0) gives +Y torque = nose-right yaw,
            // verified stable in flight (negating it inverts weathervaning and diverges).
            float finForce = 0.5f * rho * 2.4f * vLocal.x * Mathf.Abs(vLocal.x);
            torqueLocal.y += finForce * tailArm;
            if (recordDebugSamples) dbgFinY = finForce * tailArm;

            // Tail boom vertical surface: pitch alignment into climb/descent flow
            float stabForce = 0.5f * rho * 1.4f * vLocal.y * Mathf.Abs(vLocal.y);
            torqueLocal.x += -stabForce * tailArm;
            if (recordDebugSamples) dbgStabX = -stabForce * tailArm;

            // Angular damping (must be evaluated in body frame: torque is local)
            Vector3 wLocal = transform.InverseTransformDirection(rb.angularVelocity);
            torqueLocal.y += -wLocal.y * cfg.yawDamping * 6500f;
            torqueLocal.x += -wLocal.x * 1600f;
            torqueLocal.z += -wLocal.z * 1600f;
            if (recordDebugSamples) { dbgDampX = -wLocal.x * 1600f; dbgDampY = -wLocal.y * cfg.yawDamping * 6500f; dbgDampZ = -wLocal.z * 1600f; }

            // Rotor-disk self-leveling: a tilted rotor disk (and the thrust it carries)
            // gives a pendulum-hang restoring moment toward level, plus gyroscopic rate
            // damping, so the craft settles into hands-off stability. Scaled by rotor RPM
            // so it fades on the ground and during engine-out (autorotation keeps flying).
            // Attenuated on the ground: gear contact there already handles rest stability.
            float rotorFrac = Mathf.Clamp01(rotorRPM / cfg.rotorRPMNominal);
            float gearAttenuation = groundedThisStep ? 0.25f : 1f;
            float pitchRad = WrapAngleRad(transform.localEulerAngles.x);
            float rollRad = WrapAngleRad(transform.localEulerAngles.z);
            // levelGain is now a 0..1 envelope (rotor spooled + airborne); stiffness and
            // rate damping are direct torque coefficients in Hz-style N·m units from config.
            float levelGain = rotorFrac * gearAttenuation;
            torqueLocal.x += -pitchRad * cfg.pitchRollStiffness * levelGain - wLocal.x * cfg.attitudeRateDamping * levelGain;
            torqueLocal.z += -rollRad * cfg.pitchRollStiffness * levelGain - wLocal.z * cfg.attitudeRateDamping * levelGain;
            if (recordDebugSamples) { dbgLevelX = torqueLocal.x - dbgStabX; dbgLevelZ = torqueLocal.z; }

            return transform.TransformDirection(torqueLocal);
        }

        /// <summary>localEulerAngles is 0–360°; wrap a tilt angle into −180°…180° and return radians.</summary>
        private static float WrapAngleRad(float eulerDeg)
        {
            float wrapped = Mathf.DeltaAngle(0f, eulerDeg); // (-180, 180]
            return wrapped * Mathf.Deg2Rad;
        }

        private Vector3 ComputeTailYawTorque()
        {
            Vector3 wLocal = transform.InverseTransformDirection(rb.angularVelocity);
            float rotorOmega = rotorRPM * 2f * Mathf.PI / 60f;

            // Main rotor reaction torque yaws the nose opposite the rotor (assume nose-left)
            float reaction = (state.engineOn && engineMaster ? powerKw : 0f) * 1000f * 0.97f / Mathf.Max(rotorOmega, 5f);

            // Tail rotor: pedals command anti-torque thrust at the boom tail (nose-right = +Y).
            // Sized so full pedal ≈ 1.3x the reaction torque (real tails have a little in reserve).
            float tailMaxN = reaction * 1.3f / Mathf.Max(cfg.tailBoomLength, 0.5f) + 150f;
            float rotorFrac = Mathf.Clamp01(rotorRPM / cfg.rotorRPMNominal);
            float tailN = tailRotorPitch * tailMaxN * rotorFrac;

            // Yaw stability augmentation: trim away most of the main-rotor reaction and
            // add yaw-rate damping so the craft holds heading hands-off (a raw reaction/
            // damping balance leaves it spinning ~2 rad/s). Pedals remain additive, so
            // the pilot keeps full authority on top of the trim.
            if (state.engineOn && engineMaster && reaction > 0f)
            {
                float sasDemand = cfg.yawSasTrim + Mathf.Clamp(-wLocal.y * cfg.yawSasRateGain, -0.5f, 0.5f);
                tailN += Mathf.Clamp(sasDemand * reaction / Mathf.Max(cfg.tailBoomLength, 0.5f), -tailMaxN, tailMaxN) * rotorFrac;
            }

            // Tail rotor thrust acts at the boom arm → yaw moment (N·m)
            if (recordDebugSamples) dbgTailY = -reaction + tailN * cfg.tailBoomLength;
            return transform.up * (-reaction + tailN * cfg.tailBoomLength);
        }

        private Vector3 SampleBuffetForce(float vrs)
        {
            if (vrs <= 0.01f) return Vector3.zero;
            float t = Time.time;
            float h1 = Mathf.PerlinNoise(t * 9.7f, 0.3f) - 0.5f;
            float h2 = Mathf.PerlinNoise(t * 7.3f, 10.1f) - 0.5f;
            float h3 = Mathf.PerlinNoise(t * 8.9f, 7.7f) - 0.5f;
            Vector3 f = new Vector3(h1, 0.35f + h2 * 0.5f, h3);
            return (transform.rotation * f) * (vrs * 5200f);
        }

        private Vector3 SampleBuffetTorque(float vrs)
        {
            if (vrs <= 0.01f) return Vector3.zero;
            float t = Time.time * 11.1f;
            float h1 = Mathf.PerlinNoise(t, 20.2f) - 0.5f;
            float h2 = Mathf.PerlinNoise(t * 0.9f, 30.4f) - 0.5f;
            return transform.rotation * (new Vector3(h1, 0f, h2)) * (vrs * 5200f);
        }

        // ============================= LANDING GEAR =============================

        private Vector3 ComputeGearForces(float dt)
        {
            Vector3 forceW = Vector3.zero;
            int contacts = 0;

            for (int i = 0; i < cfg.gearPoints.Length; i++)
            {
                Vector3 gp = transform.TransformPoint(cfg.gearPoints[i]);
                float groundY = TerrainSampler.Instance.SampleHeight(gp.x, gp.z);
                // See ComputeContactInfo: gear points already include the gear
                // height offset; don't add cfg.gearHeight a second time.
                float pen = groundY - gp.y;
                if (pen <= 0f) continue;

                contacts++;
                Vector3 vAtPoint = rb.linearVelocity + Vector3.Cross(rb.angularVelocity, gp - rb.worldCenterOfMass);
                float sink = Mathf.Max(0f, -vAtPoint.y);

                float normalLoad = Mathf.Max(0f, pen * cfg.gearStiffness * 0.25f + sink * cfg.gearDamping);
                Vector3 nForce = Vector3.up * normalLoad;

                // Skid sliding friction (opposes horizontal ground-relative motion)
                Vector3 fricVel = vAtPoint; fricVel.y = 0f;
                Vector3 fricDir = Vector3.zero;
                float fricMag = 0f;
                if (fricVel.sqrMagnitude > 0.001f)
                {
                    fricDir = -fricVel.normalized;
                    fricMag = Mathf.Min(fricVel.magnitude * cfg.mass * 3.5f, normalLoad * cfg.skidFrictionMu);
                }

                forceW += nForce + fricDir * fricMag;

                // Skid yaw friction: the friction above acts along each skid point's own
                // motion, which is nearly parallel to the skid, so it barely resists
                // standing on the ground spinning in yaw. Add a direct yaw-rate brake
                // scaled by this point's normal load (no input; keeps grounded craft still).
                gearYawBrakeY += -rb.angularVelocity.y * normalLoad * cfg.skidFrictionMu * 0.35f;

                // Hard-landing / crash verdicts while touching down
                if (Phase != FlightPhase.Crashed && crashCooldown <= 0f && airTime > 0.35f)
                {
                    float tiltUp = Vector3.Dot(transform.up, Vector3.up);
                    if (sink > cfg.crashImpactSpeed || (tiltUp < Mathf.Cos(40f * Mathf.Deg2Rad) && rb.linearVelocity.magnitude > 6f))
                    {
                        Crash(Mathf.Clamp01(Mathf.Max(sink, rb.linearVelocity.magnitude * 0.5f) / cfg.crashImpactSpeed));
                        return forceW;
                    }
                    else if (sink < cfg.landingMaxSinkSpeed && !landingAnnounced)
                    {
                        landingAnnounced = true;
                        Phase = FlightPhase.Grounded;
                        state.NotifyLanded(sink);
                    }
                }
            }

            return forceW;
        }

        // ============================= PHASE / EVENTS =============================

        private void OnCollisionEnter(Collision col)
        {
            if (Phase == FlightPhase.Crashed || crashCooldown > 0f) return;
            if (col.gameObject.layer != LayerMask.NameToLayer("Ground")) return;

            float closing = Mathf.Max(0f, -Vector3.Dot(rb.linearVelocity, col.GetContact(0).normal));
            if (closing > cfg.crashImpactSpeed * 0.5f)
                Crash(Mathf.Clamp01(closing / cfg.crashImpactSpeed));
        }

        public void Crash(float severity)
        {
            if (Phase == FlightPhase.Crashed) return;
            Phase = FlightPhase.Crashed;
            crashCooldown = 999f;

            // Terrain has no physics collider (contact is analytic), so once we
            // stop integrating the rigidbody would drift forever on its leftover
            // velocity. Anchor the wreck: kill all motion, lay it near-level, and
            // rest it just above the sampled ground so it stays visible on the hill.
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            var pos = transform.position;
            if (TerrainSampler.Instance != null)
            {
                float groundY = TerrainSampler.Instance.SampleHeight(pos.x, pos.z);
                pos.y = groundY + cfg.gearHeight * 0.5f;
            }
            else
            {
                pos.y = Mathf.Max(pos.y, cfg.gearHeight * 0.5f);
            }
            var flat = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            // Leave a hint of the crash attitude so wrecks still look crashed.
            transform.SetPositionAndRotation(
                pos,
                Quaternion.Slerp(flat, transform.rotation, 0.25f) * Quaternion.Euler(8f, 0f, 6f));
            if (recordDebugSamples && DebugLog != null)
                DebugLog.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "t={0:F3} CRASH severity={1:F2} anchored at {2:F1},{3:F1},{4:F1}", Time.time, severity, pos.x, pos.y, pos.z));

            state.NotifyCrash(severity);
        }

        public void OnRespawnComplete()
        {
            crashCooldown = 0f;
            landingAnnounced = false;
            Phase = FlightPhase.Grounded;
        }

        private void PublishState()
        {
            state.collective = collectiveCmd;
            state.power = Mathf.Clamp01(powerKw / cfg.engineMaxPower);
            Vector3 dv = rb.linearVelocity - prevVelocity;
            float accel = dv.magnitude / Mathf.Max(Time.fixedDeltaTime, 1e-4f);
            state.gForce = Mathf.Clamp(accel / cfg.gravity + (Phase == FlightPhase.Grounded || Phase == FlightPhase.Crashed ? 1f : 0f) * 0f, 0f, 4f);
        }
    }
}