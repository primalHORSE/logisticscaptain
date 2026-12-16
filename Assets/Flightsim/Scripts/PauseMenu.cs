using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// The pause menu: Esc opens a full-screen overlay that freezes the flight,
    /// with resume, restart, a level list with personal bests, quick settings
    /// (SAS, yaw assist, graphics quality) and quit. Styled to match the HUD:
    /// dark glass panels, rounded corners, dim labels with bright values.
    /// Everything is built in code; no prefabs or external assets.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        public static PauseMenu Instance { get; private set; }

        public bool IsOpen { get; private set; }

        // Palette shared with the HUD.
        private static readonly Color Scrim = new Color(0.01f, 0.015f, 0.025f, 0.66f);
        private static readonly Color PanelFill = new Color(0.043f, 0.055f, 0.078f, 0.94f);
        private static readonly Color PanelBorder = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color TextPrimary = new Color(0.925f, 0.945f, 0.965f, 1f);
        private static readonly Color TextDim = new Color(0.60f, 0.65f, 0.71f, 1f);
        private static readonly Color Teal = new Color(0.30f, 0.82f, 0.72f);
        private static readonly Color Amber = new Color(1f, 0.72f, 0.20f);
        private static readonly Color Red = new Color(0.95f, 0.33f, 0.28f);
        private static readonly Color HoverFill = new Color(0.16f, 0.35f, 0.33f, 0.85f);
        private static readonly Color IdleFill = new Color(1f, 1f, 1f, 0.06f);

        private Canvas canvas;
        private RectTransform root;
        private Text titleText;
        private Text subtitleText;
        private Text statusText;
        private RectTransform levelList;
        private Text sasValue, yawValue, qualityValue;
        private bool wasPaused;
        private float closeGraceUntil;

        private void Awake()
        {
            Instance = this;
            BuildUI();
            SetOpen(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame))
            {
                // A short grace period stops one long press from reopening instantly.
                if (Time.unscaledTime < closeGraceUntil) return;
                if (IsOpen) Close();
                else Open();
            }
        }

        // ============================= OPEN / CLOSE =============================

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            SetOpen(true);
            wasPaused = Time.timeScale > 0f;
            Time.timeScale = 0f;
            Refresh();
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            SetOpen(false);
            Time.timeScale = wasPaused ? 1f : 0f;
            closeGraceUntil = Time.unscaledTime + 0.25f;
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        private void SetOpen(bool open)
        {
            if (root != null) root.gameObject.SetActive(open);
        }

        // ============================= ACTIONS =============================

        private void Resume() => Close();

        private void RestartLevel()
        {
            Time.timeScale = wasPaused ? 1f : 0f; // the flight model expects real time
            IsOpen = false;
            SetOpen(false);
            closeGraceUntil = Time.unscaledTime + 0.25f;
            if (MissionManager.Instance != null) MissionManager.Instance.Restart();
            else FindFirstObjectByType<HelicopterFlightModel>()?.Restart();
        }

        private void SelectLevel(int index)
        {
            Time.timeScale = 1f;
            wasPaused = false;
            IsOpen = false;
            SetOpen(false);
            closeGraceUntil = Time.unscaledTime + 0.25f;
            if (MissionManager.Instance != null) MissionManager.Instance.LoadLevel(index);
        }

        private void CycleSas()
        {
            var model = FindFirstObjectByType<HelicopterFlightModel>();
            if (model != null) model.ToggleSasMode();
            RefreshSettings();
        }

        private void CycleSasOff()
        {
            var model = FindFirstObjectByType<HelicopterFlightModel>();
            if (model == null) return;
            if (model.sasMode != HelicopterFlightModel.SasMode.Off) model.ToggleSasMode();
            RefreshSettings();
        }

        private void ToggleYawAssist()
        {
            FindFirstObjectByType<HelicopterFlightModel>()?.ToggleYawAssist();
            RefreshSettings();
        }

        private void CycleQuality()
        {
            int next = (QualitySettings.globalTextureMipmapLimit + 1) % 2; // 0 = full, 1 = half res
            QualitySettings.globalTextureMipmapLimit = next;
            QualitySettings.shadows = next == 0 ? ShadowQuality.All : ShadowQuality.HardOnly;
            RefreshSettings();
        }

        private void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ============================= REFRESH =============================

        private void Refresh()
        {
            MissionManager m = MissionManager.Instance;
            if (m != null)
            {
                titleText.text = m.Level != null ? m.Level.name.ToUpperInvariant() : "PAUSED";
                subtitleText.text = "PAUSED";
                statusText.text = m.status == MissionManager.MissionStatus.InFlight
                    ? "RUN IN PROGRESS — THE CLOCK IS STOPPED WHILE THIS MENU IS OPEN"
                    : m.status.ToString().ToUpperInvariant();
                RebuildLevelList(m);
            }
            RefreshSettings();
        }

        private void RefreshSettings()
        {
            var model = FindFirstObjectByType<HelicopterFlightModel>();
            var state = FlightState.Instance;
            bool sasOff = model != null && model.sasMode == HelicopterFlightModel.SasMode.Off;
            bool yaw = state == null || state.yawAssist;

            sasValue.text = state == null ? "—" : state.sasModeName + (sasOff ? "  (Y)" : "  (T)");
            sasValue.color = sasOff ? Amber : Teal;
            yawValue.text = yaw ? "ON" : "OFF  (8)";
            yawValue.color = yaw ? Teal : Amber;
            qualityValue.text = QualitySettings.globalTextureMipmapLimit == 0 ? "FULL" : "PERFORMANCE";
        }

        private void RebuildLevelList(MissionManager m)
        {
            foreach (Transform child in levelList) Destroy(child.gameObject);

            var names = new List<string>();
            for (int i = 0; i < m.Levels.Count; i++)
            {
                LevelDefinition l = m.Levels[i];
                float best = PlayerPrefs.HasKey("lc_best_" + l.id + "_" + l.GetContentHash())
                    ? PlayerPrefs.GetFloat("lc_best_" + l.id + "_" + l.GetContentHash())
                    : float.MaxValue;
                names.Add(best == float.MaxValue
                    ? "—"
                    : float.IsFinite(best) ? FormatTime(best) : "—");
            }

            for (int i = 0; i < m.Levels.Count; i++)
            {
                int index = i;
                bool current = i == m.LevelIndex;
                RectTransform row = MakeRow("Level" + i, names[i], current);
                Button b = row.gameObject.AddComponent<Button>();
                b.targetGraphic = row.GetComponent<Image>();
                b.onClick.AddListener(() => SelectLevel(index));
                b.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            }
        }

        private static string FormatTime(float t)
        {
            int m = Mathf.FloorToInt(t / 60f);
            float s = t - m * 60f;
            return m + ":" + s.ToString("00.0");
        }

        // ============================= UI CONSTRUCTION =============================

        private void BuildUI()
        {
            var canvasGo = new GameObject("Pause Canvas");
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200; // above the HUD
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            canvasGo.AddComponent<GraphicRaycaster>();

            root = canvasGo.transform as RectTransform;

            // Scrim behind the panel.
            Image scrim = AddImage("Scrim", root, AnchorCentre(0.5f), AnchorCentre(0.5f), Vector2.zero, Vector2.zero, Scrim);
            scrim.raycastTarget = true; // eat clicks meant for the HUD

            RectTransform panel = MakePanel("Panel", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(760f, 560f));

            MakeLabel("Title", panel, new Vector2(0f, 232f), new Vector2(700f, 34f), 26, TextAnchor.MiddleCenter, TextPrimary, FontStyle.Bold);
            titleText = panel.Find("Title").GetComponent<Text>();
            MakeLabel("Subtitle", panel, new Vector2(0f, 200f), new Vector2(700f, 20f), 13, TextAnchor.MiddleCenter, Amber, FontStyle.Normal);
            subtitleText = panel.Find("Subtitle").GetComponent<Text>();
            MakeLabel("Status", panel, new Vector2(0f, 176f), new Vector2(700f, 18f), 12, TextAnchor.MiddleCenter, TextDim, FontStyle.Normal);
            statusText = panel.Find("Status").GetComponent<Text>();

            // ---- Left column: actions ----
            MakeSectionLabel("MISSION", panel, new Vector2(-185f, 142f));
            AddButton("Resume", panel, new Vector2(-185f, 108f), "RESUME", Teal, Resume);
            AddButton("Restart", panel, new Vector2(-185f, 62f), "RESTART LEVEL   (R)", TextPrimary, RestartLevel);
            AddButton("Quit", panel, new Vector2(-185f, 16f), "QUIT TO DESKTOP", Red, QuitGame);

            MakeSectionLabel("SETTINGS", panel, new Vector2(-185f, -40f));
            sasValue = AddToggleRow("SasRow", panel, new Vector2(-185f, -74f), "STABILITY", "SAS", CycleSas);
            yawValue = AddToggleRow("YawRow", panel, new Vector2(-185f, -112f), "YAW ASSIST", "YAW", ToggleYawAssist);
            qualityValue = AddToggleRow("QualityRow", panel, new Vector2(-185f, -150f), "GRAPHICS", "QUALITY", CycleQuality);
            AddButton("SasOffBtn", panel, new Vector2(-185f, -196f), "SAS OFF   (Y)", Amber, CycleSasOff);

            // ---- Right column: level list ----
            MakeSectionLabel("LEVELS", panel, new Vector2(160f, 142f));
            levelList = new GameObject("LevelList", typeof(RectTransform)).GetComponent<RectTransform>();
            levelList.SetParent(panel, false);
            levelList.anchorMin = levelList.anchorMax = new Vector2(0.5f, 0.5f);
            levelList.anchoredPosition = new Vector2(160f, 40f);
            levelList.sizeDelta = new Vector2(380f, 240f);
            var vl = levelList.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.spacing = 6f;
            vl.childForceExpandHeight = false;
            var fit = levelList.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Footer hint.
            MakeLabel("Hint", panel, new Vector2(0f, -252f), new Vector2(700f, 18f), 12,
                TextAnchor.MiddleCenter, TextDim, FontStyle.Normal).text =
                "ESC RESUME  ·  N / B CHANGE LEVEL  ·  H HELP";
        }

        private RectTransform MakeSectionLabel(string text, RectTransform parent, Vector2 pos)
        {
            Text t = MakeLabel(text + "Label", parent, pos, new Vector2(300f, 16f), 12, TextAnchor.MiddleLeft, TextDim, FontStyle.Bold);
            t.text = text;
            return t.rectTransform;
        }

        private Text MakeLabel(string name, RectTransform parent, Vector2 pos, Vector2 size, int fontSize,
            TextAnchor anchor, Color color, FontStyle style)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.font = HUD.SharedFont;
            t.fontSize = fontSize;
            t.alignment = anchor;
            t.color = color;
            t.fontStyle = style;
            t.raycastTarget = false;
            return t;
        }

        private Button AddButton(string name, RectTransform parent, Vector2 pos, string label, Color accent, UnityEngine.Events.UnityAction onClick)
        {
            RectTransform rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(330f, 38f);

            Image bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = HUD.SharedRoundedSprite;
            bg.type = Image.Type.Sliced;
            bg.color = IdleFill;

            Button b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = bg;
            ColorBlock cb = b.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.85f, 1f, 0.97f);
            cb.pressedColor = new Color(0.7f, 0.85f, 0.82f);
            b.colors = cb;
            b.onClick.AddListener(onClick);

            Text t = MakeLabel(name + "Text", rt, Vector2.zero, new Vector2(300f, 24f), 15, TextAnchor.MiddleCenter, accent, FontStyle.Bold);
            t.text = label;
            t.transform.SetParent(rt, false);
            return b;
        }

        /// <summary>Label on the left, interactive value on the right; returns the value Text.</summary>
        private Text AddToggleRow(string name, RectTransform parent, Vector2 pos, string caption, string valueText,
            UnityEngine.Events.UnityAction onClick)
        {
            GameObject row = new GameObject(name, typeof(RectTransform));
            RectTransform rt = row.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(330f, 30f);

            Text cap = MakeLabel(name + "Cap", rt, new Vector2(-80f, 0f), new Vector2(160f, 24f), 13, TextAnchor.MiddleLeft, TextDim, FontStyle.Bold);
            cap.text = caption;

            RectTransform val = new GameObject(name + "Val", typeof(RectTransform)).GetComponent<RectTransform>();
            val.SetParent(rt, false);
            val.anchorMin = val.anchorMax = new Vector2(0.5f, 0.5f);
            val.anchoredPosition = new Vector2(95f, 0f);
            val.sizeDelta = new Vector2(130f, 28f);
            Image vbg = val.gameObject.AddComponent<Image>();
            vbg.sprite = HUD.SharedRoundedSprite;
            vbg.type = Image.Type.Sliced;
            vbg.color = IdleFill;
            Button b = val.gameObject.AddComponent<Button>();
            b.targetGraphic = vbg;
            b.onClick.AddListener(onClick);
            Text vt = MakeLabel(name + "ValText", val, Vector2.zero, new Vector2(120f, 22f), 13, TextAnchor.MiddleCenter, Teal, FontStyle.Bold);
            vt.text = valueText;
            return vt;
        }

        private RectTransform MakeRow(string name, string best, bool current)
        {
            RectTransform rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(levelList, false);

            Image bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = HUD.SharedRoundedSprite;
            bg.type = Image.Type.Sliced;
            bg.color = current ? HoverFill : IdleFill;

            LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 34f;
            le.preferredHeight = 34f;

            Text t = MakeLabel(name + "Text", rt, new Vector2(14f, 0f), new Vector2(350f, 26f), 14,
                TextAnchor.MiddleLeft, current ? TextPrimary : TextDim, FontStyle.Bold);
            t.text = (current ? "▸  " : "     ") + best;
            return rt;
        }

        private Image AddImage(string name, RectTransform parent, Vector2 anchor, Vector2 pivot,
            Vector2 pos, Vector2 size, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = color;
            return img;
        }

        private RectTransform MakePanel(string name, RectTransform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = HUD.SharedRoundedSprite;
            bg.type = Image.Type.Sliced;
            bg.color = PanelFill;
            Outline border = go.AddComponent<Outline>();
            border.effectColor = PanelBorder;
            border.effectDistance = new Vector2(1f, -1f);
            return rt;
        }

        private static Vector2 AnchorCentre(float v) => new Vector2(v, v);
    }
}