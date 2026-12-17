using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace LogisticCaptain
{
    /// <summary>
    /// Pilot input, laid out like WARDOGS.
    ///
    /// Keyboard, Standard layout
    ///   Left Shift / Left Ctrl  collective up / down (springs back to neutral = hover power)
    ///   W / S or Up / Down      cyclic: nose down / nose up
    ///   A / D or Left / Right   cyclic: roll left / right
    ///   Q / E                   yaw left / right
    /// Keyboard, Mouse Pilot layout
    ///   W / S                   collective up / down
    ///   A / D                   yaw left / right
    ///   Mouse or arrows         cyclic
    /// Mouse (both layouts, can be turned off): swipe up / down = pitch, left / right = roll.
    /// Both
    ///   Left Alt (hold)         free look
    ///   C                       camera view
    ///   Z                       flight assist off / on, all four at once (as in Elite Dangerous)
    ///   T                       Auto-Hover on / off         8   Turn Coordination on / off
    ///   Y                       all assists off
    ///   K                       engine master (shut down in flight to practise autorotation)
    ///   Enter                   respawn at the last checkpoint (twice: standing)
    ///   R or Delete             restart
    ///   G                       which ghosts to race
    ///   N / B                   next / previous level
    ///
    /// Gamepad: left stick cyclic, right stick X yaw, triggers collective, Y Auto-Hover,
    /// X assists off / on, B respawn, Select camera, Start restart.
    ///
    /// Joystick (e.g. Logitech Extreme 3D Pro): stick cyclic, twist yaw, throttle flap
    /// collective (centre = neutral, pull back to climb), hat up / down collective,
    /// button 3 Auto-Hover, button 4 engine, button 7 all assists off.
    /// </summary>
    public class FlightControls : MonoBehaviour
    {
        [Header("References")]
        public HelicopterFlightModel flightModel;

        [Header("Keyboard response")]
        [Tooltip("How fast a held key moves the stick, in full deflections per second.")]
        public float keyStickRate = 5f;
        [Tooltip("How fast the stick re-centres when the key is released.")]
        public float keyCenterRate = 7f;

        [Header("Analog response")]
        [Range(0f, 0.3f)] public float stickDeadzone = 0.08f;
        [Range(0f, 1f)] public float stickExpo = 0.35f;
        [Tooltip("Degrees of attitude per mouse count at full sensitivity.")]
        public float mouseDegPerCount = 0.11f;

        // Live commands, also read by the HUD.
        [System.NonSerialized] public float cyclicPitch;   // -1..1, + = nose down
        [System.NonSerialized] public float cyclicRoll;    // -1..1, + = right
        [System.NonSerialized] public float pedal;         // -1..1, + = nose right
        [System.NonSerialized] public float collective;    // -1..1, 0 = neutral
        [System.NonSerialized] public string activeDeviceName = "Keyboard";

        private float keyPitch, keyRoll, keyPedal, keyCollective;
        private Vector2 mousePending;       // degrees swiped but not flown yet (x right, y nose down)
        private float flapRaw = float.NaN;  // joystick throttle flap
        private bool flapActive;
        private ChaseCamera chaseCamera;

        private void Start()
        {
            FlightSettings.Load();
            if (flightModel == null) flightModel = GetComponent<HelicopterFlightModel>();
            if (flightModel == null) flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            chaseCamera = FindFirstObjectByType<ChaseCamera>();
            if (FlightState.Instance != null)
            {
                FlightState.Instance.OnRestart += HandleRestart;
                FlightState.Instance.OnRespawn += HandleRestart;
            }
        }

        private void OnDestroy()
        {
            LockCursor(false);
            if (FlightState.Instance == null) return;
            FlightState.Instance.OnRestart -= HandleRestart;
            FlightState.Instance.OnRespawn -= HandleRestart;
        }

        private void HandleRestart()
        {
            cyclicPitch = cyclicRoll = pedal = collective = 0f;
            keyPitch = keyRoll = keyPedal = keyCollective = 0f;
            mousePending = Vector2.zero;
        }

        private static void LockCursor(bool locked)
        {
            CursorLockMode mode = locked ? CursorLockMode.Locked : CursorLockMode.None;
            if (Cursor.lockState != mode) Cursor.lockState = mode;
            if (Cursor.visible == locked) Cursor.visible = !locked;
        }

        private static float Axis(bool plus, bool minus) => (plus ? 1f : 0f) - (minus ? 1f : 0f);

        private void Update()
        {
            if (flightModel == null) return;
            bool menu = PauseMenu.MenuOpen;
            LockCursor(FlightSettings.MouseControl && !menu && Application.isFocused);
            if (menu)
            {
                mousePending = Vector2.zero;
                return; // the craft is frozen and the keys belong to the menu
            }

            float dt = Time.deltaTime;
            float analogPitch = 0f, analogRoll = 0f, analogPedal = 0f, analogCollective = 0f;
            bool autoHover = false, allOff = false, master = false, turnCoord = false, engine = false;
            bool restart = false, respawn = false, ghosts = false, view = false, next = false, previous = false;
            activeDeviceName = "Keyboard";

            // ---- Keyboard ----
            Keyboard kb = Keyboard.current;
            float pitchKey = 0f, rollKey = 0f, pedalKey = 0f, collectiveKey = 0f;
            if (kb != null)
            {
                pitchKey = Axis(kb.upArrowKey.isPressed, kb.downArrowKey.isPressed);
                rollKey = Axis(kb.rightArrowKey.isPressed, kb.leftArrowKey.isPressed);
                pedalKey = Axis(kb.eKey.isPressed, kb.qKey.isPressed);
                collectiveKey = Axis(kb.leftShiftKey.isPressed, kb.leftCtrlKey.isPressed);
                float ws = Axis(kb.wKey.isPressed, kb.sKey.isPressed);
                float da = Axis(kb.dKey.isPressed, kb.aKey.isPressed);
                if (FlightSettings.Layout == KeyLayout.MousePilot)
                {
                    collectiveKey += ws;
                    pedalKey += da;
                }
                else
                {
                    pitchKey += ws;
                    rollKey += da;
                }

                autoHover |= kb.tKey.wasPressedThisFrame;
                allOff |= kb.yKey.wasPressedThisFrame;
                master |= kb.zKey.wasPressedThisFrame;
                turnCoord |= kb.digit8Key.wasPressedThisFrame;
                engine |= kb.kKey.wasPressedThisFrame;
                restart |= kb.rKey.wasPressedThisFrame || kb.deleteKey.wasPressedThisFrame;
                respawn |= kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
                ghosts |= kb.gKey.wasPressedThisFrame;
                view |= kb.cKey.wasPressedThisFrame;
                next |= kb.nKey.wasPressedThisFrame;
                previous |= kb.bKey.wasPressedThisFrame;
            }
            keyPitch = TravelKey(keyPitch, Mathf.Clamp(pitchKey, -1f, 1f), dt);
            keyRoll = TravelKey(keyRoll, Mathf.Clamp(rollKey, -1f, 1f), dt);
            keyPedal = TravelKey(keyPedal, Mathf.Clamp(pedalKey, -1f, 1f), dt);
            keyCollective = TravelKey(keyCollective, Mathf.Clamp(collectiveKey, -1f, 1f), dt);

            // ---- Gamepad ----
            Gamepad pad = Gamepad.current;
            if (pad != null)
            {
                Vector2 left = pad.leftStick.ReadValue();
                Vector2 rightStick = pad.rightStick.ReadValue();
                analogRoll += Shape(left.x);
                analogPitch += Shape(left.y);          // stick forward = nose down
                analogPedal += Shape(rightStick.x);
                analogCollective += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();

                autoHover |= pad.buttonNorth.wasPressedThisFrame;
                master |= pad.buttonWest.wasPressedThisFrame;
                respawn |= pad.buttonEast.wasPressedThisFrame;
                view |= pad.selectButton.wasPressedThisFrame;
                restart |= pad.startButton.wasPressedThisFrame;
                if (left.sqrMagnitude > 0.04f || rightStick.sqrMagnitude > 0.04f) activeDeviceName = "Gamepad";
            }

            // ---- Flight stick ----
            Joystick stick = Joystick.current;
            if (stick != null)
            {
                Vector2 s = stick.stick.ReadValue();
                analogRoll += Shape(s.x);
                analogPitch += Shape(s.y);
                if (stick.twist != null) analogPedal += Shape(stick.twist.ReadValue());
                if (stick.hatswitch != null) analogCollective += stick.hatswitch.ReadValue().y;
                analogCollective += ReadThrottleFlap(stick, collectiveKey);

                for (int i = 0; i < stick.allControls.Count; i++)
                {
                    if (!(stick.allControls[i] is ButtonControl b) || !b.wasPressedThisFrame) continue;
                    // Buttons are the last N controls on the device, indexed
                    // 0..N-1 from the end (Extreme 3D Pro: trigger = button 3,
                    // side button = button 4 on the silkscreen).
                    int buttonIndex = stick.allControls.Count - 1 - i;
                    if (buttonIndex == 2) autoHover = true;
                    else if (buttonIndex == 3) engine = true;
                    else if (buttonIndex == 6) allOff = true; // stick button 7
                }
                if (s.sqrMagnitude > 0.04f) activeDeviceName = "Joystick";
            }

            // ---- Mouse ----
            Vector2 mouseCyclic = ReadMouse(dt);
            if (FlightSettings.MouseSwipeYaw) analogPedal += mouseCyclic.x;
            else analogRoll += mouseCyclic.x;
            analogPitch += mouseCyclic.y;

            cyclicPitch = Mathf.Clamp(keyPitch + analogPitch, -1f, 1f);
            cyclicRoll = Mathf.Clamp(keyRoll + analogRoll, -1f, 1f);
            pedal = Mathf.Clamp(keyPedal + analogPedal, -1f, 1f);
            collective = Mathf.Clamp(keyCollective + analogCollective, -1f, 1f);

            // ---- Race control ----
            MissionManager mission = MissionManager.Instance;
            if (view && chaseCamera != null) chaseCamera.CycleView();
            if (mission != null)
            {
                if (ghosts) mission.CycleGhostMode();
                if (next) { mission.NextLevel(); return; }
                if (previous) { mission.PreviousLevel(); return; }
                if (restart) { mission.Restart(); return; }
                if (respawn) { mission.Respawn(); return; }
            }
            else if (restart)
            {
                flightModel.Restart();
                return;
            }

            // ---- Assists ----
            if (allOff) flightModel.assistsOn = false;
            else if (master) flightModel.assistsOn = !flightModel.assistsOn;
            if (autoHover)
            {
                FlightSettings.AutoHoverAssist = !FlightSettings.AutoHoverAssist;
                FlightSettings.Save();
            }
            if (turnCoord)
            {
                FlightSettings.TurnCoordination = !FlightSettings.TurnCoordination;
                FlightSettings.Save();
            }
            if (engine) flightModel.ToggleEngine();

            flightModel.cyclicPitchCmd = cyclicPitch;
            flightModel.cyclicRollCmd = cyclicRoll;
            flightModel.pedalCmd = pedal;
            flightModel.collectiveCmd = collective;
        }

        /// <summary>
        /// Turns swipes into stick. Every count of mouse travel is worth a fixed angle, and
        /// a swipe faster than the craft can follow is flown out over the next moments
        /// instead of being lost, which is what gives the controls their weight.
        /// </summary>
        private Vector2 ReadMouse(float dt)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || !FlightSettings.MouseControl || dt <= 0f) return Vector2.zero;

            if (!ChaseCamera.FreeLook)
            {
                Vector2 d = mouse.delta.ReadValue();
                d = IsolateAxis(d, FlightSettings.AxisIsolation);
                float gain = mouseDegPerCount * FlightSettings.MouseSensitivity;
                mousePending.x += d.x * gain;
                // Inverted (aircraft style): pushing the mouse forward lowers the nose.
                mousePending.y += d.y * gain * (FlightSettings.InvertY ? 1f : -1f);
                if (d.sqrMagnitude > 0.5f) activeDeviceName = "Mouse";
            }
            mousePending.x = Mathf.Clamp(mousePending.x, -60f, 60f);
            mousePending.y = Mathf.Clamp(mousePending.y, -40f, 40f);

            HelicopterConfig cfg = flightModel.state != null ? flightModel.state.config : null;
            if (cfg == null) return Vector2.zero;
            float rollRate = FlightSettings.MouseSwipeYaw ? cfg.sasYawRateMax * Mathf.Rad2Deg : cfg.rollRateMaxDeg;
            float pitchRate = cfg.pitchRateMaxDeg;
            // Fly the backlog out with a ~60 ms time constant, at most at full stick.
            float x = Mathf.Clamp(mousePending.x / 0.06f / rollRate, -1f, 1f);
            float y = Mathf.Clamp(mousePending.y / 0.06f / pitchRate, -1f, 1f);
            mousePending.x -= Mathf.Min(Mathf.Abs(mousePending.x), Mathf.Abs(x) * rollRate * dt) * Mathf.Sign(x);
            mousePending.y -= Mathf.Min(Mathf.Abs(mousePending.y), Mathf.Abs(y) * pitchRate * dt) * Mathf.Sign(y);
            return new Vector2(x, y);
        }

        /// <summary>Suppresses the weaker axis of a swipe, so a pitch input does not smear into roll.</summary>
        public static Vector2 IsolateAxis(Vector2 d, float isolation)
        {
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y);
            if (ax > ay) d.y *= Mathf.Lerp(1f, ay / ax, isolation);
            else if (ay > 0f) d.x *= Mathf.Lerp(1f, ax / ay, isolation);
            return d;
        }

        /// <summary>
        /// The throttle flap holds its position, so it only takes over once it has been
        /// moved, and hands back as soon as a collective key is pressed. The Joystick
        /// class has no throttle member; the control is found by name ("Throttle" or
        /// the Extreme 3D Pro's "Z" axis) and reads -1..1.
        /// </summary>
        private float ReadThrottleFlap(Joystick stick, float collectiveKey)
        {
            AxisControl flap = FindAxis(stick, "throttle", "z");
            if (flap == null) return 0f;
            float raw = flap.ReadValue();
            if (float.IsNaN(flapRaw)) flapRaw = raw;
            if (Mathf.Abs(raw - flapRaw) > 0.04f) { flapActive = true; flapRaw = raw; }
            if (collectiveKey != 0f) { flapActive = false; flapRaw = raw; }
            if (!flapActive) return 0f;
            flapRaw = raw;
            return Shape(-raw); // pulling the flap back raises the collective
        }

        private static AxisControl FindAxis(Joystick stick, params string[] names)
        {
            foreach (InputControl c in stick.allControls)
            {
                if (!(c is AxisControl axis) || c is ButtonControl) continue;
                foreach (string name in names)
                    if (string.Equals(c.name, name, System.StringComparison.OrdinalIgnoreCase)) return axis;
            }
            return null;
        }

        /// <summary>Moves a key-driven axis toward its held target, or back to centre.</summary>
        private float TravelKey(float current, float target, float dt)
        {
            float rate = Mathf.Approximately(target, 0f) ? keyCenterRate : keyStickRate;
            // Reversing direction passes through centre at the faster rate.
            if (target != 0f && Mathf.Sign(target) != Mathf.Sign(current) && current != 0f) rate = keyCenterRate + keyStickRate;
            return Mathf.MoveTowards(current, target, rate * dt);
        }

        /// <summary>Deadzone plus expo: fine control near centre, full travel at the stop.</summary>
        private float Shape(float v)
        {
            float mag = Mathf.Abs(v);
            if (mag <= stickDeadzone) return 0f;
            mag = Mathf.Clamp01((mag - stickDeadzone) / (1f - stickDeadzone));
            mag = Mathf.Lerp(mag, mag * mag * mag, stickExpo);
            return Mathf.Sign(v) * mag;
        }
    }
}
