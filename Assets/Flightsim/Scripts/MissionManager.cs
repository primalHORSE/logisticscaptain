using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Runs a level: builds the world from a <see cref="LevelDefinition"/>, then judges
    /// the run, TrackMania style. Countdown on pad A, GO (the clock starts for you and
    /// every ghost at once), fly the gates in order, and come to rest on pad B. Each
    /// gate is a checkpoint you can respawn at while the clock keeps running. Finishing
    /// earns a medal and, if it is your best, records a ghost that races you next time.
    ///
    /// The race clock counts physics ticks, so timing, gate splits and ghost samples
    /// are exact and do not depend on the frame rate.
    /// </summary>
    [DefaultExecutionOrder(150)] // after the flight model has stepped
    public class MissionManager : MonoBehaviour
    {
        public enum MissionStatus { Countdown, InFlight, Crashed, Failed, Complete }

        public static MissionManager Instance { get; private set; }

        [Header("Look")]
        public float padRadius = 14f;
        public Color padColorStart = new Color(0.25f, 0.79f, 0.82f, 1f);
        public Color padColorDest = new Color(0.97f, 0.96f, 0.94f, 1f);

        [Header("Arrival")]
        [Tooltip("Seconds the craft must sit still on the finish pad before the run counts.")]
        public float settleTime = 1.5f;
        [Tooltip("Ground speed (m/s) below which the craft counts as stopped.")]
        public float settleSpeed = 0.5f;

        [Header("Start")]
        [Tooltip("Seconds for each of the 3 - 2 - 1 beats.")]
        public float countdownBeat = 0.6f;

        private const int MaxRivals = 4;
        private const float StandingRespawnWindow = 2f; // s: a second press within this stands you still

        private const string LastLevelKey = "lc_last_level";

        // ---- Level ----
        public IReadOnlyList<LevelDefinition> Levels => levels;
        public LevelDefinition Level { get; private set; }
        public int LevelIndex { get; private set; }
        public Transform startPad { get; private set; }
        public Transform destPad { get; private set; }
        public float StartHeadingDeg => Level != null ? Level.startHeadingDeg : 0f;
        public float arrivalRadius => Level != null ? Level.finishRadius : 30f;

        // ---- Run state ----
        public MissionStatus status { get; private set; } = MissionStatus.Countdown;
        public string failReason { get; private set; } = "";
        public float elapsed { get; private set; }
        /// <summary>3, 2, 1 during the countdown, then 0.</summary>
        public int countdownNumber { get; private set; }
        public int respawns { get; private set; }
        public bool CanRespawn => GatesPassed > 0 && (status == MissionStatus.InFlight || status == MissionStatus.Crashed);
        /// <summary>Race time of the frame being drawn (the craft is drawn between two ticks).</summary>
        public float RenderTime => Mathf.Max(0f, raceTicks * Time.fixedDeltaTime - Time.fixedDeltaTime + Mathf.Clamp(Time.time - Time.fixedTime, 0f, Time.fixedDeltaTime));
        public float finishTime { get; private set; }
        public Medal earnedMedal { get; private set; }
        public bool newPersonalBest { get; private set; }
        public float previousBest { get; private set; } = float.MaxValue;
        public bool ghostSaved { get; private set; }
        public float lastTouchdownSpeed { get; private set; }
        public bool lastLandingHard { get; private set; }

        // ---- Progress ----
        public int GateCount => gates.Count;
        public int GatesPassed { get; private set; }
        public Vector3 currentObjective { get; private set; }
        public string objectiveLabel { get; private set; } = "";
        public float distanceToObjective { get; private set; }  // horizontal, metres
        public float distanceToFinish { get; private set; }

        // ---- Records ----
        public float bestTimeSec { get; private set; } = float.MaxValue;   // your personal best on this level
        public IReadOnlyList<GhostRacer> Ghosts => ghostPlayer.Racers;
        /// <summary>The run your splits are measured against: your own best, else the fastest rival.</summary>
        public GhostData Reference { get; private set; }
        /// <summary>Live gap to the reference in seconds (+ = behind), valid while hasLiveGap.</summary>
        public float liveGap { get; private set; }
        public bool hasLiveGap { get; private set; }
        public bool hasSplit { get; private set; }
        public float splitDelta { get; private set; }   // seconds versus the reference at the last gate (+ = behind)
        public float splitAge { get; private set; }

        private readonly List<LevelDefinition> levels = new List<LevelDefinition>();
        private readonly List<GateMarker> gates = new List<GateMarker>();
        private readonly List<float> gateTimes = new List<float>();

        private FlightState state;
        private HelicopterFlightModel flightModel;
        private readonly GhostRecorder recorder = new GhostRecorder();
        private GhostPlayer ghostPlayer;
        private Transform levelRoot;
        private string runKey = "";
        private Vector3 prevCraftPos;
        private float settledFor;
        private float settleStart;
        private float countdownLeft;
        private int raceTicks;          // physics ticks since GO
        private bool clockRunning;
        private int gapCursor;
        private HelicopterFlightModel.Snapshot checkpoint;
        private float lastRespawnTime = float.NegativeInfinity;
        private bool ownGhostOnFile, ghostsStale;
        private long ghostFolderStamp;

        private void Awake()
        {
            Instance = this;
            FlightSettings.Load();
            ghostPlayer = GetComponent<GhostPlayer>();
            if (ghostPlayer == null) ghostPlayer = gameObject.AddComponent<GhostPlayer>();
        }

        private void Start()
        {
            state = FlightState.Instance;
            flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            if (state != null)
            {
                state.OnCrash += HandleCrash;
                state.OnLanded += HandleLanded;
            }

            levels.Clear();
            levels.AddRange(LevelStorage.LoadAll());
            LevelStorage.RefreshChangedBuiltIns(levels);
            string last = PlayerPrefs.GetString(LastLevelKey, "");
            int start = Mathf.Max(0, levels.FindIndex(l => l.id == last));
            LoadLevel(start);
        }

        private void OnDestroy()
        {
            if (state != null)
            {
                state.OnCrash -= HandleCrash;
                state.OnLanded -= HandleLanded;
            }
            ObstacleWorld.Clear();
            if (levelRoot != null) DestroyLevelRoot();
            if (Instance == this) Instance = null;
        }

        /// <summary>Destroys the current level. GameObject destruction does not
        /// collect the runtime-created materials, so they are released explicitly.</summary>
        private void DestroyLevelRoot()
        {
            var materials = new List<Material>();
            foreach (MeshFilter f in levelRoot.GetComponentsInChildren<MeshFilter>(true))
                if (f.sharedMesh != null && (f.sharedMesh.name == "Rock Wall" || f.sharedMesh.name == "Horseshoe" || f.sharedMesh.name == "pH emblem")) Destroy(f.sharedMesh);
            foreach (Renderer r in levelRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material m = r.sharedMaterial;
                if (m != null && !materials.Contains(m)) materials.Add(m);
            }
            Destroy(levelRoot.gameObject);
            // Release only materials created at runtime, never assets referenced from the project.
            foreach (Material m in materials)
                if (!MaterialIsAsset(m)) Destroy(m);
        }

#if UNITY_EDITOR
        private static bool MaterialIsAsset(Material m) => UnityEditor.AssetDatabase.Contains(m);
#else
        private static bool MaterialIsAsset(Material m) => false;
#endif

        // ============================= LEVEL LOADING =============================

        public void NextLevel() => LoadLevel(LevelIndex + 1);
        public void PreviousLevel() => LoadLevel(LevelIndex - 1);

        public void LoadLevel(int index)
        {
            if (levels.Count == 0) return;
            LevelIndex = ((index % levels.Count) + levels.Count) % levels.Count;
            Level = levels[LevelIndex];
            runKey = GhostStorage.RunKey(Level);
            PlayerPrefs.SetString(LastLevelKey, Level.id);
            bestTimeSec = GhostStorage.LoadBestTime(Level.id, runKey);

            BuildWorld();
            RefreshGhosts();
            Restart();
            Debug.Log($"[Mission] Loaded '{Level.name}' ({Level.id}), {gates.Count} gates, {ObstacleWorld.Count} obstacles.");
        }

        private void BuildWorld()
        {
            if (levelRoot != null) DestroyLevelRoot();
            levelRoot = new GameObject("Level_" + Level.id).transform;
            levelRoot.SetParent(transform, false);
            gates.Clear();

            WindSampler wind = WindSampler.Instance;
            if (wind != null)
            {
                wind.baseWind = Level.wind.baseWind;
                wind.gustAmount = Level.wind.gustAmount;
                wind.turbulence = Level.wind.turbulence;
            }

            TerrainGenerator generator = TerrainGenerator.Instance != null ? TerrainGenerator.Instance : FindFirstObjectByType<TerrainGenerator>();
            if (generator != null)
            {
                LevelTerrain t = Level.terrain;
                generator.terrainSize = t.size;
                generator.heightResolution = t.heightResolution;
                generator.maxHillHeight = t.maxHillHeight;
                generator.noiseSeed = t.noiseSeed;
                generator.octaves = t.octaves;
                generator.baseFrequency = t.baseFrequency;
                generator.persistence = t.persistence;
                generator.ridgeBias = t.ridgeBias;
                generator.domainWarp = t.domainWarp;
                generator.ridgedMultifractal = t.ridgedMultifractal;
                generator.erosionIterations = t.erosionIterations;
                generator.masks = t.masks ?? new List<TerrainMaskDef>();
                generator.plateHeight = t.plateHeight;
                generator.plateRadius = t.plateRadius;
                generator.plateBlendRadius = t.plateBlendRadius;
                generator.surroundWidth = t.surroundWidth;
                generator.surroundHeight = t.surroundHeight;
                generator.surroundBlend = t.surroundBlend;
                generator.valleyFloor = t.valleyFloor;
                generator.treeLine = t.treeLine;
                generator.granite = t.granite;
                generator.rangeBearing = t.rangeBearing;
                generator.lakes = t.lakes ?? new List<LakeDef>();
                generator.keepClear = Level.LowRoute();
                generator.originPlate = Level.start.ToVector2();
                generator.destPlate = Level.finish.ToVector2();
                generator.BuildTerrain();
            }

            startPad = LevelBuilder.CreatePad("StartPad", Level.start, Level.startHeadingDeg, padRadius, padColorStart, levelRoot);
            destPad = LevelBuilder.CreatePad("DestPad", Level.finish, ArrivalHeading(), padRadius, padColorDest, levelRoot);
            LevelBuilder.BuildObstacles(Level, levelRoot);
            for (int i = 0; i < Level.gates.Count; i++)
                gates.Add(LevelBuilder.CreateGate(Level.gates[i], i, levelRoot));

            LevelBuilder.SpawnScatter(Level);
        }

        /// <summary>Loads the ghosts the player wants to see and picks the run to compare with.</summary>
        public void RefreshGhosts()
        {
            if (Level == null) return;
            GhostMode mode = FlightSettings.Ghosts;
            GhostData own = GhostStorage.LoadPersonalBest(Level.id, runKey);
            List<GhostData> rivals = GhostStorage.LoadRivals(Level.id, runKey, MaxRivals);
            ownGhostOnFile = own != null;
            ghostFolderStamp = GhostStorage.FolderStamp(Level.id);
            if (own != null && own.finishTime < bestTimeSec) bestTimeSec = own.finishTime;

            bool ownIsFastest = own != null && (rivals.Count == 0 || own.finishTime <= rivals[0].finishTime);
            GhostData fastest = ownIsFastest ? own : (rivals.Count > 0 ? rivals[0] : null);
            // Splits still work with the ghosts hidden, as in TrackMania.
            Reference = mode == GhostMode.Fastest ? fastest : (own ?? fastest);
            gapCursor = 0;
            hasLiveGap = false;
            ghostsStale = false;

            switch (mode)
            {
                case GhostMode.Off: ghostPlayer.SetGhosts(null, null); break;
                case GhostMode.PersonalBest: ghostPlayer.SetGhosts(own, null); break;
                case GhostMode.Fastest:
                    if (ownIsFastest) ghostPlayer.SetGhosts(own, null);
                    else ghostPlayer.SetGhosts(null, rivals.Count > 0 ? rivals.GetRange(0, 1) : null);
                    break;
                default: ghostPlayer.SetGhosts(own, rivals); break;
            }
        }

        /// <summary>Picks up ghost files added or removed while the game is running.</summary>
        public void RefreshGhostsIfFolderChanged()
        {
            if (Level != null && GhostStorage.FolderStamp(Level.id) != ghostFolderStamp) RefreshGhosts();
        }

        public void CycleGhostMode()
        {
            FlightSettings.Ghosts = (GhostMode)(((int)FlightSettings.Ghosts + 1) % 4);
            FlightSettings.Save();
            RefreshGhosts();
        }

        /// <summary>Direction of travel onto the finish pad: from the last gate, or from the start.</summary>
        private float ArrivalHeading()
        {
            float fromX = Level.start.x, fromZ = Level.start.z;
            if (Level.gates.Count > 0)
            {
                GateDef last = Level.gates[Level.gates.Count - 1];
                fromX = last.x; fromZ = last.z;
            }
            return Mathf.Atan2(Level.finish.x - fromX, Level.finish.z - fromZ) * Mathf.Rad2Deg;
        }

        // ============================= RUN CONTROL =============================

        [ContextMenu("Restart Mission")]
        public void Restart()
        {
            if (Level == null) return;
            if (ghostsStale) RefreshGhosts();
            recorder.Cancel();
            status = MissionStatus.Countdown;
            countdownLeft = countdownBeat * 3f;
            countdownNumber = 3;
            raceTicks = 0;
            clockRunning = false;
            respawns = 0;
            lastRespawnTime = float.NegativeInfinity;
            gapCursor = 0;
            hasLiveGap = false;
            ghostSaved = false;
            failReason = "";
            elapsed = 0f;
            finishTime = 0f;
            settledFor = 0f;
            earnedMedal = Medal.None;
            newPersonalBest = false;
            lastTouchdownSpeed = 0f;
            lastLandingHard = false;
            hasSplit = false;
            splitAge = 0f;
            GatesPassed = 0;
            gateTimes.Clear();
            RefreshObjective();

            if (flightModel == null) flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            if (flightModel != null)
            {
                flightModel.Restart();
                flightModel.held = true;
            }
            if (state != null && state.craftRoot != null) prevCraftPos = state.craftRoot.position;
        }

        /// <summary>Back to the last checkpoint, clock still running. Press again at once to stand still there.</summary>
        public void Respawn()
        {
            if (!CanRespawn)
            {
                // Before the first gate the checkpoint is the start pad.
                if (status != MissionStatus.Countdown) Restart();
                return;
            }
            bool standing = elapsed - lastRespawnTime < StandingRespawnWindow;
            lastRespawnTime = standing ? float.NegativeInfinity : elapsed;
            respawns++;
            settledFor = 0f;
            flightModel.Respawn(checkpoint, standing, gates[GatesPassed - 1].Center);
            status = MissionStatus.InFlight;
            prevCraftPos = flightModel.SimPosition;
            if (Reference != null && GatesPassed <= Reference.gateTimes.Length)
                gapCursor = (int)(Reference.gateTimes[GatesPassed - 1] * Reference.sampleRate);
        }

        private void Update()
        {
            if (state == null || state.craftRoot == null || Level == null || destPad == null) return;
            if (hasSplit) splitAge += Time.deltaTime;

            Vector3 craft = state.craftRoot.position;
            distanceToFinish = HorizontalDistance(craft, destPad.position);
            distanceToObjective = HorizontalDistance(craft, currentObjective);
            // On the grid the ghosts would sit inside the player, so they appear as they pull away.
            ghostPlayer.Show(RenderTime, true, craft);
        }

        private void FixedUpdate()
        {
            if (state == null || flightModel == null || Level == null || destPad == null) return;
            float dt = Time.fixedDeltaTime;

            if (status == MissionStatus.Countdown)
            {
                countdownLeft -= dt;
                countdownNumber = Mathf.Clamp(Mathf.CeilToInt(countdownLeft / Mathf.Max(countdownBeat, 0.01f)), 0, 3);
                if (countdownLeft <= 0f) Go();
                return;
            }
            if (!clockRunning) return;

            raceTicks++;
            // After the finish (or a run that cannot go on) the clock only drives the ghosts.
            bool racing = status == MissionStatus.InFlight || (status == MissionStatus.Crashed && GatesPassed > 0);
            if (!racing) return;

            elapsed = raceTicks * dt;
            recorder.Tick(raceTicks, flightModel, state);
            if (Level.timeLimit > 0f && elapsed > Level.timeLimit)
            {
                Fail("TIME UP");
                return;
            }
            if (status == MissionStatus.InFlight) TickRun(flightModel.SimPosition, dt);
        }

        private void Go()
        {
            countdownNumber = 0;
            status = MissionStatus.InFlight;
            raceTicks = 0;
            clockRunning = true;
            flightModel.held = false;
            prevCraftPos = flightModel.SimPosition;
            recorder.Begin(Time.fixedDeltaTime);
            recorder.Tick(0, flightModel, state);
        }

        private void TickRun(Vector3 craft, float dt)
        {
            if (GatesPassed < gates.Count && gates[GatesPassed].Crossed(prevCraftPos, craft, out float fraction))
                PassGate(elapsed - dt + fraction * dt);
            prevCraftPos = craft;

            if (Reference != null)
            {
                float there = Reference.TimeNear(craft, ref gapCursor);
                hasLiveGap = there >= 0f && elapsed > 2f;
                liveGap = elapsed - there;
            }

            bool resting = state.grounded && !state.crashed
                        && HorizontalDistance(craft, destPad.position) <= Level.finishRadius
                        && state.groundSpeed < settleSpeed;
            if (resting && GatesPassed >= gates.Count)
            {
                if (settledFor <= 0f) settleStart = elapsed; // the moment the craft came to rest
                settledFor += dt;
                if (settledFor >= settleTime) Complete(settleStart);
            }
            else
            {
                settledFor = 0f;
            }
        }

        private void PassGate(float time)
        {
            int index = GatesPassed;
            gateTimes.Add(time);
            GatesPassed++;
            checkpoint = flightModel.Capture();
            lastRespawnTime = float.NegativeInfinity;

            if (Reference != null && index < Reference.gateTimes.Length)
            {
                splitDelta = time - Reference.gateTimes[index];
                hasSplit = true;
                splitAge = 0f;
            }
            RefreshObjective();
        }

        private void RefreshObjective()
        {
            for (int i = 0; i < gates.Count; i++)
                gates[i].SetState(i < GatesPassed ? GateState.Passed : (i == GatesPassed ? GateState.Next : GateState.Pending));

            if (GatesPassed < gates.Count)
            {
                currentObjective = gates[GatesPassed].Center;
                objectiveLabel = "GATE " + (GatesPassed + 1) + "/" + gates.Count;
            }
            else
            {
                currentObjective = destPad != null ? destPad.position : Vector3.zero;
                objectiveLabel = "LAND";
            }
        }

        private void Complete(float time)
        {
            status = MissionStatus.Complete;
            finishTime = time;
            earnedMedal = Level.MedalFor(time);

            previousBest = bestTimeSec;
            newPersonalBest = time < bestTimeSec;
            if (newPersonalBest)
            {
                bestTimeSec = time;
                GhostStorage.SaveBestTime(Level.id, runKey, time);
            }
            // Also keep the run when the best time has no ghost behind it (file lost or deleted).
            if (newPersonalBest || !ownGhostOnFile)
            {
                GhostData data = recorder.Finish(Level.id, runKey, GhostStorage.PlayerName, time, gateTimes, respawns);
                ghostSaved = GhostStorage.SavePersonalBest(data);
                ownGhostOnFile |= ghostSaved;
                ghostsStale = ghostSaved; // raced from the next attempt; this one keeps its opponents
            }
            else
            {
                recorder.Cancel();
            }
            Debug.Log($"[Mission] '{Level.name}' complete in {time:F2} s, medal {earnedMedal}{(newPersonalBest ? ", new personal best" : "")}.");
        }

        private void Fail(string reason)
        {
            status = MissionStatus.Failed;
            failReason = reason;
            recorder.Cancel();
        }

        private void HandleLanded(float closingSpeed)
        {
            lastTouchdownSpeed = closingSpeed;
            lastLandingHard = state != null && closingSpeed > state.config.landingMaxSinkSpeed;
        }

        private void HandleCrash(float severity)
        {
            if (status != MissionStatus.InFlight) return;
            // With a checkpoint behind you the run is still alive: the clock and the recording go on.
            status = MissionStatus.Crashed;
            if (GatesPassed == 0) recorder.Cancel();
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        [ContextMenu("Rewrite Built-in Level Files")]
        private void RewriteBuiltIns()
        {
            LevelStorage.RewriteBuiltIns();
            Debug.Log("[Mission] Built-in levels rewritten to " + LevelStorage.LevelsFolder);
        }
    }
}
