using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// The in-flight overlay, built in code from a 1280x720 reference.
    ///  - race clock, checkpoint count and live gap (bottom centre)
    ///  - records: medals, your best and every ghost, ranked (top left)
    ///  - next objective (top centre)
    ///  - flight instruments laid out like the WARDOGS helicopter HUD (bottom right):
    ///    a centre-sprung collective bar, roll dial, pitch scale, speed and altitude,
    ///    and a light for each flight assist
    ///  - countdown, checkpoint splits, warnings and the finish card (centre)
    ///  - a name tag over each ghost
    /// </summary>
    public class HUD : MonoBehaviour
    {
        public static HUD Instance { get; private set; }

        public bool showHelp;

        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f), TopLeft = new Vector2(0f, 1f), TopRight = new Vector2(1f, 1f),
            BottomRight = new Vector2(1f, 0f), TopCentre = new Vector2(0.5f, 1f), BottomCentre = new Vector2(0.5f, 0f), Centre = new Vector2(0.5f, 0.5f);

        private const float CollectiveTravel = 56f; // px from neutral to either end of the bar
        private const float PitchTravel = 56f;      // px for PitchRange degrees
        private const float PitchRange = 45f;

        private FlightState state;
        private MissionManager mission;
        private FlightControls controls;
        private Camera cam;
        private readonly StringBuilder sb = new StringBuilder(512);

        private RectTransform root;
        private CanvasGroup group;
        private bool hidden;

        private Text clockText, checkpointText, gapText;
        private Text recordsTitle, recordsText;
        private Text navLabel, navDistance, navArrow;
        private Text speedText, altitudeText, engineText;
        private RectTransform collectiveFill, rollBar, pitchArrow, limitLow, limitHigh;
        private Image collectiveFillImage;
        private Image[] assistLights;
        private Text[] assistLabels;
        private Text countdownText, splitText, warningText, hintText;
        private RectTransform cyclicRing, cyclicDot;
        private RectTransform finishCard, finishRibbon;
        private Text finishTitle, finishTime, finishDetail;
        private Text helpText, helpActions;
        private GameObject helpPanel;
        private KeyLayout helpLayout = (KeyLayout)(-1);
        private readonly List<Text> tags = new List<Text>();
        private float recordsRefresh;

        private void Awake()
        {
            Instance = this;
            FlightSettings.Load();
            Build();
        }

        private void Start()
        {
            state = FlightState.Instance != null ? FlightState.Instance : FindFirstObjectByType<FlightState>();
            mission = MissionManager.Instance != null ? MissionManager.Instance : FindFirstObjectByType<MissionManager>();
            controls = FindFirstObjectByType<FlightControls>();
            cam = Camera.main;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            bool menu = PauseMenu.MenuOpen;
            group.alpha = Mathf.MoveTowards(group.alpha, hidden || menu ? 0f : 1f, Time.unscaledDeltaTime * 8f);

            Keyboard kb = Keyboard.current;
            if (kb != null && !menu)
            {
                if (kb.hKey.wasPressedThisFrame) showHelp = !showHelp;
                if (kb.uKey.wasPressedThisFrame) hidden = !hidden;
            }
            if (helpPanel.activeSelf != showHelp) helpPanel.SetActive(showHelp);
            if (showHelp && helpLayout != FlightSettings.Layout) WriteHelp();

            if (state == null) return;
            UpdateInstruments();
            if (mission == null || mission.Level == null) return;
            UpdateClock();
            UpdateNavigation();
            UpdateRecords();
            UpdateCentre();
            UpdateFinish();
            UpdateTags();
        }

        // ============================= FLIGHT INSTRUMENTS =============================

        private void UpdateInstruments()
        {
            HelicopterConfig cfg = state.config;

            float c = state.collectiveInput;
            collectiveFill.pivot = new Vector2(0.5f, c >= 0f ? 0f : 1f);
            collectiveFill.sizeDelta = new Vector2(collectiveFill.sizeDelta.x, Mathf.Abs(c) * CollectiveTravel);
            collectiveFillImage.color = state.lowRotorRpm ? Brand.Behind : (c >= 0f ? Brand.Turquoise : Brand.Wood);

            rollBar.localRotation = Quaternion.Euler(0f, 0f, -state.rollDeg);
            pitchArrow.anchoredPosition = new Vector2(pitchArrow.anchoredPosition.x,
                Mathf.Clamp(state.pitchDeg / PitchRange, -1f, 1f) * PitchTravel);
            float limit = cfg.envelopePitchDeg / PitchRange * PitchTravel;
            limitLow.anchoredPosition = new Vector2(limitLow.anchoredPosition.x, -limit);
            limitHigh.anchoredPosition = new Vector2(limitHigh.anchoredPosition.x, limit);
            if (limitLow.gameObject.activeSelf != state.envelope)
            {
                limitLow.gameObject.SetActive(state.envelope);
                limitHigh.gameObject.SetActive(state.envelope);
            }

            speedText.text = (state.groundSpeed * 3.6f).ToString("0");
            altitudeText.text = Dim("ALT AGL ") + state.altitudeAGL.ToString("0") + " m\n"
                              + Dim("ALT ASL ") + state.altitudeMSL.ToString("0") + " m\n"
                              + Dim("CLIMB ") + state.verticalSpeed.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " m/s";
            engineText.text = state.engineOn
                ? Dim("ROTOR ") + (state.rotorRPMFraction * 100f).ToString("0") + "%   " + Dim("FUEL ") + (100f * state.fuelKg / cfg.fuelCapacityKg).ToString("0") + "%"
                : "<color=#" + Brand.Hex(Brand.Behind) + ">ENGINE OFF (K)</color>";

            SetLight(0, state.stability);
            SetLight(1, state.autoHover);
            SetLight(2, state.envelope);
            SetLight(3, state.turnCoordination);

            bool pip = FlightSettings.MouseControl && controls != null && !ChaseCamera.FreeLook;
            if (cyclicRing.gameObject.activeSelf != pip) cyclicRing.gameObject.SetActive(pip);
            if (pip) cyclicDot.anchoredPosition = new Vector2(controls.cyclicRoll, controls.cyclicPitch) * 20f;
        }

        private void SetLight(int i, bool on)
        {
            assistLights[i].color = on ? Brand.Turquoise : Brand.Track;
            assistLabels[i].color = on ? Brand.NearBlack : Brand.TextDim;
        }

        private static string Dim(string s) => "<color=#" + Brand.Hex(Brand.TextDim) + ">" + s + "</color>";

        // ============================= RACE =============================

        private void UpdateClock()
        {
            bool complete = mission.status == MissionManager.MissionStatus.Complete;
            float t = complete ? mission.finishTime
                    : mission.status == MissionManager.MissionStatus.InFlight ? Mathf.Max(mission.elapsed, mission.RenderTime) : mission.elapsed;
            clockText.text = Brand.FormatTime(t);
            clockText.color = complete ? Brand.Turquoise : Brand.Eggshell;

            sb.Length = 0;
            if (mission.GateCount > 0) sb.Append("CP ").Append(mission.GatesPassed).Append(" / ").Append(mission.GateCount);
            else sb.Append("NO CHECKPOINTS");
            if (mission.respawns > 0) sb.Append("     RESPAWNS ").Append(mission.respawns);
            checkpointText.text = sb.ToString();

            bool gap = mission.hasLiveGap && mission.status == MissionManager.MissionStatus.InFlight;
            if (gap)
            {
                float g = Mathf.Round(mission.liveGap * 10f) / 10f;
                if (g == 0f) g = 0f; // no "-0.0"
                gapText.text = (g < 0f ? "-" : "+") + Mathf.Abs(g).ToString("0.0", CultureInfo.InvariantCulture);
                gapText.color = g <= 0f ? Brand.Ahead : Brand.Behind;
            }
            else gapText.text = "";
        }

        private void UpdateNavigation()
        {
            Vector3 to = mission.currentObjective - state.craftRoot.position;
            float bearing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float rel = Mathf.DeltaAngle(state.headingDeg, bearing);
            navArrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -rel);
            float d = mission.distanceToObjective;
            navDistance.text = d >= 1000f ? (d / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km" : d.ToString("0") + " m";
            navLabel.text = mission.objectiveLabel;
        }

        private struct Row { public float time; public string name; public Color color; public bool strong; }
        private readonly List<Row> rows = new List<Row>();

        private void UpdateRecords()
        {
            recordsRefresh -= Time.unscaledDeltaTime;
            if (recordsRefresh > 0f) return;
            recordsRefresh = 0.25f;

            LevelDefinition l = mission.Level;
            recordsTitle.text = l.name.ToUpperInvariant();

            rows.Clear();
            AddMedal(Medal.Author, l.authorTime);
            AddMedal(Medal.Gold, l.goldTime);
            AddMedal(Medal.Silver, l.silverTime);
            AddMedal(Medal.Bronze, l.bronzeTime);
            if (mission.bestTimeSec < float.MaxValue)
                rows.Add(new Row { time = mission.bestTimeSec, name = "YOUR BEST", color = Brand.GhostColor(true, 0), strong = true });
            foreach (GhostRacer g in mission.Ghosts)
                if (!g.IsOwn) rows.Add(new Row { time = g.Data.finishTime, name = g.Data.playerName, color = g.Color, strong = true });
            rows.Sort((a, b) => a.time.CompareTo(b.time));

            sb.Length = 0;
            foreach (Row r in rows)
            {
                sb.Append("<color=#").Append(Brand.Hex(r.color)).Append(">●</color>  ");
                if (r.strong) sb.Append("<b>");
                sb.Append(Brand.FormatTime(r.time)).Append("   ").Append(r.name);
                if (r.strong) sb.Append("</b>");
                sb.Append('\n');
            }
            sb.Append(Dim("GHOSTS (G)  ")).Append(GhostModeName(FlightSettings.Ghosts));
            recordsText.text = sb.ToString();
            var panel = (RectTransform)recordsText.rectTransform.parent;
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, 62f + (rows.Count + 1) * 18f);
        }

        private void AddMedal(Medal medal, float time)
        {
            if (time > 0f) rows.Add(new Row { time = time, name = medal.ToString(), color = Brand.MedalColor(medal) });
        }

        public static string GhostModeName(GhostMode mode)
        {
            switch (mode)
            {
                case GhostMode.Off: return "Off";
                case GhostMode.PersonalBest: return "Your best";
                case GhostMode.Fastest: return "Fastest";
                default: return "All";
            }
        }

        private void UpdateCentre()
        {
            MissionManager.MissionStatus status = mission.status;
            countdownText.text = status == MissionManager.MissionStatus.Countdown && mission.countdownNumber > 0
                ? mission.countdownNumber.ToString()
                : status == MissionManager.MissionStatus.InFlight && mission.elapsed < 0.8f ? "GO" : "";

            if (mission.hasSplit && mission.splitAge < 3f)
            {
                Color c = mission.splitDelta <= 0f ? Brand.Ahead : Brand.Behind;
                c.a = Mathf.Clamp01(3f - mission.splitAge);
                splitText.text = Brand.FormatDelta(mission.splitDelta);
                splitText.color = c;
            }
            else splitText.text = "";

            string warning = "", hint = "";
            Color color = Brand.Behind;
            string again = mission.CanRespawn ? "ENTER  Last checkpoint     R  Restart" : "R  Restart";
            if (status == MissionManager.MissionStatus.Crashed)
            {
                warning = string.IsNullOrEmpty(state.crashReason) ? "CRASHED" : "CRASHED: " + state.crashReason;
                hint = again;
            }
            else if (status == MissionManager.MissionStatus.Failed) { warning = mission.failReason; hint = "R  Restart"; }
            else if (status == MissionManager.MissionStatus.Complete) { }
            else if (state.inAutorotation) { warning = "ENGINE OUT"; hint = "Collective down, keep your speed, flare near the ground"; }
            else if (state.lowRotorRpm) { warning = "LOW ROTOR RPM"; hint = "Ease off the collective"; }
            else if (state.vrsIntensity > 0.4f) { warning = "SINKING IN YOUR OWN DOWNWASH"; color = Brand.Warning; hint = "Fly forward to get out of it"; }
            else if (state.AllAssistsOff) { warning = "FLIGHT ASSIST OFF"; color = Brand.Warning; }
            else if (status == MissionManager.MissionStatus.InFlight && state.grounded && mission.elapsed > 3f)
            {
                if (mission.GatesPassed < mission.GateCount) hint = "Fly the remaining gates, then land on the finish pad";
                else if (mission.distanceToFinish > mission.arrivalRadius) hint = "This is not the finish pad";
            }
            warningText.text = warning;
            warningText.color = color;
            hintText.text = hint;
        }

        private void UpdateFinish()
        {
            bool show = mission.status == MissionManager.MissionStatus.Complete;
            if (finishCard.gameObject.activeSelf != show) finishCard.gameObject.SetActive(show);
            if (!show) return;

            Medal medal = mission.earnedMedal;
            finishRibbon.GetComponent<Image>().color = Brand.MedalColor(medal);
            finishTitle.text = medal == Medal.None ? "FINISH" : medal.ToString().ToUpperInvariant() + " MEDAL";
            finishTitle.color = medal == Medal.None ? Brand.Eggshell : Brand.MedalColor(medal);
            finishTime.text = Brand.FormatTime(mission.finishTime);

            sb.Length = 0;
            if (mission.newPersonalBest)
            {
                sb.Append("<b><color=#").Append(Brand.Hex(Brand.Turquoise)).Append(">NEW PERSONAL BEST</color></b>");
                if (mission.previousBest < float.MaxValue) sb.Append("   ").Append(Brand.FormatDelta(mission.finishTime - mission.previousBest));
                sb.Append('\n');
            }
            else sb.Append("Your best ").Append(Brand.FormatTime(mission.bestTimeSec)).Append("   ")
                   .Append(Brand.FormatDelta(mission.finishTime - mission.bestTimeSec)).Append('\n');

            Medal next = NextMedal(mission.Level, mission.finishTime, out float target);
            if (next != Medal.None)
                sb.Append(next).Append(" medal at ").Append(Brand.FormatTime(target)).Append("   ")
                  .Append(Brand.FormatDelta(mission.finishTime - target)).Append('\n');
            if (mission.ghostSaved) sb.Append("Ghost saved. It races you from the next start.\n");
            else if (mission.newPersonalBest) sb.Append("The ghost could not be saved. See the log.\n");
            if (mission.lastLandingHard) sb.Append("Hard landing, ").Append(mission.lastTouchdownSpeed.ToString("0.0", CultureInfo.InvariantCulture)).Append(" m/s\n");
            sb.Append('\n').Append(Dim("R")).Append("  Improve     ").Append(Dim("N")).Append("  Next level");
            finishDetail.text = sb.ToString();
        }

        /// <summary>The next better medal than the one this time earns.</summary>
        private static Medal NextMedal(LevelDefinition l, float time, out float target)
        {
            if (l.bronzeTime > 0f && time > l.bronzeTime) { target = l.bronzeTime; return Medal.Bronze; }
            if (l.silverTime > 0f && time > l.silverTime) { target = l.silverTime; return Medal.Silver; }
            if (l.goldTime > 0f && time > l.goldTime) { target = l.goldTime; return Medal.Gold; }
            if (l.authorTime > 0f && time > l.authorTime) { target = l.authorTime; return Medal.Author; }
            target = 0f;
            return Medal.None;
        }

        private void UpdateTags()
        {
            if (cam == null) cam = Camera.main;
            IReadOnlyList<GhostRacer> ghosts = mission.Ghosts;
            while (tags.Count < ghosts.Count)
                tags.Add(UiKit.Shadowed(UiKit.Text("GhostTag", root, BottomLeft, Vector2.zero, new Vector2(200f, 20f), 13, TextAnchor.MiddleCenter, Color.white, true)));

            for (int i = 0; i < tags.Count; i++)
            {
                bool show = i < ghosts.Count && ghosts[i].Visible && cam != null && mission.status != MissionManager.MissionStatus.Complete;
                Vector3 screen = show ? cam.WorldToScreenPoint(ghosts[i].Position + Vector3.up * 3.2f) : Vector3.zero;
                show &= screen.z > 0f;
                if (tags[i].gameObject.activeSelf != show) tags[i].gameObject.SetActive(show);
                if (!show) continue;
                float scale = Mathf.Max(root.lossyScale.x, 1e-4f);
                tags[i].rectTransform.pivot = Centre;
                tags[i].rectTransform.anchoredPosition = new Vector2(screen.x, screen.y) / scale;
                tags[i].text = ghosts[i].IsOwn ? "YOUR BEST" : ghosts[i].Data.playerName;
                tags[i].color = ghosts[i].Color;
            }
        }

        // ============================= CONSTRUCTION =============================

        private void Build()
        {
            root = UiKit.Canvas("HUD Canvas", transform, 100, false);
            group = root.gameObject.AddComponent<CanvasGroup>();

            // ---- Records ----
            RectTransform records = UiKit.Panel("Records", root, TopLeft, new Vector2(16f, -16f), new Vector2(236f, 150f), Brand.Panel);
            UiKit.Emblem(records, TopLeft, new Vector2(8f, -6f), 42f, Brand.Turquoise);
            UiKit.Text("Brand", records, TopLeft, new Vector2(54f, -10f), new Vector2(170f, 14f), 11, TextAnchor.MiddleLeft, Brand.TextDim).text = Brand.Name;
            recordsTitle = UiKit.Text("Level", records, TopLeft, new Vector2(54f, -25f), new Vector2(170f, 20f), 15, TextAnchor.MiddleLeft, Brand.Eggshell, true);
            recordsText = UiKit.Text("Rows", records, TopLeft, new Vector2(14f, -54f), new Vector2(210f, 90f), 13, TextAnchor.UpperLeft, Brand.Eggshell);
            recordsText.lineSpacing = 1.18f;

            // ---- Objective ----
            RectTransform nav = UiKit.Panel("Objective", root, TopCentre, new Vector2(0f, -16f), new Vector2(250f, 38f), Brand.Panel);
            navLabel = UiKit.Text("Label", nav, TopLeft, new Vector2(14f, -10f), new Vector2(100f, 18f), 13, TextAnchor.MiddleLeft, Brand.TextDim, true);
            navDistance = UiKit.Text("Distance", nav, TopRight, new Vector2(-46f, -10f), new Vector2(90f, 18f), 17, TextAnchor.MiddleRight, Brand.Eggshell, true);
            navArrow = UiKit.Text("Arrow", nav, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(20f, 20f), 16, TextAnchor.MiddleCenter, Brand.Turquoise, true);
            navArrow.text = "▲";
            navArrow.rectTransform.pivot = Centre;
            navArrow.rectTransform.anchoredPosition = new Vector2(-22f, 0f);

            // ---- Race clock ----
            RectTransform clock = UiKit.Panel("Clock", root, BottomCentre, new Vector2(0f, 16f), new Vector2(250f, 74f), Brand.Panel);
            clockText = UiKit.Text("Time", clock, TopCentre, new Vector2(0f, -8f), new Vector2(240f, 40f), 36, TextAnchor.MiddleCenter, Brand.Eggshell, true);
            checkpointText = UiKit.Text("Checkpoints", clock, BottomCentre, new Vector2(0f, 9f), new Vector2(240f, 14f), 12, TextAnchor.MiddleCenter, Brand.TextDim);
            gapText = UiKit.Shadowed(UiKit.Text("Gap", root, BottomCentre, new Vector2(0f, 96f), new Vector2(200f, 24f), 20, TextAnchor.MiddleCenter, Brand.Ahead, true));

            BuildInstruments();

            // ---- Centre ----
            countdownText = UiKit.Shadowed(UiKit.Text("Countdown", root, Centre, new Vector2(0f, 120f), new Vector2(300f, 130f), 110, TextAnchor.MiddleCenter, Brand.Turquoise, true));
            splitText = UiKit.Shadowed(UiKit.Text("Split", root, Centre, new Vector2(0f, 190f), new Vector2(300f, 50f), 40, TextAnchor.MiddleCenter, Brand.Ahead, true));
            warningText = UiKit.Shadowed(UiKit.Text("Warning", root, Centre, new Vector2(0f, 142f), new Vector2(800f, 34f), 26, TextAnchor.MiddleCenter, Brand.Behind, true));
            hintText = UiKit.Shadowed(UiKit.Text("Hint", root, Centre, new Vector2(0f, 112f), new Vector2(900f, 22f), 16, TextAnchor.MiddleCenter, Brand.Eggshell));

            cyclicRing = UiKit.Rect("Cyclic", root, Centre, Vector2.zero, new Vector2(48f, 48f));
            for (int i = 0; i < 4; i++)
            {
                Vector2 dir = i == 0 ? Vector2.up : i == 1 ? Vector2.right : i == 2 ? Vector2.down : Vector2.left;
                UiKit.Image("Tick", cyclicRing, Centre, dir * 24f, i % 2 == 0 ? new Vector2(1.5f, 7f) : new Vector2(7f, 1.5f), new Color(0.97f, 0.96f, 0.94f, 0.55f));
            }
            cyclicDot = UiKit.Image("Dot", cyclicRing, Centre, Vector2.zero, new Vector2(6f, 6f), Brand.Turquoise, UiKit.Circle).rectTransform;

            // ---- Finish card ----
            finishCard = UiKit.Panel("Finish", root, Centre, new Vector2(0f, 60f), new Vector2(400f, 236f), Brand.PanelSolid);
            finishRibbon = UiKit.Image("Ribbon", finishCard, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(5f, 204f), Brand.Turquoise).rectTransform;
            UiKit.Emblem(finishCard, TopRight, new Vector2(-14f, -14f), 84f, Brand.Turquoise);
            finishTitle = UiKit.Text("Title", finishCard, TopLeft, new Vector2(34f, -18f), new Vector2(260f, 20f), 16, TextAnchor.MiddleLeft, Brand.Eggshell, true);
            finishTime = UiKit.Text("Time", finishCard, TopLeft, new Vector2(34f, -42f), new Vector2(260f, 54f), 48, TextAnchor.MiddleLeft, Brand.Eggshell, true);
            finishDetail = UiKit.Text("Detail", finishCard, TopLeft, new Vector2(34f, -108f), new Vector2(340f, 110f), 14, TextAnchor.UpperLeft, Brand.Eggshell);
            finishDetail.lineSpacing = 1.15f;
            finishCard.gameObject.SetActive(false);

            // ---- Help ----
            RectTransform help = UiKit.Panel("Help", root, BottomLeft, new Vector2(16f, 16f), new Vector2(262f, 326f), Brand.Panel);
            helpPanel = help.gameObject;
            helpText = UiKit.Text("Keys", help, TopLeft, new Vector2(14f, -12f), new Vector2(90f, 300f), 12, TextAnchor.UpperLeft, Brand.Eggshell, true);
            helpActions = UiKit.Text("Actions", help, TopLeft, new Vector2(108f, -12f), new Vector2(142f, 300f), 12, TextAnchor.UpperLeft, Brand.TextDim);
            helpText.lineSpacing = helpActions.lineSpacing = 1.2f;
        }

        private void BuildInstruments()
        {
            RectTransform p = UiKit.Panel("Instruments", root, BottomRight, new Vector2(-16f, 16f), new Vector2(344f, 186f), Brand.Panel);

            // Collective: neutral in the middle, up climbs, down sinks.
            Vector2 left = new Vector2(0f, 1f);
            RectTransform col = UiKit.Rect("Collective", p, left, new Vector2(18f, -16f), new Vector2(14f, CollectiveTravel * 2f));
            UiKit.Image("Track", col, Centre, Vector2.zero, new Vector2(12f, CollectiveTravel * 2f), Brand.Track);
            collectiveFillImage = UiKit.Image("Fill", col, Centre, Vector2.zero, new Vector2(12f, 0f), Brand.Turquoise);
            collectiveFill = collectiveFillImage.rectTransform;
            UiKit.Image("Neutral", col, Centre, Vector2.zero, new Vector2(22f, 2f), Brand.Eggshell);

            // Roll: the bar is the horizon against a fixed craft symbol.
            RectTransform dial = UiKit.Rect("Roll", p, left, new Vector2(48f, -16f), new Vector2(112f, 112f));
            UiKit.Image("Face", dial, Centre, Vector2.zero, new Vector2(112f, 112f), Brand.Track, UiKit.Circle);
            for (int i = -2; i <= 2; i++)
            {
                float a = i * 30f;
                RectTransform tick = UiKit.Image("Mark", dial, Centre, Quaternion.Euler(0f, 0f, -a) * Vector3.up * 50f, new Vector2(2f, i == 0 ? 10f : 6f), Brand.TextDim).rectTransform;
                tick.localRotation = Quaternion.Euler(0f, 0f, -a);
            }
            UiKit.Image("Horizon", dial, Centre, Vector2.zero, new Vector2(84f, 1f), Brand.TextDim);
            rollBar = UiKit.Rect("Craft", dial, Centre, Vector2.zero, new Vector2(80f, 80f));
            UiKit.Image("Skids", rollBar, Centre, Vector2.zero, new Vector2(64f, 4f), Brand.Turquoise);
            UiKit.Image("Mast", rollBar, Centre, new Vector2(0f, 8f), new Vector2(4f, 16f), Brand.Turquoise);
            UiKit.Image("Pointer", rollBar, Centre, new Vector2(0f, 38f), new Vector2(3f, 12f), Brand.Eggshell);

            // Pitch: arrow on a scale, nose down at the bottom, notches at the envelope limit.
            RectTransform pitch = UiKit.Rect("Pitch", p, left, new Vector2(172f, -16f), new Vector2(24f, PitchTravel * 2f));
            UiKit.Image("Track", pitch, Centre, new Vector2(-6f, 0f), new Vector2(2f, PitchTravel * 2f), Brand.Track);
            UiKit.Image("Level", pitch, Centre, new Vector2(-6f, 0f), new Vector2(12f, 2f), Brand.Eggshell);
            limitLow = UiKit.Image("LimitLow", pitch, Centre, new Vector2(-6f, 0f), new Vector2(12f, 2f), Brand.Wood).rectTransform;
            limitHigh = UiKit.Image("LimitHigh", pitch, Centre, new Vector2(-6f, 0f), new Vector2(12f, 2f), Brand.Wood).rectTransform;
            Text arrow = UiKit.Text("Arrow", pitch, Centre, new Vector2(8f, 0f), new Vector2(14f, 14f), 13, TextAnchor.MiddleCenter, Brand.Turquoise);
            arrow.text = "◀";
            pitchArrow = arrow.rectTransform;

            speedText = UiKit.Text("Speed", p, TopRight, new Vector2(-50f, -12f), new Vector2(90f, 44f), 40, TextAnchor.MiddleRight, Brand.Eggshell, true);
            UiKit.Text("Unit", p, TopRight, new Vector2(-14f, -32f), new Vector2(34f, 16f), 12, TextAnchor.MiddleRight, Brand.TextDim).text = "km/h";
            altitudeText = UiKit.Text("Altitude", p, TopRight, new Vector2(-14f, -64f), new Vector2(130f, 50f), 12, TextAnchor.UpperRight, Brand.Eggshell);
            altitudeText.lineSpacing = 1.15f;
            engineText = UiKit.Text("Engine", p, TopRight, new Vector2(-14f, -116f), new Vector2(150f, 14f), 11, TextAnchor.MiddleRight, Brand.Eggshell);

            string[] names = { "STABILITY", "HOVER", "LIMITS", "TURN" };
            assistLights = new Image[4];
            assistLabels = new Text[4];
            for (int i = 0; i < 4; i++)
            {
                assistLights[i] = UiKit.Image("Assist", p, BottomLeft, new Vector2(14f + i * 80f, 14f), new Vector2(76f, 20f), Brand.Turquoise, UiKit.Rounded);
                assistLabels[i] = UiKit.Text("Name", assistLights[i].transform, Centre, Vector2.zero, new Vector2(76f, 20f), 10, TextAnchor.MiddleCenter, Brand.NearBlack, true);
                assistLabels[i].text = names[i];
            }
        }

        private void WriteHelp()
        {
            helpLayout = FlightSettings.Layout;
            bool pilot = helpLayout == KeyLayout.MousePilot;
            string[,] rows =
            {
                { pilot ? "W / S" : "Shift / Ctrl", "Climb / sink" },
                { pilot ? "Up / Down" : "W / S", "Nose down / up" },
                { pilot ? "Left / Right" : "A / D", "Roll" },
                { pilot ? "A / D" : "Q / E", "Turn" },
                { "Mouse", "Pitch and roll" },
                { "Left Alt", "Look around" },
                { "C", "Camera" },
                { "Z", "Flight assist off / on" },
                { "T", "Auto-Hover" },
                { "8", "Turn Coordination" },
                { "K", "Engine" },
                { "", "" },
                { "Enter", "Last checkpoint" },
                { "R", "Restart" },
                { "G", "Ghosts" },
                { "N / B", "Next / previous level" },
                { "Esc", "Menu and settings" },
                { "H / U", "Hide help / all" },
            };
            string keys = "", actions = "";
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                keys += rows[i, 0] + "\n";
                actions += rows[i, 1] + "\n";
            }
            helpText.text = keys;
            helpActions.text = actions;
        }
    }
}
