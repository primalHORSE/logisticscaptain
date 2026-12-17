using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// Esc (or P) freezes the flight and opens this menu: resume, restart, level list
    /// with medals and best times, and the flight settings. Built in code.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        public static PauseMenu Instance { get; private set; }
        public static bool MenuOpen => Instance != null && Instance.IsOpen;

        public bool IsOpen { get; private set; }

        private static readonly Vector2 TopLeft = new Vector2(0f, 1f), TopRight = new Vector2(1f, 1f), Centre = new Vector2(0.5f, 0.5f);

        private const float SettingsX = 296f, LevelsX = 636f;

        private RectTransform root, panel, levelList;
        private Text statusText;
        private readonly System.Collections.Generic.List<System.Action> refreshers = new System.Collections.Generic.List<System.Action>();
        private float settingY;

        private void Awake()
        {
            Instance = this;
            FlightSettings.Load();
            Build();
            root.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (IsOpen) Time.timeScale = 1f;
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame)
            {
                if (IsOpen) Close();
                else Open();
            }
            else if (IsOpen)
            {
                if (kb.rKey.wasPressedThisFrame) RestartLevel();
                else if (kb.nKey.wasPressedThisFrame) ChangeLevel(1);
                else if (kb.bKey.wasPressedThisFrame) ChangeLevel(-1);
            }
        }

        // ============================= ACTIONS =============================

        public void Open()
        {
            if (IsOpen) return;
            EnsureEventSystem();
            IsOpen = true;
            Time.timeScale = 0f;
            root.gameObject.SetActive(true);
            Refresh();
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Time.timeScale = 1f;
            root.gameObject.SetActive(false);
            if (MissionManager.Instance != null) MissionManager.Instance.RefreshGhostsIfFolderChanged();
        }

        /// <summary>Buttons need an EventSystem, and the scene does not contain one.</summary>
        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindFirstObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }

        private void RestartLevel()
        {
            Close();
            if (MissionManager.Instance != null) MissionManager.Instance.Restart();
        }

        private void ChangeLevel(int step)
        {
            if (MissionManager.Instance != null) SelectLevel(MissionManager.Instance.LevelIndex + step);
        }

        private void SelectLevel(int index)
        {
            Close();
            if (MissionManager.Instance != null) MissionManager.Instance.LoadLevel(index);
        }

        private void OpenGhostFolder()
        {
            MissionManager m = MissionManager.Instance;
            if (m == null || m.Level == null) return;
            string folder = GhostStorage.LevelFolder(m.Level.id);
            Directory.CreateDirectory(folder);
            Application.OpenURL(new System.Uri(folder).AbsoluteUri);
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
            foreach (System.Action refresh in refreshers) refresh();
            MissionManager m = MissionManager.Instance;
            if (m == null || m.Level == null) return;
            statusText.text = m.Level.name + (m.status == MissionManager.MissionStatus.InFlight ? "   Run paused at " + Brand.FormatTime(m.elapsed) : "");
            RebuildLevelList(m);
        }

        private void RebuildLevelList(MissionManager m)
        {
            for (int i = levelList.childCount - 1; i >= 0; i--) Destroy(levelList.GetChild(i).gameObject);

            const float rowHeight = 44f;
            int visible = Mathf.Min(m.Levels.Count, 9);
            int first = Mathf.Clamp(m.LevelIndex - visible / 2, 0, m.Levels.Count - visible); // long lists scroll with N / B
            for (int k = 0; k < visible; k++)
            {
                int index = first + k;
                LevelDefinition l = m.Levels[index];
                float best = GhostStorage.LoadBestTime(l.id, GhostStorage.RunKey(l));
                bool done = best < float.MaxValue;
                bool current = index == m.LevelIndex;

                Button b = MakeButton("Level" + index, levelList, new Vector2(0f, -k * rowHeight), new Vector2(304f, 38f), () => SelectLevel(index));
                b.GetComponent<Image>().color = current ? new Color(Brand.Turquoise.r, Brand.Turquoise.g, Brand.Turquoise.b, 0.28f) : Brand.Track;
                Medal medal = done ? l.MedalFor(best) : Medal.None;
                UiKit.Image("Medal", b.transform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(12f, 12f),
                    medal == Medal.None ? Brand.Track : Brand.MedalColor(medal), UiKit.Circle);
                UiKit.Text("Name", b.transform, new Vector2(0f, 0.5f), new Vector2(34f, 0f), new Vector2(180f, 20f), 14, TextAnchor.MiddleLeft, Brand.Eggshell, true).text = l.name;
                UiKit.Text("Best", b.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(90f, 20f), 14, TextAnchor.MiddleRight,
                    done ? Brand.Eggshell : Brand.TextDim).text = done ? Brand.FormatTime(best) : "No time";
            }
        }

        // ============================= CONSTRUCTION =============================

        private void Build()
        {
            root = UiKit.Canvas("Pause Canvas", transform, 200, true);
            Image scrim = UiKit.Image("Scrim", root, Centre, Vector2.zero, Vector2.zero, new Color(0.03f, 0.03f, 0.03f, 0.62f));
            UiKit.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true; // eat clicks meant for the game

            panel = UiKit.Panel("Panel", root, Centre, Vector2.zero, new Vector2(964f, 600f), Brand.PanelSolid);

            // ---- Left: brand and actions ----
            UiKit.Emblem(panel, TopLeft, new Vector2(40f, -24f), 176f, Brand.Turquoise);
            UiKit.Text("Brand", panel, TopLeft, new Vector2(24f, -206f), new Vector2(232f, 18f), 14, TextAnchor.MiddleLeft, Brand.TextDim).text = Brand.Name;
            UiKit.Text("Game", panel, TopLeft, new Vector2(24f, -226f), new Vector2(232f, 26f), 22, TextAnchor.MiddleLeft, Brand.Eggshell, true).text = "Logistics Captain";
            statusText = UiKit.Text("Status", panel, TopLeft, new Vector2(24f, -256f), new Vector2(240f, 34f), 12, TextAnchor.UpperLeft, Brand.TextDim);
            statusText.horizontalOverflow = HorizontalWrapMode.Wrap;

            Action("Resume", -308f, Close, true);
            Action("Restart", -356f, RestartLevel);
            Action("Open ghost folder", -404f, OpenGhostFolder);
            Action("Quit to desktop", -452f, QuitGame);
            UiKit.Text("Share", panel, TopLeft, new Vector2(24f, -504f), new Vector2(236f, 60f), 12, TextAnchor.UpperLeft, Brand.TextDim).text =
                "To race a friend, put their .ghost\nfile in the ghost folder for this\nlevel. It joins when you resume.";

            // ---- Middle: settings ----
            Heading("Controls", SettingsX, -26f);
            settingY = -54f;
            Setting("Key layout", () => FlightSettings.Layout == KeyLayout.MousePilot ? "Mouse pilot" : "Standard",
                () => FlightSettings.Layout = FlightSettings.Layout == KeyLayout.Standard ? KeyLayout.MousePilot : KeyLayout.Standard);
            Toggle("Mouse control", () => FlightSettings.MouseControl, v => FlightSettings.MouseControl = v);
            Setting("Swipe left / right", () => FlightSettings.MouseSwipeYaw ? "Yaw" : "Roll", () => FlightSettings.MouseSwipeYaw = !FlightSettings.MouseSwipeYaw);
            Toggle("Invert Y axis", () => FlightSettings.InvertY, v => FlightSettings.InvertY = v);
            Setting("Sensitivity", () => Percent(FlightSettings.MouseSensitivity), () => FlightSettings.MouseSensitivity = Step(FlightSettings.MouseSensitivity, 0.1f));
            Setting("Axis isolation", () => Percent(FlightSettings.AxisIsolation), () => FlightSettings.AxisIsolation = Step(FlightSettings.AxisIsolation, 0f));

            settingY -= 16f;
            Heading("Flight assists", SettingsX, settingY);
            settingY -= 28f;
            Toggle("Stability Assist", () => FlightSettings.StabilityAssist, v => FlightSettings.StabilityAssist = v);
            Toggle("Auto-Hover Assist", () => FlightSettings.AutoHoverAssist, v => FlightSettings.AutoHoverAssist = v);
            Toggle("Envelope Limits", () => FlightSettings.EnvelopeLimits, v => FlightSettings.EnvelopeLimits = v);
            Toggle("Turn Coordination", () => FlightSettings.TurnCoordination, v => FlightSettings.TurnCoordination = v);

            settingY -= 16f;
            Heading("Race and display", SettingsX, settingY);
            settingY -= 28f;
            Setting("Ghosts", () => HUD.GhostModeName(FlightSettings.Ghosts), () =>
            {
                if (MissionManager.Instance != null) MissionManager.Instance.CycleGhostMode();
            });
            Setting("Textures", () => QualitySettings.globalTextureMipmapLimit == 0 ? "Full" : "Half",
                () => QualitySettings.globalTextureMipmapLimit = 1 - Mathf.Min(1, QualitySettings.globalTextureMipmapLimit));

            // ---- Right: levels ----
            Heading("Levels", LevelsX, -26f);
            levelList = UiKit.Rect("LevelList", panel, TopLeft, new Vector2(LevelsX, -58f), new Vector2(304f, 440f));
            UiKit.Text("Keys", panel, new Vector2(1f, 0f), new Vector2(-24f, 18f), new Vector2(304f, 16f), 12, TextAnchor.MiddleRight, Brand.TextDim).text =
                "Esc  Resume     R  Restart     N / B  Level";
        }

        private static string Percent(float v) => Mathf.RoundToInt(v * 100f) + "%";
        private static float Step(float v, float min) => v > 0.95f ? min : Mathf.Min(1f, Mathf.Round(v * 10f + 1f) / 10f);

        private void Heading(string text, float x, float y)
            => UiKit.Text("Heading", panel, TopLeft, new Vector2(x, y), new Vector2(300f, 20f), 15, TextAnchor.MiddleLeft, Brand.Turquoise, true).text = text;

        private void Action(string label, float y, UnityEngine.Events.UnityAction onClick, bool primary = false)
        {
            Button b = MakeButton(label, panel, new Vector2(24f, y), new Vector2(232f, 40f), onClick);
            if (primary) b.GetComponent<Image>().color = Brand.Turquoise;
            UiKit.Text("Label", b.transform, new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(200f, 22f), 15, TextAnchor.MiddleLeft,
                primary ? Brand.NearBlack : Brand.Eggshell, true).text = label;
        }

        private void Toggle(string label, System.Func<bool> get, System.Action<bool> set)
            => Setting(label, () => get() ? "On" : "Off", () => set(!get()));

        private void Setting(string label, System.Func<string> value, System.Action change)
        {
            UiKit.Text(label, panel, TopLeft, new Vector2(SettingsX, settingY), new Vector2(170f, 28f), 13, TextAnchor.MiddleLeft, Brand.Eggshell).text = label;
            Button b = MakeButton(label + " Value", panel, new Vector2(SettingsX + 178f, settingY), new Vector2(122f, 28f), null);
            Text t = UiKit.Text("Value", b.transform, Centre, Vector2.zero, new Vector2(116f, 22f), 13, TextAnchor.MiddleCenter, Brand.Eggshell, true);
            System.Action refresh = () =>
            {
                t.text = value();
                t.color = t.text == "Off" ? Brand.TextDim : Brand.Eggshell;
            };
            refreshers.Add(refresh);
            b.onClick.AddListener(() =>
            {
                change();
                FlightSettings.Save();
                refresh();
            });
            settingY -= 33f;
        }

        private static Button MakeButton(string name, Transform parent, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            Image bg = UiKit.Image(name, parent, TopLeft, pos, size, Brand.Track, UiKit.Rounded);
            bg.raycastTarget = true;
            Button b = bg.gameObject.AddComponent<Button>();
            b.targetGraphic = bg;
            ColorBlock colors = b.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0.85f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = new Color(1f, 1f, 1f, 0.85f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.colorMultiplier = 1.15f;
            colors.fadeDuration = 0.05f;
            b.colors = colors;
            if (onClick != null) b.onClick.AddListener(onClick);
            return b;
        }
    }
}
