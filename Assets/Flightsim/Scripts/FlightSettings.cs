using UnityEngine;

namespace LogisticCaptain
{
    public enum KeyLayout
    {
        /// <summary>WARDOGS default: Shift / Ctrl collective, W/S pitch, A/D roll, Q/E yaw.</summary>
        Standard,
        /// <summary>The popular WARDOGS mouse layout: W/S collective, A/D yaw, mouse (or arrows) cyclic.</summary>
        MousePilot,
    }

    public enum GhostMode { Off, PersonalBest, Fastest, All }

    /// <summary>
    /// Player options, saved between sessions. The names follow the helicopter
    /// options in WARDOGS so its players find what they expect.
    /// </summary>
    public static class FlightSettings
    {
        public static bool MouseControl = true;
        public static bool MouseSwipeYaw;             // left/right swipe: false = roll, true = yaw
        public static bool InvertY = true;            // true = pull the mouse back to raise the nose
        public static float MouseSensitivity = 0.7f;  // 0..1
        public static float AxisIsolation = 0.7f;     // 0..1, suppresses the weaker mouse axis
        public static KeyLayout Layout = KeyLayout.Standard;

        // Flight assists
        public static bool StabilityAssist = true;
        public static bool AutoHoverAssist = true;
        public static bool EnvelopeLimits = true;
        public static bool TurnCoordination = true;

        public static GhostMode Ghosts = GhostMode.All;

        private static bool loaded;

        public static void Load()
        {
            if (loaded) return;
            loaded = true;
            MouseControl = GetBool("mouse", MouseControl);
            MouseSwipeYaw = GetBool("mouse_yaw", MouseSwipeYaw);
            InvertY = GetBool("invert_y", InvertY);
            MouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("lc_set_sens", MouseSensitivity), 0.1f, 1f);
            AxisIsolation = Mathf.Clamp01(PlayerPrefs.GetFloat("lc_set_isolation", AxisIsolation));
            Layout = (KeyLayout)Mathf.Clamp(PlayerPrefs.GetInt("lc_set_layout", (int)Layout), 0, 1);
            StabilityAssist = GetBool("stability", StabilityAssist);
            AutoHoverAssist = GetBool("autohover", AutoHoverAssist);
            EnvelopeLimits = GetBool("envelope", EnvelopeLimits);
            TurnCoordination = GetBool("turncoord", TurnCoordination);
            Ghosts = (GhostMode)Mathf.Clamp(PlayerPrefs.GetInt("lc_set_ghosts", (int)Ghosts), 0, 3);
        }

        public static void Save()
        {
            SetBool("mouse", MouseControl);
            SetBool("mouse_yaw", MouseSwipeYaw);
            SetBool("invert_y", InvertY);
            PlayerPrefs.SetFloat("lc_set_sens", MouseSensitivity);
            PlayerPrefs.SetFloat("lc_set_isolation", AxisIsolation);
            PlayerPrefs.SetInt("lc_set_layout", (int)Layout);
            SetBool("stability", StabilityAssist);
            SetBool("autohover", AutoHoverAssist);
            SetBool("envelope", EnvelopeLimits);
            SetBool("turncoord", TurnCoordination);
            PlayerPrefs.SetInt("lc_set_ghosts", (int)Ghosts);
            PlayerPrefs.Save();
        }

        private static bool GetBool(string key, bool fallback) => PlayerPrefs.GetInt("lc_set_" + key, fallback ? 1 : 0) != 0;
        private static void SetBool(string key, bool value) => PlayerPrefs.SetInt("lc_set_" + key, value ? 1 : 0);

        // Static state survives play sessions when domain reload is disabled.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() => loaded = false;
    }
}
