using UnityEngine;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// Programmatic uGUI instrument panel. Builds its own Canvas (Screen Space
    /// Overlay) and populates text gauges: airspeed, altitude (AGL + MSL bar),
    /// rotor RPM, torque/power, vertical speed, heading, wind, distance to
    /// objective, plus warning banners for VRS / low RPM / engine / crash.
    /// All drawn in code so no prefab or font asset wiring is required
    /// (uses the built-in legacy font "LegacyRuntime.ttf" via Resources fallback).
    /// </summary>
    public class HUD : MonoBehaviour
    {
        public static HUD Instance { get; private set; }

        private FlightState state;
        private MissionManager mission;

        private Text vSpeedText;      // ground speed / airspeed
        private Text altText;
        private Text rpmText;
        private Text powerText;
        private Text vsiText;
        private Text headingText;
        private Text windText;
        private Text navText;
        private Text objectiveText;
        private Text statusBanner;
        private Image rpmBar;
        private Image powerBar;

        private void Awake()
        {
            Instance = this;
            state = FindFirstObjectByType<FlightState>();
            mission = FindFirstObjectByType<MissionManager>();
            BuildUI();
        }

        private void Update()
        {
            KickWatch.Probe("HUD.Update");
            if (state == null) state = FindFirstObjectByType<FlightState>();

            float ias = state != null ? state.ias : 0f;
            vSpeedText.text = $"IAS {ias * 1.944f:0} kt";

            float agl = state != null ? state.altitudeAGL : -1f;
            float msl = state != null && state.craftRoot != null ? state.craftRoot.position.y : 0f;
            altText.text = agl >= 0f ? $"ALT {agl:0} m AGL\nMSL {msl:0} m" : $"MSL {msl:0} m";

            float rpm = state != null ? state.rotorRPM : 0f;
            float nom = state != null && state.config != null ? state.config.rotorRPMNominal : 390f;
            float rpmFrac = nom > 0f ? rpm / nom : 0f;
            rpmText.text = $"ROTOR {rpm:0} RPM ({rpmFrac * 100f:0}%)";
            if (rpmBar != null) rpmBar.fillAmount = Mathf.Clamp01(rpmFrac);

            float power = state != null ? state.power : 0f;
            float tq = state != null ? state.torqueNm : 0f;
            powerText.text = $"PWR {power * 100f:0}%  TRQ {tq:0} Nm";
            if (powerBar != null) powerBar.fillAmount = Mathf.Clamp01(power);

            float vs = 0f;
            if (state != null && state.body != null) vs = state.body.linearVelocity.y;
            vsiText.text = $"VSI {vs:+0.0;-0.0} m/s";

            if (state != null && state.craftRoot != null)
            {
                float hdg = state.craftRoot.eulerAngles.y;
                headingText.text = $"HDG {hdg:000}°";
            }

            if (state != null)
                windText.text = $"WIND {state.windAtCraft.magnitude:0.0} m/s";

            if (mission != null && mission.destPad != null && state != null && state.craftRoot != null)
            {
                float d = Vector3.Distance(state.craftRoot.position, mission.currentObjective);
                navText.text = $"DEST {d / 1000f:0.00} km";

                if (objectiveText != null)
                {
                    // Bearing arrow toward destination (0° = north, 90° = east).
                    Vector3 toDest = mission.currentObjective - state.craftRoot.position;
                    float bearing = Mathf.Atan2(toDest.x, toDest.z) * Mathf.Rad2Deg;
                    if (bearing < 0f) bearing += 360f;
                    float rel = Mathf.DeltaAngle(state.craftRoot.eulerAngles.y, bearing);
                    string arrow = rel < -112f ? "<<  " : rel < -22f ? " \\  " : rel <= 22f ? " ^  " : rel < 112f ? "  / " : "  >>";
                    objectiveText.text = $"DEST {bearing:000}° {arrow}";
                }
            }

            UpdateBanner();
        }

        private void UpdateBanner()
        {
            string msg = null; Color col = Color.white;
            if (mission != null)
            {
                switch (mission.status)
                {
                    case MissionManager.MissionStatus.Crashed: msg = "CRASHED — press R to restart"; col = Color.red; break;
                    case MissionManager.MissionStatus.Complete: msg = "MISSION COMPLETE — press R to fly again"; col = Color.green; break;
                }
            }
            if (msg == null && state != null)
            {
                if (state.vrsIntensity > 0.4f) { msg = "VORTEX RING STATE — lower collective / forward"; col = new Color(1f, 0.6f, 0f); }
                else if (state.stallWarning > 0.4f) { msg = "LOW ROTOR RPM"; col = Color.red; }
                else if (!state.engineOn) { msg = "ENGINE OFFLINE"; col = Color.red; }
            }

            statusBanner.text = msg ?? "";
            statusBanner.color = msg != null ? col : new Color(1f, 1f, 1f, 0f);
        }

        // ---------- UI construction ----------
        private Font font;
        private void BuildUI()
        {
            font = GetFont();

            GameObject canvasGo = new GameObject("HUD");
            canvasGo.transform.SetParent(transform, false);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Scale helper
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;

            // Root panel container (top-left vertical stack)
            RectTransform root = MakeRect(canvasGo.transform, "Gauges", Vector2.zero, new Vector2(300, 400), new Vector2(12, 12), new Vector2(0, 1), Vector2.up, Vector2.up);
            var vle = root.gameObject.AddComponent<VerticalLayoutGroup>();
            vle.childControlWidth = true; vle.childControlHeight = false; vle.spacing = 4f; vle.padding.left = 0;

            vSpeedText = MakeLabel(root, "IAS", 26);
            altText = MakeLabel(root, "ALT", 18);
            rpmText = MakeLabel(root, "RPM", 18);
            rpmBar = MakeBar(root, "rpmBar", Color.Lerp(Color.red, Color.green, 0.5f));
            powerText = MakeLabel(root, "PWR", 18);
            powerBar = MakeBar(root, "powerBar", new Color(0.9f, 0.7f, 0.2f));
            vsiText = MakeLabel(root, "VSI", 18);
            headingText = MakeLabel(root, "HDG", 18);
            windText = MakeLabel(root, "WIND", 18);
            navText = MakeLabel(root, "NAV", 20);

            // Objective marker (top-center)
            var obj = MakeAnchorRect(canvasGo.transform, "Objective", new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(0.5f, 1f));
            objectiveText = MakeLabel(obj, "DEST", 22, TextAnchor.UpperCenter);

            // Status banner (large, centered upper third)
            var bannerGo = MakeAnchorRect(canvasGo.transform, "Banner", new Vector2(0.5f, 0.62f), new Vector2(0f, 0f), new Vector2(0.5f, 0.62f));
            statusBanner = MakeLabel(bannerGo, "", 34, TextAnchor.MiddleCenter);
            statusBanner.rectTransform.anchoredPosition = Vector2.zero;
            statusBanner.resizeTextForBestFit = false;
            var rb = statusBanner.rectTransform; rb.sizeDelta = new Vector2(900, 60); rb.anchoredPosition = Vector2.zero;
        }

        private Font GetFont()
        {
            // Built-in legacy font resource (present in Unity's UI package resources).
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        private RectTransform MakeRect(Transform parent, string name, Vector2 anchoredPos, Vector2 size, Vector2 pivotOffset, Vector2 anchor, Vector2 hAlign, Vector2 vAlign)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchor; rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            return rt;
        }

        private RectTransform MakeAnchorRect(Transform parent, string name, Vector2 anchor, Vector2 anchoredPos, Vector2 pivot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = Vector2.zero;
            return rt;
        }

        private Text MakeLabel(Transform parent, string text, int size, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var go = new GameObject(text.Length > 0 ? "Label_" + text.Substring(0, Mathf.Min(4, text.Length)) : "Label");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = font; t.fontSize = size; t.text = text;
            t.alignment = anchor;
            t.color = Color.white;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            var sh = go.AddComponent<Shadow>(); sh.effectColor = new Color(0, 0, 0, 0.8f); sh.effectDistance = new Vector2(1.5f, -1.5f);
            // For vertical layout sizing
            var le = go.AddComponent<LayoutElement>(); le.preferredHeight = size + 8f;
            return t;
        }

        private Image MakeBar(Transform parent, string name, Color fill)
        {
            var bg = new GameObject(name + "_bg");
            bg.transform.SetParent(parent, false);
            var bgi = bg.AddComponent<Image>(); bgi.color = new Color(0, 0, 0, 0.5f); bgi.raycastTarget = false;
            var le = bg.AddComponent<LayoutElement>(); le.preferredHeight = 14f;

            var fillGo = new GameObject(name + "_fill");
            fillGo.transform.SetParent(bg.transform, false);
            var rt = fillGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var img = fillGo.AddComponent<Image>();
            img.color = fill; img.type = Image.Type.Filled; img.fillMethod = Image.FillMethod.Horizontal; img.fillAmount = 0f;
            img.raycastTarget = false;
            return img;
        }
    }
}