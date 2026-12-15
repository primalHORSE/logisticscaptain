using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// Instrument overlay, built entirely in code (no prefabs or sprites needed):
    ///  - flight data panel (top-left) with collective and torque bars
    ///  - destination bearing and distance (top-centre)
    ///  - attitude indicator (bottom-centre)
    ///  - mission status and timer (top-right)
    ///  - warning / result banner (centre) and a contextual hint line
    ///  - controls reference (bottom-left, toggle with H)
    /// Every element is positioned with explicit anchors, so the layout is the same
    /// at any resolution (scaled from a 1280x720 reference).
    /// </summary>
    public class HUD : MonoBehaviour
    {
        public static HUD Instance { get; private set; }

        public bool showHelp = true;

        private FlightState state;
        private MissionManager mission;

        private Text dataText;
        private Text navText;
        private Text missionText;
        private Text splitText;
        private Text bannerText;
        private Text hintText;
        private Text helpText;
        private GameObject helpPanel;
        private RectTransform collectiveFill;
        private RectTransform hoverMark;
        private RectTransform torqueFill;
        private Image torqueFillImage;
        private RectTransform horizonPivot;
        private RectTransform horizonGround;
        private Font font;

        private readonly StringBuilder sb = new StringBuilder(256);

        private const float BarWidth = 150f;
        private const float HorizonPixelsPerDegree = 2.5f;

        private static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.45f);
        private static readonly Color Amber = new Color(1f, 0.7f, 0.1f);
        private static readonly Color Good = new Color(0.35f, 0.9f, 0.4f);

        private void Awake()
        {
            Instance = this;
            BuildUI();
        }

        private void Start()
        {
            state = FlightState.Instance != null ? FlightState.Instance : FindFirstObjectByType<FlightState>();
            mission = MissionManager.Instance != null ? MissionManager.Instance : FindFirstObjectByType<MissionManager>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.hKey.wasPressedThisFrame) showHelp = !showHelp;
            if (helpPanel.activeSelf != showHelp) helpPanel.SetActive(showHelp);

            if (state == null) return;
            HelicopterConfig cfg = state.config;

            // ---- Flight data ----
            Vector3 wind = state.windAtCraft;
            float windFrom = Mathf.Repeat(Mathf.Atan2(-wind.x, -wind.z) * Mathf.Rad2Deg, 360f);

            sb.Length = 0;
            sb.Append("IAS   ").Append((state.ias * 1.944f).ToString("0")).Append(" kt\n");
            sb.Append("GS    ").Append((state.groundSpeed * 1.944f).ToString("0")).Append(" kt\n");
            sb.Append("ALT   ").Append(state.altitudeAGL.ToString("0")).Append(" m AGL  (")
              .Append(state.altitudeMSL.ToString("0")).Append(" MSL)\n");
            sb.Append("V/S   ").Append(state.verticalSpeed.ToString("+0.0;-0.0;0.0")).Append(" m/s\n");
            sb.Append("HDG   ").Append(state.headingDeg.ToString("000")).Append("\n");
            sb.Append("ROTOR ").Append((state.rotorRPMFraction * 100f).ToString("0")).Append(" %\n");
            sb.Append("FUEL  ").Append(state.fuelKg.ToString("0")).Append(" kg\n");
            sb.Append("WIND  ").Append(windFrom.ToString("000")).Append(" / ")
              .Append((wind.magnitude * 1.944f).ToString("0")).Append(" kt\n");
            sb.Append("SAS   ").Append(state.sasModeName).Append("     G ").Append(state.gForce.ToString("0.0"));
            dataText.text = sb.ToString();

            // ---- Bars ----
            SetBar(collectiveFill, state.collective);
            float rhoRatio = cfg.DensityAt(state.altitudeMSL) / cfg.airDensitySeaLevel;
            hoverMark.anchoredPosition = new Vector2(BarWidth * cfg.HoverCollective(rhoRatio), 0f);
            SetBar(torqueFill, state.torqueFraction);
            torqueFillImage.color = state.torqueFraction > 0.95f ? Color.red : (state.torqueFraction > 0.85f ? Amber : Good);

            // ---- Attitude indicator ----
            horizonPivot.localRotation = Quaternion.Euler(0f, 0f, state.rollDeg);
            horizonGround.anchoredPosition = new Vector2(0f, -Mathf.Clamp(state.pitchDeg, -60f, 60f) * HorizonPixelsPerDegree);

            // ---- Navigation and mission ----
            if (mission != null && mission.Level != null && mission.destPad != null && state.craftRoot != null)
            {
                Vector3 toObjective = mission.currentObjective - state.craftRoot.position;
                float bearing = Mathf.Repeat(Mathf.Atan2(toObjective.x, toObjective.z) * Mathf.Rad2Deg, 360f);
                float rel = Mathf.DeltaAngle(state.headingDeg, bearing);
                string arrow = Mathf.Abs(rel) <= 5f ? "^"
                             : rel < -90f ? "<<" : rel < 0f ? "<"
                             : rel > 90f ? ">>" : ">";
                float d = mission.distanceToObjective;
                string dist = d >= 1000f ? (d / 1000f).ToString("0.00") + " km" : d.ToString("0") + " m";
                navText.text = $"{mission.objectiveLabel}   {bearing:000}   {dist}   {arrow}";

                LevelDefinition level = mission.Level;
                float shownTime = mission.status == MissionManager.MissionStatus.Complete ? mission.finishTime : mission.elapsed;
                sb.Length = 0;
                sb.Append(level.name).Append("  (").Append(mission.LevelIndex + 1).Append('/').Append(mission.Levels.Count).Append(")\n");
                sb.Append(FormatTime(shownTime)).Append('\n');
                if (level.timeLimit > 0f) sb.Append("LIMIT ").Append(FormatTime(level.timeLimit)).Append('\n');
                if (mission.GateCount > 0) sb.Append("GATES ").Append(mission.GatesPassed).Append('/').Append(mission.GateCount).Append('\n');
                if (mission.bestTimeSec < float.MaxValue) sb.Append("PB    ").Append(FormatTime(mission.bestTimeSec)).Append('\n');
                if (mission.ghostTime > 0f) sb.Append("GHOST ").Append(FormatTime(mission.ghostTime)).Append(' ').Append(mission.ghostName).Append('\n');
                AppendMedal(level.goldTime, "GOLD  ");
                missionText.text = sb.ToString();

                if (mission.hasSplit && mission.splitAge < 4f)
                {
                    float delta = mission.splitDelta;
                    splitText.text = (delta >= 0f ? "+" : "-") + Mathf.Abs(delta).ToString("0.00");
                    Color c = delta > 0f ? new Color(1f, 0.35f, 0.3f) : new Color(0.4f, 1f, 0.5f);
                    c.a = Mathf.Clamp01(4f - mission.splitAge);
                    splitText.color = c;
                }
                else
                {
                    splitText.text = "";
                }
            }

            UpdateBanner(cfg);
        }

        private void UpdateBanner(HelicopterConfig cfg)
        {
            string banner = "";
            Color bannerColor = Color.white;
            string hint = "";

            MissionManager.MissionStatus status = mission != null ? mission.status : MissionManager.MissionStatus.InFlight;

            if (state.crashed || status == MissionManager.MissionStatus.Crashed)
            {
                banner = string.IsNullOrEmpty(state.crashReason) ? "CRASHED" : "CRASHED: " + state.crashReason;
                bannerColor = Color.red;
                hint = "Press R to restart";
            }
            else if (status == MissionManager.MissionStatus.Failed)
            {
                banner = mission.failReason;
                bannerColor = Color.red;
                hint = "Press R to restart";
            }
            else if (status == MissionManager.MissionStatus.Complete)
            {
                banner = "FINISH  " + FormatTime(mission.finishTime);
                bannerColor = Good;
                sb.Length = 0;
                if (mission.earnedMedal != Medal.None) sb.Append(mission.earnedMedal.ToString().ToUpperInvariant()).Append(" MEDAL   ");
                if (mission.newPersonalBest) sb.Append("NEW PERSONAL BEST   ");
                if (mission.lastLandingHard) sb.Append("hard landing ").Append(mission.lastTouchdownSpeed.ToString("0.0")).Append(" m/s   ");
                sb.Append("R retry   N next level");
                hint = sb.ToString();
            }
            else if (state.inAutorotation)
            {
                banner = "ENGINE OUT: AUTOROTATE";
                bannerColor = Color.red;
                hint = "Lower collective, hold 60 kt, flare near the ground, then cushion with collective";
            }
            else if (state.lowRotorRpm)
            {
                banner = "LOW ROTOR RPM";
                bannerColor = Color.red;
                hint = "Lower collective";
            }
            else if (state.vrsIntensity > 0.4f)
            {
                banner = "VORTEX RING: FLY FORWARD";
                bannerColor = Amber;
                hint = "Descending too fast with no airspeed";
            }
            else if (state.fuelKg < cfg.fuelCapacityKg * 0.1f && state.engineOn)
            {
                banner = "LOW FUEL";
                bannerColor = Amber;
            }
            else if (status == MissionManager.MissionStatus.Preparing)
            {
                if (!state.engineOn) hint = "Engine off. Press K to start";
                else if (state.rotorRPMFraction < 0.97f) hint = "Rotor spooling up...";
                else hint = "Ready. Raise the collective to lift off: the clock starts when the skids leave the ground";
            }
            else if (state.grounded && mission != null && mission.GatesPassed < mission.GateCount)
            {
                hint = "Down before all gates are cleared: fly the remaining gates, then land";
            }
            else if (state.grounded && mission != null && mission.distanceToFinish > mission.arrivalRadius)
            {
                hint = "Landed away from the finish pad";
            }

            bannerText.text = banner;
            bannerText.color = bannerColor;
            hintText.text = hint;
        }

        private static string FormatTime(float seconds)
        {
            int hundredths = Mathf.Max(0, Mathf.FloorToInt(seconds * 100f));
            int minutes = hundredths / 6000;
            int secs = hundredths / 100 % 60;
            return minutes + ":" + secs.ToString("00") + "." + (hundredths % 100).ToString("00");
        }

        private void AppendMedal(float time, string label)
        {
            if (time > 0f) sb.Append(label).Append(FormatTime(time)).Append('\n');
        }

        private static void SetBar(RectTransform fill, float fraction)
        {
            fill.sizeDelta = new Vector2(BarWidth * Mathf.Clamp01(fraction), fill.sizeDelta.y);
        }

        // ============================= UI CONSTRUCTION =============================

        private void BuildUI()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            GameObject canvasGo = new GameObject("HUD Canvas");
            canvasGo.transform.SetParent(transform, false);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            Transform root = canvasGo.transform;

            Vector2 topLeft = new Vector2(0f, 1f);
            Vector2 topCentre = new Vector2(0.5f, 1f);
            Vector2 topRight = new Vector2(1f, 1f);
            Vector2 bottomLeft = new Vector2(0f, 0f);
            Vector2 bottomCentre = new Vector2(0.5f, 0f);
            Vector2 centre = new Vector2(0.5f, 0.5f);

            // ---- Flight data panel (top-left) ----
            RectTransform panel = MakeImage("DataPanel", root, topLeft, topLeft, new Vector2(12f, -12f), new Vector2(250f, 262f), PanelColor).rectTransform;
            dataText = MakeText("Data", panel, topLeft, topLeft, new Vector2(10f, -8f), new Vector2(236f, 190f), 17, TextAnchor.UpperLeft);
            dataText.lineSpacing = 1.05f;

            MakeText("CollLabel", panel, topLeft, topLeft, new Vector2(10f, -204f), new Vector2(60f, 20f), 15, TextAnchor.MiddleLeft).text = "COLL";
            RectTransform collBack = MakeImage("CollBack", panel, topLeft, topLeft, new Vector2(70f, -207f), new Vector2(BarWidth, 14f), new Color(1f, 1f, 1f, 0.15f)).rectTransform;
            collectiveFill = MakeImage("CollFill", collBack, bottomLeft, bottomLeft, Vector2.zero, new Vector2(0f, 14f), new Color(0.4f, 0.75f, 1f)).rectTransform;
            // Tick showing the collective that holds a hover at the current altitude.
            hoverMark = MakeImage("HoverMark", collBack, bottomLeft, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2f, 20f), Color.white).rectTransform;

            MakeText("TrqLabel", panel, topLeft, topLeft, new Vector2(10f, -230f), new Vector2(60f, 20f), 15, TextAnchor.MiddleLeft).text = "TRQ";
            RectTransform trqBack = MakeImage("TrqBack", panel, topLeft, topLeft, new Vector2(70f, -233f), new Vector2(BarWidth, 14f), new Color(1f, 1f, 1f, 0.15f)).rectTransform;
            torqueFillImage = MakeImage("TrqFill", trqBack, bottomLeft, bottomLeft, Vector2.zero, new Vector2(0f, 14f), Good);
            torqueFill = torqueFillImage.rectTransform;

            // ---- Destination (top-centre) ----
            navText = MakeText("Nav", root, topCentre, topCentre, new Vector2(0f, -12f), new Vector2(520f, 30f), 22, TextAnchor.UpperCenter);

            // ---- Mission clock (top-right) ----
            missionText = MakeText("Mission", root, topRight, topRight, new Vector2(-16f, -12f), new Vector2(340f, 170f), 19, TextAnchor.UpperRight);
            splitText = MakeText("Split", root, centre, centre, new Vector2(0f, 70f), new Vector2(300f, 44f), 36, TextAnchor.MiddleCenter);
            splitText.fontStyle = FontStyle.Bold;

            // ---- Banner and hint (centre) ----
            bannerText = MakeText("Banner", root, centre, centre, new Vector2(0f, 150f), new Vector2(1000f, 50f), 34, TextAnchor.MiddleCenter);
            bannerText.fontStyle = FontStyle.Bold;
            hintText = MakeText("Hint", root, centre, centre, new Vector2(0f, 110f), new Vector2(1000f, 30f), 19, TextAnchor.MiddleCenter);

            // ---- Attitude indicator (bottom-centre) ----
            Image sky = MakeImage("Attitude", root, bottomCentre, bottomCentre, new Vector2(0f, 16f), new Vector2(150f, 150f), new Color(0.25f, 0.5f, 0.85f, 0.85f));
            sky.gameObject.AddComponent<RectMask2D>();
            horizonPivot = MakeRect("HorizonPivot", sky.rectTransform, centre, centre, Vector2.zero, Vector2.zero);
            // Brown half below the horizon line; its top edge is the horizon.
            horizonGround = MakeImage("Ground", horizonPivot, centre, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(700f, 400f), new Color(0.45f, 0.3f, 0.15f, 0.9f)).rectTransform;
            MakeImage("HorizonLine", horizonGround, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(700f, 2f), Color.white);
            // Fixed aircraft symbol
            MakeImage("WingL", sky.rectTransform, centre, centre, new Vector2(-32f, 0f), new Vector2(34f, 3f), Amber);
            MakeImage("WingR", sky.rectTransform, centre, centre, new Vector2(32f, 0f), new Vector2(34f, 3f), Amber);
            MakeImage("Dot", sky.rectTransform, centre, centre, Vector2.zero, new Vector2(5f, 5f), Amber);

            // ---- Controls reference (bottom-left) ----
            Image help = MakeImage("HelpPanel", root, bottomLeft, bottomLeft, new Vector2(12f, 12f), new Vector2(330f, 214f), PanelColor);
            helpPanel = help.gameObject;
            helpText = MakeText("Help", help.rectTransform, topLeft, topLeft, new Vector2(10f, -8f), new Vector2(314f, 202f), 14, TextAnchor.UpperLeft);
            helpText.text =
                "W / S        cyclic forward / back\n" +
                "A / D        cyclic left / right\n" +
                "Q / E        pedals (yaw)\n" +
                "Shift / Ctrl collective up / down\n" +
                "Mouse wheel  fine collective\n" +
                "T            SAS mode (ATT / RATE)\n" +
                "K            engine on / off\n" +
                "R            restart level\n" +
                "N / B        next / previous level\n" +
                "H            hide this help";
        }

        private RectTransform MakeRect(string objectName, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2 size)
        {
            GameObject go = new GameObject(objectName, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            return rt;
        }

        private Text MakeText(string objectName, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2 size, int fontSize, TextAnchor alignment)
        {
            RectTransform rt = MakeRect(objectName, parent, anchor, pivot, anchoredPos, size);
            Text text = rt.gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = Color.white;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = "";
            Shadow shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return text;
        }

        private Image MakeImage(string objectName, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2 size, Color color)
        {
            RectTransform rt = MakeRect(objectName, parent, anchor, pivot, anchoredPos, size);
            Image image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
    }
}
