using UnityEngine;
using UnityEngine.InputSystem;

namespace LogisticCaptain
{
    /// <summary>
    /// Pilot input for helicopter: joystick (or keyboard/mouse fallback), mapped to
    /// real heli controls with heli-appropriate response shaping:
    ///   - Collective lever: joystick trigger / axis Y, or LShift (up) / LCtrl (down) rate keys
    ///   - Cyclic (tilt disc): joystick X/Y with auto-centering spring, or WASD/arrows
    ///   - Tail rotor pedals (yaw): joystick twist (Z), or Q/E keys
    /// All commands are exponentially smoothed and rate-limited like real hydraulics.
    /// </summary>
    public class FlightControls : MonoBehaviour
    {
        [Header("References")]
        public HelicopterFlightModel flightModel;
        public FlightState state;
        public Transform chaseCamera; // optional external camera rig

        [Header("Response shaping")]
        public float cyclicRate = 1.6f;     // full-deflection travel per second
        public float pedalRate = 2.2f;
        public float collectiveRate = 0.55f; // full lever travel per second
        public float smoothing = 12f;       // exponential smoothing 1/s on raw axes

        [Header("Keyboard sensitivity")]
        public float keyCyclicStep = 3.2f; // 1/s deflection gain for held keys

        public enum CyclicMode { TiltRate, AttitudeHold }

        [Header("Autopilot")]
        public CyclicMode cyclicMode = CyclicMode.TiltRate;
        public float autoLevelPitch = 6f;   // deg nose-down attitude autopilot targets
        public float autoLevelRoll = 0f;

        // Live smoothed commands (-1..1)
        public float cyclicPitch;
        public float cyclicRoll;
        public float pedal;
        public float collective; // 0..1

        // Detected device info for HUD
        public string activeDeviceName = "Keyboard";
        public bool usingJoystick;

        private Gamepad joystick;
        private Joystick rawJoystick;
        private bool triggerLatch;

        private void Start()
        {
            if (flightModel == null) flightModel = FindObjectOfType<HelicopterFlightModel>();
            if (state == null) state = FindObjectOfType<FlightState>();
            collective = 0f;
        }

        private void Update()
        {
            KickWatch.Probe("FC.Update");
            DetectDevice();
            ReadRaw(out float rawCycPitch, out float rawCycRoll, out float rawPedal, out float rawColl);
            Shape(rawCycPitch, out rawCycPitch);
            Shape(rawCycRoll, out rawCycRoll);
            Shape(rawPedal, out rawPedal);

            // Smoothing
            float k = 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime);
            cyclicPitch = Mathf.Lerp(cyclicPitch, rawCycPitch, k);
            cyclicRoll = Mathf.Lerp(cyclicRoll, rawCycRoll, k);
            pedal = Mathf.Lerp(pedal, rawPedal, k);
            collective = Mathf.Clamp01(Mathf.Lerp(collective, Mathf.Clamp01(rawColl), k));

            // Optional: attitude-hold autopilot on top of pilot cyclic (stability augmentation)
            float cmdPitch = cyclicPitch, cmdRoll = cyclicRoll;
            if (cyclicMode == CyclicMode.AttitudeHold && flightModel != null)
            {
                Transform t = flightModel.transform;
                Vector3 e = t.localEulerAngles;
                float pitch = NormalizeDeg(e.x); // + = nose up (Unity localEuler x)
                float roll = t.InverseTransformDirection(t.right).y * 45f; // rough bank readout

                float pitchErr = (autoLevelPitch + -cyclicPitch * 25f) - (-pitch); // err in tilt terms
                float rollErr = (autoLevelRoll + -cyclicRoll * 25f) - roll;
                cmdPitch = Mathf.Clamp(pitchErr * 0.06f, -1f, 1f);
                cmdRoll = Mathf.Clamp(rollErr * 0.06f, -1f, 1f);
            }

            flightModel.cyclicPitchCmd = cmdPitch;
            flightModel.cyclicRollCmd = cmdRoll;
            flightModel.pedalCmd = pedal;
            flightModel.collectiveCmd = collective;

            // Engine master toggle (K key)
            if (Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame && flightModel != null)
                flightModel.engineMaster = !flightModel.engineMaster;

            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                flightModel.Restart();
        }

        private void DetectDevice()
        {
            // Prefer a real Gamepad; fall back to a generic joystick (has twist axis).
            Gamepad[] pads = Gamepad.all.ToArray();
            if (pads.Length > 0)
            {
                if (joystick == null || joystick.path != pads[0].path)
                {
                    joystick = pads[0];
                    activeDeviceName = $"Gamepad: {joystick.displayName}";
                    usingJoystick = true;
                }
            }
            else
            {
                Joystick[] sticks = Joystick.all.ToArray();
                if (sticks.Length > 0)
                {
                    if (rawJoystick == null || rawJoystick.path != sticks[0].path)
                    {
                        rawJoystick = sticks[0];
                        activeDeviceName = $"Joystick: {rawJoystick.displayName}";
                        usingJoystick = true;
                    }
                }
                else if (usingJoystick)
                {
                    joystick = null; rawJoystick = null;
                    usingJoystick = false;
                    activeDeviceName = "Keyboard";
                }
            }
        }

        private void ReadRaw(out float cycPitch, out float cycRoll, out float pedalOut, out float collOut)
        {
            cycPitch = cycRoll = pedalOut = 0f;
            collOut = collective;

            var dz = new Vector2(0.07f, 0.07f);

            if (usingJoystick && joystick != null)
            {
                Vector2 stick = joystick.leftStick.ReadValue();
                cycRoll = ApplyDeadzone(stick.x, dz.x);
                cycPitch = ApplyDeadzone(-stick.y, dz.y); // stick forward = nose down

                // Pedals: D-pad left/right (Input System 1.16 DpadControl has no twist on Gamepad).
                Vector2 hat = joystick.dpad.ReadValue();
                pedalOut = ApplyDeadzone(-hat.x, dz.x); // stick-left = nose-left

                // Collective: right trigger raises, left trigger lowers (throttle quadrant).
                float trig = joystick.rightTrigger.ReadValue();   // float 0..1
                float brake = joystick.leftTrigger.ReadValue();   // float 0..1
                if (trig > 0.02f || brake > 0.02f)
                    collOut = Mathf.Clamp01(trig - brake);
            }
            else if (usingJoystick && rawJoystick != null)
            {
                // Generic joystick fallback (Unity's Joystick device): stick + twist + triggers.
                Vector2 stick = rawJoystick.stick.ReadValue();
                cycRoll = ApplyDeadzone(stick.x, dz.x);
                cycPitch = ApplyDeadzone(-stick.y, dz.y);
                float twist = rawJoystick.twist.ReadValue();
                pedalOut = Mathf.Abs(twist) > 0.05f ? twist : ApplyDeadzone(-rawJoystick.hatswitch.ReadValue().x, dz.x);
                float trig = rawJoystick.trigger.ReadValue();
                if (trig > 0.02f) collOut = Mathf.Clamp01(trig);
            }

            // Keyboard fallback / augment
            var kb = Keyboard.current;
            if (kb != null)
            {
                float kPitch = 0f, kRoll = 0f, kPedal = 0f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) kPitch += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) kPitch -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) kRoll += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) kRoll -= 1f;
                if (kb.eKey.isPressed) kPedal += 1f;
                if (kb.qKey.isPressed) kPedal -= 1f;

                cycPitch = Mathf.Clamp(cycPitch + kPitch * keyCyclicStep * Time.unscaledDeltaTime, -1f, 1f);
                cycRoll = Mathf.Clamp(cycRoll + kRoll * keyCyclicStep * Time.unscaledDeltaTime, -1f, 1f);
                pedalOut = Mathf.Clamp(pedalOut + kPedal * keyCyclicStep * Time.unscaledDeltaTime, -1f, 1f);

                // No input: ease cyclic back to center (self-centering spring simulation)
                if (kPitch == 0f && kRoll == 0f && !usingJoystick)
                {
                    cycPitch = Mathf.MoveTowards(cycPitch, 0f, keyCyclicStep * 1.4f * Time.unscaledDeltaTime);
                    cycRoll = Mathf.MoveTowards(cycRoll, 0f, keyCyclicStep * 1.4f * Time.unscaledDeltaTime);
                }
                if (kPedal == 0f)
                    pedalOut = Mathf.MoveTowards(pedalOut, 0f, keyCyclicStep * 1.4f * Time.unscaledDeltaTime);

                // Collective: LShift raises, LCtrl lowers (like a friction lever)
                if (kb.leftShiftKey.isPressed) collOut += collectiveRate * Time.unscaledDeltaTime;
                if (kb.leftCtrlKey.isPressed) collOut -= collectiveRate * 1.1f * Time.unscaledDeltaTime;

                if ((kb.cKey.wasPressedThisFrame)) // recenter collective
                    collOut = 0f;
            }

            // Mouse: wheel adjusts collective slightly (fine trim); right-drag steers cyclic
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.1f)
                    collOut = Mathf.Clamp01(collOut) + Mathf.Sign(wheel) * 0.02f;

                if (mouse.rightButton.isPressed)
                {
                    Vector2 m = mouse.delta.ReadValue();
                    cycRoll = Mathf.Clamp(cycRoll + m.x * 0.006f, -1f, 1f);
                    cycPitch = Mathf.Clamp(cycPitch - m.y * 0.006f, -1f, 1f);
                }
            }

            collOut = Mathf.Clamp01(collOut);
            cycPitch = Mathf.Clamp(cycPitch, -1f, 1f);
            cycRoll = Mathf.Clamp(cycRoll, -1f, 1f);
            pedalOut = Mathf.Clamp(pedalOut, -1f, 1f);

            state.collective = collOut; // quick visual feedback pre-physics
        }

        private static float ApplyDeadzone(float v, float dz)
        {
            if (Mathf.Abs(v) <= dz) return 0f;
            float s = Mathf.Sign(v);
            return s * (Mathf.Abs(v) - dz) / (1f - dz);
        }

        private void Shape(float input, out float outp)
        {
            // Cubic response: fine control near center
            outp = Mathf.Sign(input) * Mathf.Lerp(Mathf.Abs(input), Mathf.Abs(input) * Mathf.Abs(input) * Mathf.Abs(input), 0.35f);
        }

        private static float NormalizeDeg(float deg)
        {
            if (deg > 180f) deg -= 360f;
            return deg;
        }
    }
}