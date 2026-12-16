using UnityEngine;
using UnityEngine.InputSystem;

namespace LogisticCaptain
{
    /// <summary>
    /// Pilot input, mapped to real helicopter controls.
    ///
    /// Keyboard
    ///   W / S or Up / Down     cyclic forward / back
    ///   A / D or Left / Right  cyclic left / right
    ///   Q / E                  pedals (yaw left / right)
    ///   Left Shift / Left Ctrl collective up / down (the lever stays where you leave it)
    ///   Mouse wheel            fine collective
    ///   T                      cycle SAS mode (attitude hold / rate command / off)
    ///   Y                      SAS off (manual, no stability augmentation)
    ///   8                      yaw assist on / off (heading hold + turn coordination)
    ///   K                      engine master (shut down in flight to practise autorotation)
    ///   R                      restart the level
    ///   N / B                  next / previous level
    ///
    /// Gamepad
    ///   Left stick             cyclic
    ///   Right stick X          pedals
    ///   Right / left trigger   collective up / down
    ///   Y (north)              toggle SAS mode
    ///   Start                  restart
    ///
    /// Joystick (flight stick, e.g. Logitech Extreme 3D Pro)
    ///   Stick                  cyclic
    ///   Twist                  pedals
    ///   Throttle flap          collective (absolute lever position)
    ///   Hat up / down          collective up / down
    ///   Trigger (button 3)     cycle SAS mode (hold / rate / off)
    ///   Side button (button 4) engine on / off
    ///   Button 7               SAS off (manual, no stability augmentation)
    /// </summary>
    public class FlightControls : MonoBehaviour
    {
        [Header("References")]
        public HelicopterFlightModel flightModel;

        [Header("Keyboard response")]
        [Tooltip("How fast a held key moves the stick, in full deflections per second.")]
        public float keyStickRate = 3.0f;
        [Tooltip("How fast the stick re-centres when the key is released.")]
        public float keyCenterRate = 4.0f;
        [Tooltip("Collective lever travel per second while the key is held.")]
        public float collectiveLeverRate = 0.35f;

        [Header("Analog response")]
        [Range(0f, 0.3f)] public float stickDeadzone = 0.08f;
        [Range(0f, 1f)] public float stickExpo = 0.35f;

        // Live commands, also read by the HUD.
        [System.NonSerialized] public float cyclicPitch;   // -1..1, + = forward
        [System.NonSerialized] public float cyclicRoll;    // -1..1, + = right
        [System.NonSerialized] public float pedal;         // -1..1, + = nose right
        [System.NonSerialized] public float collective;    // 0..1
        [System.NonSerialized] public string activeDeviceName = "Keyboard";

        private float keyPitch, keyRoll, keyPedal;

        private void Start()
        {
            if (flightModel == null) flightModel = GetComponent<HelicopterFlightModel>();
            if (flightModel == null) flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            if (FlightState.Instance != null) FlightState.Instance.OnRestart += HandleRestart;
        }

        private void OnDestroy()
        {
            if (FlightState.Instance != null) FlightState.Instance.OnRestart -= HandleRestart;
        }

        private void HandleRestart()
        {
            cyclicPitch = cyclicRoll = pedal = collective = 0f;
            keyPitch = keyRoll = keyPedal = 0f;
        }

        private void Update()
        {
            if (flightModel == null) return;
            float dt = Time.unscaledDeltaTime;

            float analogPitch = 0f, analogRoll = 0f, analogPedal = 0f, collectiveRate = 0f;
            bool toggleSas = false, toggleSasOff = false, toggleYawAssist = false, toggleEngine = false, restart = false, nextLevel = false, previousLevel = false;
            activeDeviceName = "Keyboard";

            // ---- Keyboard: held keys travel the stick, release re-centres it ----
            Keyboard kb = Keyboard.current;
            float pitchKey = 0f, rollKey = 0f, pedalKey = 0f;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) pitchKey += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) pitchKey -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) rollKey += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) rollKey -= 1f;
                if (kb.eKey.isPressed) pedalKey += 1f;
                if (kb.qKey.isPressed) pedalKey -= 1f;

                if (kb.leftShiftKey.isPressed) collectiveRate += 1f;
                if (kb.leftCtrlKey.isPressed) collectiveRate -= 1f;

                toggleSas |= kb.tKey.wasPressedThisFrame;
                toggleSasOff |= kb.yKey.wasPressedThisFrame;
                toggleYawAssist |= kb.digit8Key.wasPressedThisFrame;
                toggleEngine |= kb.kKey.wasPressedThisFrame;
                restart |= kb.rKey.wasPressedThisFrame;
                nextLevel |= kb.nKey.wasPressedThisFrame;
                previousLevel |= kb.bKey.wasPressedThisFrame;

                // The pause menu (Esc/P) also consumes R, N and B; skip our copy
                // so a press does not act twice.
                if (PauseMenu.Instance != null && PauseMenu.Instance.IsOpen)
                {
                    restart = false;
                    nextLevel = false;
                    previousLevel = false;
                }
            }
            keyPitch = TravelKey(keyPitch, pitchKey, dt);
            keyRoll = TravelKey(keyRoll, rollKey, dt);
            keyPedal = TravelKey(keyPedal, pedalKey, dt);

            // ---- Gamepad ----
            Gamepad pad = Gamepad.current;
            if (pad != null)
            {
                Vector2 left = pad.leftStick.ReadValue();
                Vector2 rightStick = pad.rightStick.ReadValue();
                analogRoll += Shape(left.x);
                analogPitch += Shape(left.y);          // stick forward = nose down
                analogPedal += Shape(rightStick.x);
                collectiveRate += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();

                toggleSas |= pad.buttonNorth.wasPressedThisFrame;
                restart |= pad.startButton.wasPressedThisFrame;
                if (left.sqrMagnitude > 0.04f || rightStick.sqrMagnitude > 0.04f)
                    activeDeviceName = "Gamepad";
            }

            // ---- Flight stick ----
            Joystick stick = Joystick.current;
            if (stick != null)
            {
                Vector2 s = stick.stick.ReadValue();
                analogRoll += Shape(s.x);
                analogPitch += Shape(s.y);
                if (stick.twist != null) analogPedal += Shape(stick.twist.ReadValue());
                if (stick.hatswitch != null) collectiveRate += stick.hatswitch.ReadValue().y;

                // Throttle flap on the stick base: absolute lever position,
                // inverted (pulling the flap back raises collective). The
                // Joystick convenience class has no throttle member, so pull the
                // control off the raw control list ("Throttle" or the Extreme 3D
                // Pro's "Z" axis). Only a recently moved axis counts, so a stale
                // axis never fights the hat or the keyboard lever.
                InputControl<float> throttle = FindJoystickControl(stick.allControls, "throttle", "z");
                if (throttle != null)
                    collective = Mathf.Clamp01(1f - throttle.ReadValue());

                for (int i = 0; i < stick.allControls.Count; i++)
                {
                    InputControl c = stick.allControls[i];
                    if (c.path == "" || c is not UnityEngine.InputSystem.Controls.ButtonControl b) continue;
                    // Buttons are the last N controls on the device, indexed
                    // 0..N-1 from the end (Extreme 3D Pro: trigger = button 3,
                    // side button = button 4 on the silkscreen).
                    int buttonIndex = stick.allControls.Count - 1 - i;
                    if (b.wasPressedThisFrame)
                    {
                        if (buttonIndex == 2) toggleSas = true;
                        else if (buttonIndex == 3) toggleEngine = true;
                        else if (buttonIndex == 6) toggleSasOff = true; // stick button 7
                    }
                }
                if (s.sqrMagnitude > 0.04f) activeDeviceName = "Joystick";
            }

            // ---- Mouse wheel: fine collective ----
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f)
                    collective += Mathf.Sign(wheel) * 0.02f;
            }

            cyclicPitch = Mathf.Clamp(keyPitch + analogPitch, -1f, 1f);
            cyclicRoll = Mathf.Clamp(keyRoll + analogRoll, -1f, 1f);
            pedal = Mathf.Clamp(keyPedal + analogPedal, -1f, 1f);
            collective = Mathf.Clamp01(collective + Mathf.Clamp(collectiveRate, -1f, 1f) * collectiveLeverRate * dt);

            if ((nextLevel || previousLevel) && MissionManager.Instance != null)
            {
                if (nextLevel) MissionManager.Instance.NextLevel();
                else MissionManager.Instance.PreviousLevel();
                return;
            }
            if (restart)
            {
                if (MissionManager.Instance != null) MissionManager.Instance.Restart();
                else flightModel.Restart();
                return; // commands were zeroed by the restart
            }
            if (toggleYawAssist) flightModel.ToggleYawAssist();
            if (toggleSas) flightModel.ToggleSasMode();
            else if (toggleSasOff)
            {
                // Y / stick button 7: drop straight into manual, no augmentation.
                if (flightModel.sasMode != HelicopterFlightModel.SasMode.Off)
                    flightModel.ToggleSasMode();
            }
            if (toggleEngine) flightModel.ToggleEngine();

            flightModel.cyclicPitchCmd = cyclicPitch;
            flightModel.cyclicRollCmd = cyclicRoll;
            flightModel.pedalCmd = pedal;
            flightModel.collectiveCmd = collective;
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
            mag = (mag - stickDeadzone) / (1f - stickDeadzone);
            mag = Mathf.Lerp(mag, mag * mag * mag, stickExpo);
            return Mathf.Sign(v) * mag;
        }

        /// <summary>
        /// Finds the first attached axis control whose path ends with one of the
        /// given control names (e.g. "throttle", "z"), ignoring synthetic
        /// processors so the raw stick reading is used.
        /// </summary>
        private static InputControl<float> FindJoystickControl(UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputControl> controls, params string[] names)
        {
            foreach (InputControl c in controls)
            {
                if (c.path == "" || c is not UnityEngine.InputSystem.Controls.AxisControl) continue;
                string leaf = c.path;
                int slash = leaf.LastIndexOf('/');
                if (slash >= 0) leaf = leaf.Substring(slash + 1);
                foreach (string name in names)
                {
                    if (leaf.Equals(name, System.StringComparison.OrdinalIgnoreCase))
                        return (InputControl<float>)c;
                }
            }
            return null;
        }
    }
}
