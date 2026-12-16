using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// Instrument overlay, built entirely in code (no prefabs, sprites or
    /// external assets needed). Styled after a glass-cockpit primary flight
    /// display:
    ///  - flight data column (top-left) with collective and torque bars
    ///  - destination strip (top-centre)
    ///  - mission card (top-right) with the race clock and gate count
    ///  - artificial horizon (bottom-centre) and controls reference (bottom-left, H)
    ///  - caution / advisory banner and contextual hint line (centre)
    /// Panels are rounded with a hairline border, generated at runtime from a
    /// single sliced sprite, so the layout is identical at any resolution
    /// (scaled from a 1280x720 reference).
    /// </summary>
    public class HUD : MonoBehaviour
    {
        public static HUD Instance { get; private set; }

        /// <summary>Shared by the pause menu so both layers use the same font and sprites.</summary>
        public static Font SharedFont { get; private set; }
        public static Sprite SharedRoundedSprite { get; private set; }

        public bool showHelp;

        private FlightState state;
        private MissionManager mission;

        private Text dataText;
        private Text navLabel;
        private Text navDist;
        private Text navArrow;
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

        private GameObject bannerRoot;
        private Image bannerBackdrop;
        private GameObject hintRoot;
        private CanvasGroup hintGroup;

        // Transient banner styling, eased per frame so cautions do not pop.
        private string bannerTarget = "";
        private Color bannerColorTarget = Color.white;
        private Color bannerColorCurrent = Color.white;
        private bool bannerShown;
        private bool hudHidden;

        private string hintTarget = "";
        private float hintAlpha;

        private readonly StringBuilder sb = new StringBuilder(256);

        private const float BarWidth = 150f;
        private const float HorizonPixelsPerDegree = 2.2f;

        // ---- Palette (glass-cockpit: cool neutrals, sparing colour) ----
        private static readonly Color PanelFill = new Color(0.043f, 0.055f, 0.078f, 0.78f);
        private static readonly Color PanelBorder = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color BarTrack = new Color(1f, 1f, 1f, 0.07f);
        private static readonly Color TextPrimary = new Color(0.925f, 0.945f, 0.965f, 1f);
        private static readonly Color TextDim = new Color(0.60f, 0.65f, 0.71f, 1f);
        private static readonly Color Teal = new Color(0.30f, 0.82f, 0.72f);
        private static readonly Color Blue = new Color(0.45f, 0.72f, 1f);
        private static readonly Color Amber = new Color(1f, 0.72f, 0.20f);
        private static readonly Color Red = new Color(0.95f, 0.33f, 0.28f);
        private static readonly Color Green = new Color(0.42f, 0.85f, 0.47f);
        private static readonly Color Gold = new Color(1f, 0.84f, 0.35f);

        private static readonly Vector2 AnchorBottomLeft = new Vector2(0f, 0f);
        private static readonly Vector2 AnchorTopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 AnchorTopCentre = new Vector2(0.5f, 1f);
        private static readonly Vector2 AnchorTopRight = new Vector2(1f, 1f);
        private static readonly Vector2 AnchorBottomCentre = new Vector2(0.5f, 0f);
        private static readonly Vector2 AnchorCentre = new Vector2(0.5f, 0.5f);

        private Font font;
        private Sprite roundedSprite;
        private Texture2D attitudeTexture;
        private RectTransform hudRoot;
        private CanvasGroup hudGroup;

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
            // While the pause menu is open the HUD steps aside.
            bool menuOpen = PauseMenu.Instance != null && PauseMenu.Instance.IsOpen;
            if (hudGroup != null)
            {
                float target = hudHidden ? 0f : (menuOpen ? 0f : 1f);
                hudGroup.alpha = Mathf.MoveTowards(hudGroup.alpha, target, Time.unscaledDeltaTime * 6f);
                hudGroup.interactable = hudGroup.alpha > 0.01f;
                hudGroup.blocksRaycasts = hudGroup.interactable;
            }

            Keyboard kb = Keyboard.current;
            if (kb != null && !menuOpen)
            {
                // H hides the help; U hides the whole instrument overlay for a clean view.
                if (kb.hKey.wasPressedThisFrame) showHelp = !showHelp;
                if (kb.uKey.wasPressedThisFrame) hudHidden = !hudHidden;
            }
            if (helpPanel != null && helpPanel.activeSelf != showHelp) helpPanel.SetActive(showHelp);

            if (state == null) return;
            HelicopterConfig cfg = state.config;

            UpdateFlightData();
            UpdateBars(cfg);
            UpdateAttitude();
            UpdateMission();
            UpdateBanner(cfg);
        }

        // ============================= UPDATES =============================

        private void UpdateFlightData()
        {
            Vector3 wind = state.windAtCraft;
            float windFrom = Mathf.Repeat(Mathf.Atan2(-wind.x, -wind.z) * Mathf.Rad2Deg, 360f);

            sb.Length = 0;
            Row("IAS", (state.ias * 1.944f).ToString("0") + " KT");
            Row("GS", (state.groundSpeed * 1.944f).ToString("0") + " KT",
                windFrom.ToString("000") + "°/" + (wind.magnitude * 1.944f).ToString("0"));
            Row("ALT", state.altitudeAGL.ToString("0") + " M", state.altitudeMSL.ToString("0") + " MSL");
            Row("V/S", state.verticalSpeed.ToString("+0.0;-0.0;0.0") + " M/S");
            Row("HDG", state.headingDeg.ToString("000") + "°");
            Row("NR", (state.rotorRPMFraction * 100f).ToString("0") + " %");
            Row("FUEL", state.fuelKg.ToString("0") + " KG");
            Row("SAS", state.sasModeName + (state.yawAssist ? "" : " · YAW OFF"),
                state.gForce.ToString("0.0") + " G");
            dataText.text = sb.ToString();

            dataText.color = state.sasOff ? Amber : (state.sasModeName == "RATE" ? Teal : TextPrimary);
        }

        private void Row(string label, string value, string secondary = null)
        {
            sb.Append("<size=11><color=#").Append(Hex(TextDim)).Append(">")
              .Append(label).Append("</color></size>  <b>")
              .Append(value).Append("</b>");
            if (!string.IsNullOrEmpty(secondary))
                sb.Append("  <size=12><color=#").Append(Hex(TextDim)).Append(">")
                  .Append(secondary).Append("</color></size>");
            sb.Append('\n');
        }

        private static string Hex(Color c)
        {
            Color32 v = c;
            return v.r.ToString("X2") + v.g.ToString("X2") + v.b.ToString("X2");
        }

        private void UpdateBars(HelicopterConfig cfg)
        {
            SetBar(collectiveFill, state.collective);
            float rhoRatio = cfg.DensityAt(state.altitudeMSL) / cfg.airDensitySeaLevel;
            hoverMark.anchoredPosition = new Vector2(BarWidth * cfg.HoverCollective(rhoRatio), 0f);

            SetBar(torqueFill, state.torqueFraction);
            torqueFillImage.color = state.torqueFraction > 0.95f ? Red
                                  : state.torqueFraction > 0.85f ? Amber : Teal;
        }

        private void UpdateAttitude()
        {
            horizonPivot.localRotation = Quaternion.Euler(0f, 0f, state.rollDeg);
            horizonGround.anchoredPosition = new Vector2(0f, -Mathf.Clamp(state.pitchDeg, -60f, 60f) * HorizonPixelsPerDegree);
        }

        private void UpdateMission()
        {
            if (mission == null || mission.Level == null || mission.destPad == null || state.craftRoot == null) return;

            // ---- Destination strip ----
            Vector3 toObjective = mission.currentObjective - state.craftRoot.position;
            float bearing = Mathf.Repeat(Mathf.Atan2(toObjective.x, toObjective.z) * Mathf.Rad2Deg, 360f);
            float rel = Mathf.DeltaAngle(state.headingDeg, bearing);
            navArrow.text = Mathf.Abs(rel) <= 5f ? "▲"
                          : rel < -90f ? "◀◀" : rel < 0f ? "◀"
                          : rel > 90f ? "▶▶" : "▶";
            float d = mission.distanceToObjective;
            navDist.text = d >= 1000f ? (d / 1000f).ToString("0.0") + " KM" : d.ToString("0") + " M";
            navLabel.text = mission.objectiveLabel.ToUpperInvariant();

            // ---- Mission card ----
            LevelDefinition level = mission.Level;
            float shownTime = mission.status == MissionManager.MissionStatus.Complete ? mission.finishTime : mission.elapsed;
            bool running = mission.status != MissionManager.MissionStatus.Preparing
                        && mission.status != MissionManager.MissionStatus.Complete;

            sb.Length = 0;
            sb.Append("<size=13><color=#").Append(Hex(TextDim)).Append(">")
              .Append(mission.LevelIndex + 1).Append('/').Append(mission.Levels.Count)
              .Append("</color></size>");
            sb.Append("   <b><size=21>").Append(FormatTime(shownTime)).Append("</size></b>");
            if (running) sb.Append("  <size=12><color=#").Append(Hex(Red)).Append(">●</color></size>");
            sb.Append('\n');

            sb.Append("<size=13><color=#").Append(Hex(TextDim)).Append(">")
              .Append(level.name.ToUpperInvariant()).Append("</color></size>");
            if (level.timeLimit > 0f)
            {
                sb.Append("   <size=11><color=#").Append(Hex(TextDim)).Append(">LIMIT ")
                  .Append(FormatTime(level.timeLimit)).Append("</color></size>");
            }
            sb.Append('\n');

            if (mission.GateCount > 0)
            {
                sb.Append("<size=11><color=#").Append(Hex(TextDim)).Append(">GATES  </color></size><b>")
                  .Append(mission.GatesPassed).Append('/').Append(mission.GateCount).Append("</b>");
                if (mission.bestTimeSec < float.MaxValue)
                    sb.Append("     <size=11><color=#").Append(Hex(TextDim)).Append(">PB  </color></size>")
                      .Append(FormatTime(mission.bestTimeSec));
                sb.Append('\n');
            }
            if (mission.ghostTime > 0f)
            {
                sb.Append("<size=11><color=#").Append(Hex(TextDim)).Append(">GHOST </color></size>")
                  .Append(FormatTime(mission.ghostTime))
                  .Append("  <size=10><color=#").Append(Hex(TextDim)).Append(">")
                  .Append(mission.ghostName)
                  .Append("</color></size>");
            }
            missionText.text = sb.ToString();

            // ---- Gate split versus the ghost ----
            if (mission.hasSplit && mission.splitAge < 4f)
            {
                float delta = mission.splitDelta;
                splitText.text = (delta >= 0f ? "+" : "−") + Mathf.Abs(delta).ToString("0.00");
                Color c = delta > 0f ? Red : Green;
                c.a = Mathf.Clamp01(4f - mission.splitAge);
                splitText.color = c;
            }
            else
            {
                splitText.text = "";
            }
        }

        private void UpdateBanner(HelicopterConfig cfg)
        {
            string banner = "";
            Color bannerColor = TextPrimary;
            string hint = "";

            MissionManager.MissionStatus status = mission != null ? mission.status : MissionManager.MissionStatus.InFlight;

            if (state.crashed || status == MissionManager.MissionStatus.Crashed)
            {
                banner = string.IsNullOrEmpty(state.crashReason) ? "CRASHED" : "CRASHED — " + state.crashReason;
                bannerColor = Red;
                hint = "Press R to restart";
            }
            else if (status == MissionManager.MissionStatus.Failed)
            {
                banner = mission.failReason;
                bannerColor = Red;
                hint = "Press R to restart";
            }
            else if (status == MissionManager.MissionStatus.Complete)
            {
                banner = "FINISH  ·  " + FormatTime(mission.finishTime);
                bannerColor = Gold;
                sb.Length = 0;
                if (mission.earnedMedal != Medal.None) sb.Append(mission.earnedMedal.ToString().ToUpperInvariant()).Append(" MEDAL   ");
                if (mission.newPersonalBest) sb.Append("NEW PERSONAL BEST   ");
                if (mission.lastLandingHard) sb.Append("HARD LANDING ").Append(mission.lastTouchdownSpeed.ToString("0.0")).Append(" M/S   ");
                sb.Append("R  RETRY      N  NEXT LEVEL");
                hint = sb.ToString();
            }
            else if (state.inAutorotation)
            {
                banner = "ENGINE OUT — AUTOROTATE";
                bannerColor = Red;
                hint = "Lower collective, hold 60 kt, flare near the ground, then cushion with collective";
            }
            else if (state.lowRotorRpm)
            {
                banner = "LOW ROTOR RPM";
                bannerColor = Red;
                hint = "Lower collective";
            }
            else if (state.vrsIntensity > 0.4f)
            {
                banner = "VORTEX RING STATE — FLY FORWARD";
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
                if (!state.engineOn) hint = "Engine off — press K to start";
                else if (state.rotorRPMFraction < 0.97f) hint = "Rotor spooling up…";
                else hint = "Ready — raise the collective to lift off. The clock starts when the skids leave the ground";
            }
            else if (state.grounded && mission != null && mission.GatesPassed < mission.GateCount)
            {
                hint = "Down before all gates are cleared — fly the remaining gates, then land";
            }
            else if (state.grounded && mission != null && mission.distanceToFinish > mission.arrivalRadius)
            {
                hint = "Landed away from the finish pad";
            }

            if (banner != bannerTarget)
            {
                bannerTarget = banner;
                bannerColorTarget = bannerColor;
                bannerColorCurrent = bannerColor;
                bannerShown = !string.IsNullOrEmpty(banner);
                bannerText.text = banner;
                bannerText.color = bannerColorCurrent;
                bannerRoot.SetActive(bannerShown);
            }
            else if (bannerShown)
            {
                // Ease the tint towards the target so state changes glide.
                bannerColorCurrent = Color.Lerp(bannerColorCurrent, bannerColorTarget, Time.unscaledDeltaTime * 8f);
                bannerText.color = bannerColorCurrent;
            }
            if (bannerBackdrop != null)
                bannerBackdrop.color = new Color(bannerColorCurrent.r, bannerColorCurrent.g, bannerColorCurrent.b, bannerShown ? 0.14f : 0f);

            if (hint != hintTarget)
            {
                hintTarget = hint;
                hintText.text = hint;
                hintRoot.SetActive(!string.IsNullOrEmpty(hint));
            }
            hintAlpha = Mathf.MoveTowards(hintAlpha, hintRoot.activeSelf ? 1f : 0f, Time.unscaledDeltaTime * 3f);
            hintGroup.alpha = hintAlpha;
        }

        private static string FormatTime(float seconds)
        {
            int hundredths = Mathf.Max(0, Mathf.FloorToInt(seconds * 100f));
            int minutes = hundredths / 6000;
            int secs = hundredths / 100 % 60;
            return minutes + ":" + secs.ToString("00") + "." + (hundredths % 100).ToString("00");
        }

        private static void SetBar(RectTransform fill, float fraction)
        {
            fill.sizeDelta = new Vector2(BarWidth * Mathf.Clamp01(fraction), fill.sizeDelta.y);
        }

        // ============================= UI CONSTRUCTION =============================

        private void BuildUI()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            roundedSprite = MakeRoundedSprite();
            SharedFont = font;
            SharedRoundedSprite = roundedSprite;
            attitudeTexture = MakeAttitudeTexture();

            GameObject canvasGo = new GameObject("HUD Canvas");
            canvasGo.transform.SetParent(transform, false);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            hudRoot = canvasGo.transform as RectTransform;
            Transform root = canvasGo.transform;

            BuildFlightDataPanel(root);
            BuildNavStrip(root);
            BuildMissionPanel(root);
            BuildAttitudeIndicator(root);
            BuildHelpPanel(root);
            BuildBanner(root);
            hudGroup = canvasGo.AddComponent<CanvasGroup>();
        }

        private void BuildFlightDataPanel(Transform root)
        {
            RectTransform panel = MakePanel("DataPanel", root, AnchorTopLeft, AnchorTopLeft,
                new Vector2(12f, -12f), new Vector2(212f, 234f));

            dataText = MakeText("Data", panel, AnchorTopLeft, AnchorTopLeft, new Vector2(12f, -10f), new Vector2(190f, 176f), 14, TextAnchor.UpperLeft);
            dataText.lineSpacing = 1.18f;

            MakeText("CollLabel", panel, AnchorTopLeft, AnchorTopLeft, new Vector2(12f, -192f), new Vector2(120f, 16f), 11, TextAnchor.MiddleLeft, TextDim).text = "COLLECTIVE";
            RectTransform collBack = MakeBarTrack("CollBack", panel, new Vector2(12f, -208f));
            collectiveFill = MakeImage("CollFill", collBack, AnchorBottomLeft, AnchorBottomLeft, Vector2.zero, new Vector2(0f, 8f), Blue).rectTransform;
            // Tick showing the collective that holds a hover at the current altitude.
            hoverMark = MakeImage("HoverMark", collBack, AnchorBottomLeft, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2f, 14f), TextPrimary).rectTransform;

            MakeText("TrqLabel", panel, AnchorTopLeft, AnchorTopLeft, new Vector2(12f, -222f), new Vector2(120f, 16f), 11, TextAnchor.MiddleLeft, TextDim).text = "TORQUE";
            RectTransform trqBack = MakeBarTrack("TrqBack", panel, new Vector2(12f, -238f));
            torqueFillImage = MakeImage("TrqFill", trqBack, AnchorBottomLeft, AnchorBottomLeft, Vector2.zero, new Vector2(0f, 8f), Teal);
            torqueFill = torqueFillImage.rectTransform;
        }

        private void BuildNavStrip(Transform root)
        {
            RectTransform strip = MakePanel("NavStrip", root, AnchorTopCentre, AnchorTopCentre, new Vector2(0f, -12f), new Vector2(330f, 36f));

            navLabel = MakeText("NavLabel", strip, AnchorTopLeft, AnchorTopLeft, new Vector2(12f, -9f), new Vector2(150f, 18f), 12, TextAnchor.MiddleLeft, TextDim);
            navDist = MakeText("NavDist", strip, AnchorTopCentre, AnchorTopCentre, new Vector2(0f, -9f), new Vector2(110f, 18f), 16, TextAnchor.MiddleCenter);
            navDist.fontStyle = FontStyle.Bold;
            navArrow = MakeText("NavArrow", strip, AnchorTopRight, AnchorTopRight, new Vector2(-12f, -8f), new Vector2(60f, 20f), 16, TextAnchor.MiddleRight);
            navArrow.color = Teal;
        }

        private void BuildMissionPanel(Transform root)
        {
            RectTransform panel = MakePanel("MissionPanel", root, AnchorTopRight, AnchorTopRight, new Vector2(-12f, -12f), new Vector2(240f, 96f));
            missionText = MakeText("Mission", panel, AnchorTopRight, AnchorTopRight, new Vector2(-12f, -8f), new Vector2(220f, 82f), 14, TextAnchor.UpperRight);
            missionText.lineSpacing = 1.22f;

            splitText = MakeText("Split", root, AnchorCentre, AnchorCentre, new Vector2(0f, 96f), new Vector2(300f, 44f), 36, TextAnchor.MiddleCenter);
            splitText.fontStyle = FontStyle.Bold;
        }

        private void BuildAttitudeIndicator(Transform root)
        {
            const float R = 70f;

            // Bezel behind the dial.
            RectTransform bezel = MakeRect("AttBezel", root, AnchorBottomCentre, AnchorBottomCentre, new Vector2(0f, 18f), new Vector2(R * 2f + 8f, R * 2f + 8f));
            Image bezelImg = bezel.gameObject.AddComponent<Image>();
            bezelImg.sprite = roundedSprite;
            bezelImg.type = Image.Type.Sliced;
            bezelImg.color = PanelFill;
            bezelImg.raycastTarget = false;

            // The dial: sky/ground painted on a wide band that rolls and slides
            // behind a rectangular mask, so the gradient always fills the window.
            GameObject clipGo = new GameObject("AttClip");
            clipGo.transform.SetParent(root, false);
            RectTransform clipRt = clipGo.AddComponent<RectTransform>();
            clipRt.anchorMin = AnchorBottomCentre;
            clipRt.anchorMax = AnchorBottomCentre;
            clipRt.pivot = new Vector2(0.5f, 0.5f);
            clipRt.anchoredPosition = new Vector2(0f, 18f);
            clipRt.sizeDelta = new Vector2(R * 2f, R * 2f);
            Image clipMask = clipGo.AddComponent<Image>();
            clipMask.sprite = MakeCircleSprite();
            clipMask.raycastTarget = false;
            clipGo.AddComponent<Mask>().showMaskGraphic = false;

            // Band: 4x wide so the gradient survives any roll angle.
            GameObject bandGo = new GameObject("AttBand", typeof(RectTransform));
            bandGo.transform.SetParent(clipRt, false);
            RectTransform bandRt = bandGo.GetComponent<RectTransform>();
            bandRt.anchorMin = AnchorCentre;
            bandRt.anchorMax = AnchorCentre;
            bandRt.sizeDelta = new Vector2(700f, 700f);
            Image band = bandGo.AddComponent<Image>();
            band.sprite = MakePlainSprite();
            band.type = Image.Type.Sliced;
            band.color = Color.white;
            band.raycastTarget = false;
            band.material = new Material(Shader.Find("UI/Default"))
            {
                mainTexture = attitudeTexture,
                // Sliced tiling would repeat the gradient four times per axis.
                mainTextureScale = new Vector2(1f / bandRt.rect.width, 1f / bandRt.rect.height),
                mainTextureOffset = new Vector2(0.5f, 0.5f),
            };

            // Pivot at the band centre (the horizon); roll here, pitch on the ground.
            horizonPivot = MakeRect("HorizonPivot", bandRt, AnchorCentre, AnchorCentre, Vector2.zero, Vector2.zero);
            // Ground half below the horizon line; its top edge is the horizon.
            horizonGround = MakeImage("Ground", horizonPivot, AnchorCentre, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(700f, 350f), Color.clear).rectTransform;
            MakeImage("HorizonLine", horizonGround, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(700f, 1.5f), TextPrimary);

            // Fixed aircraft reference symbol.
            MakeImage("WingL", clipRt, AnchorCentre, AnchorCentre, new Vector2(-26f, 0f), new Vector2(26f, 2.5f), Amber);
            MakeImage("WingR", clipRt, AnchorCentre, AnchorCentre, new Vector2(26f, 0f), new Vector2(26f, 2.5f), Amber);
            MakeImage("Dot", clipRt, AnchorCentre, AnchorCentre, Vector2.zero, new Vector2(4f, 4f), Amber);
        }

        private void BuildHelpPanel(Transform root)
        {
            RectTransform panel = MakePanel("HelpPanel", root, AnchorBottomLeft, AnchorBottomLeft, new Vector2(12f, 12f), new Vector2(280f, 252f));
            helpPanel = panel.gameObject;
            MakeText("HelpTitle", panel, AnchorTopLeft, AnchorTopLeft, new Vector2(12f, -8f), new Vector2(180f, 16f), 11, TextAnchor.MiddleLeft, TextDim).text = "CONTROLS";
            helpText = MakeText("Help", panel, AnchorTopLeft, AnchorTopLeft, new Vector2(12f, -30f), new Vector2(258f, 212f), 12, TextAnchor.UpperLeft);
            helpText.lineSpacing = 1.26f;
            helpText.text =
                "<color=#" + Hex(TextDim) + ">W / S</color>        cyclic forward / back\n" +
                "<color=#" + Hex(TextDim) + ">A / D</color>        cyclic left / right\n" +
                "<color=#" + Hex(TextDim) + ">Q / E</color>        pedals (yaw)\n" +
                "<color=#" + Hex(TextDim) + ">SHIFT / CTRL</color>  collective up / down\n" +
                "<color=#" + Hex(TextDim) + ">WHEEL</color>       fine collective\n" +
                "<color=#" + Hex(TextDim) + ">T</color>            SAS mode (ATT / RATE / OFF)\n" +
                "<color=#" + Hex(TextDim) + ">Y</color>            SAS off — manual\n" +
                "<color=#" + Hex(TextDim) + ">8</color>            yaw assist on / off\n" +
                "<color=#" + Hex(TextDim) + ">K</color>            engine on / off\n" +
                "<color=#" + Hex(TextDim) + ">R</color>            restart level\n" +
                "<color=#" + Hex(TextDim) + ">N / B</color>        next / previous level\n" +
                "<color=#" + Hex(TextDim) + ">H</color>            hide this help\n" +
                "<color=#" + Hex(TextDim) + ">U</color>            hide the whole HUD";
        }

        private void BuildBanner(Transform root)
        {
            bannerRoot = MakeRect("BannerRoot", root, AnchorCentre, AnchorCentre, new Vector2(0f, 140f), Vector2.zero).gameObject;
            bannerBackdrop = MakeImage("BannerBack", bannerRoot.transform, AnchorCentre, AnchorCentre, Vector2.zero, new Vector2(640f, 58f), new Color(1f, 1f, 1f, 0f));
            bannerBackdrop.sprite = roundedSprite;
            bannerBackdrop.type = Image.Type.Sliced;
            bannerText = MakeText("Banner", bannerRoot.transform, AnchorCentre, AnchorCentre, Vector2.zero, new Vector2(620f, 44f), 27, TextAnchor.MiddleCenter);
            bannerText.fontStyle = FontStyle.Bold;
            bannerRoot.SetActive(false);

            hintRoot = MakeRect("HintRoot", root, AnchorCentre, AnchorCentre, new Vector2(0f, 96f), Vector2.zero).gameObject;
            hintGroup = hintRoot.AddComponent<CanvasGroup>();
            hintText = MakeText("Hint", hintRoot.transform, AnchorCentre, AnchorCentre, Vector2.zero, new Vector2(900f, 24f), 16, TextAnchor.MiddleCenter);
            hintText.color = TextDim;
            hintRoot.SetActive(false);
        }

        // ---- Rounded panel / track factories ----

        private RectTransform MakePanel(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2 size)
        {
            RectTransform rt = MakeRect(name, parent, anchor, pivot, anchoredPos, size);
            Image bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = roundedSprite;
            bg.type = Image.Type.Sliced;
            bg.color = PanelFill;
            bg.raycastTarget = false;
            Outline border = rt.gameObject.AddComponent<Outline>();
            border.effectColor = PanelBorder;
            border.effectDistance = new Vector2(1f, -1f);
            return rt;
        }

        private RectTransform MakeBarTrack(string name, RectTransform parent, Vector2 anchoredPos)
        {
            RectTransform rt = MakeRect(name, parent, AnchorTopLeft, AnchorTopLeft, anchoredPos, new Vector2(BarWidth, 8f));
            Image bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = roundedSprite;
            bg.type = Image.Type.Sliced;
            bg.color = BarTrack;
            return rt;
        }

        // ---- Procedural assets ----

        /// <summary>White rounded-rectangle sprite, sliced to any size at runtime.</summary>
        private static Sprite MakeRoundedSprite()
        {
            const int S = 64;
            const int radius = 14;
            Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "HUD rounded rect",
                wrapMode = TextureWrapMode.Clamp,
            };
            Color[] pixels = new Color[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = Mathf.Min(x, S - 1 - x) + 0.5f;
                    float dy = Mathf.Min(y, S - 1 - y) + 0.5f;
                    // Signed distance to the rounded-rect boundary.
                    float qx = radius - dx, qy = radius - dy;
                    float dist = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f))
                               - radius + Mathf.Min(Mathf.Max(qx, qy), 0f);
                    pixels[y * S + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - dist));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, S, S), new Vector2(0.5f, 0.5f), S, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        /// <summary>Solid white disc, used as the round clip for the attitude dial.</summary>
        private static Sprite MakeCircleSprite()
        {
            const int S = 128;
            Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "HUD circle",
                wrapMode = TextureWrapMode.Clamp,
            };
            Color[] pixels = new Color[S * S];
            float r = S * 0.5f;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r));
                    pixels[y * S + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(r - d));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, S, S), new Vector2(0.5f, 0.5f), S);
        }

        /// <summary>Fully transparent square, for bands that only carry a material texture.</summary>
        private static Sprite MakePlainSprite()
        {
            Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                name = "HUD plain",
                wrapMode = TextureWrapMode.Clamp,
            };
            Color[] pixels = new Color[16];
            for (int i = 0; i < 16; i++) pixels[i] = Color.clear;
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 4);
        }

        /// <summary>Sky-to-ground gradient for the attitude dial: pale horizon, deep zenith above, warm umber below.</summary>
        private static Texture2D MakeAttitudeTexture()
        {
            const int W = 4;
            const int H = 256;
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = "HUD attitude gradient",
                wrapMode = TextureWrapMode.Clamp,
            };
            Color zenith = new Color(0.16f, 0.34f, 0.58f);
            Color horizon = new Color(0.58f, 0.75f, 0.90f);
            Color groundTop = new Color(0.48f, 0.36f, 0.22f);
            Color groundBottom = new Color(0.20f, 0.15f, 0.10f);
            Color[] pixels = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float t = y / (float)(H - 1); // 0 at bottom
                Color c = t < 0.5f
                    ? Color.Lerp(groundBottom, groundTop, t * 2f)
                    : Color.Lerp(horizon, zenith, (t - 0.5f) * 2f);
                for (int x = 0; x < W; x++) pixels[y * W + x] = c;
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        // ---- Low-level factories ----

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
            return MakeText(objectName, parent, anchor, pivot, anchoredPos, size, fontSize, alignment, TextPrimary);
        }

        private Text MakeText(string objectName, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2 size, int fontSize, TextAnchor alignment, Color color)
        {
            RectTransform rt = MakeRect(objectName, parent, anchor, pivot, anchoredPos, size);
            Text text = rt.gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = true;
            text.raycastTarget = false;
            text.text = "";
            Shadow shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            shadow.effectDistance = new Vector2(1f, -1f);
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