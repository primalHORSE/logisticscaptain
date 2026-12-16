using System;
using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    public enum Medal { None, Bronze, Silver, Gold, Author }

    /// <summary>A point on the ground plane. World X and world Z.</summary>
    [Serializable]
    public class XZ
    {
        public float x;
        public float z;
        public XZ() { }
        public XZ(float x, float z) { this.x = x; this.z = z; }
        public Vector2 ToVector2() => new Vector2(x, z);
    }

    [Serializable]
    public class LevelTerrain
    {
        public float size = 3000f;              // metres, square, centred on the world origin
        public int heightResolution = 513;      // 2^n + 1
        public float maxHillHeight = 60f;       // peak relief in metres before flattening
        public int noiseSeed = 20260615;
        public int octaves = 5;
        public float baseFrequency = 0.00035f;
        public float persistence = 0.5f;
        public float ridgeBias = 0.15f;
        public float domainWarp = 0.3f;         // 0 = off; higher bends the ridges more
        public float ridgedMultifractal = 1f;   // 0 = off; 1 = full ridged-multifractal sharpness
        public int erosionIterations = 24;      // talus-weathering passes (0 = off)
        public float plateHeight = 30f;         // elevation of the start and finish pads
        public float plateRadius = 40f;         // fully flat radius around each pad
        public float plateBlendRadius = 110f;   // hills blend back in over this distance
        public float surroundWidth = 900f;      // how far the terrain runs past the map edge
        public float surroundHeight = 350f;     // mountain tops above the pads, in metres
        public float surroundBlend = 250f;      // how far the slopes start rising from the map edge
        public float valleyFloor = 35f;         // valley is levelled to this elevation; peaks rise above it (0 = natural noise floor)
        public float treeLine = 170f;           // above this elevation the forest thins out to nothing
        public bool solidTrees;                 // scattered trees have solid trunks: crash into the forest
        public List<TerrainMaskDef> masks = new List<TerrainMaskDef>(); // designer ridges, passes and valleys
        public float granite = 1f;              // granite outcrops: 0 = none, 1 = typical, 2 = crag country
        public float rangeBearing = 200f;       // compass bearing of the high range on the horizon
        public List<LakeDef> lakes = new List<LakeDef>();
    }

    /// <summary>A lake lying in the valley floor. Touching the water ends the run.</summary>
    [Serializable]
    public class LakeDef
    {
        public float x;
        public float z;
        public float radius = 120f;        // mean radius in metres; the shoreline wanders around it
        public float stretch = 1f;         // > 1 lengthens the lake along yawDeg
        public float yawDeg;
        public float depth = 6f;
    }

    /// <summary>
    /// A hand-placed feature that steers the procedural noise: a polyline in world
    /// X/Z that raises a ridge, carves a pass, or cuts a valley corridor.
    /// type: "ridge" | "pass" | "valley"; strength is a fraction of terrain.maxHillHeight.
    /// </summary>
    [Serializable]
    public class TerrainMaskDef
    {
        public string type = "ridge";
        public float widthMeters = 300f;   // full width of the affected band
        public float strength = 0.4f;      // 0..1+ — fraction of maxHillHeight added or removed
        public List<XZ> points = new List<XZ>();
    }

    [Serializable]
    public class LevelWind
    {
        public Vector3 baseWind = new Vector3(2.5f, 0f, 0f); // m/s
        public float gustAmount = 2.2f;
        public float turbulence = 0.15f;                      // 0 calm .. 1 storm
    }

    /// <summary>A ring the craft must fly through, in order.</summary>
    [Serializable]
    public class GateDef
    {
        public float x;
        public float z;
        public float altitude = 20f;   // ring centre, metres above the terrain at (x, z)
        public float radius = 12f;
        public float yawDeg;           // direction the ring faces (0 = +Z, 90 = +X)
    }

    /// <summary>
    /// Something the craft must not touch. Types:
    ///   "pylon"  vertical cylinder (radius, height)
    ///   "box"    oriented box (width along its local X, depth along its local Z, height)
    /// baseHeight lifts the shape above the terrain (a bridge, an overhead beam).
    /// Keep shapes at least ~3 m thick: collision is tested once per physics tick.
    /// </summary>
    [Serializable]
    public class ObstacleDef
    {
        public string type = "pylon";
        public float x;
        public float z;
        public float baseHeight;       // 0 = standing on the ground
        public float height = 40f;
        public float radius = 3f;      // pylon
        public float width = 10f;      // box, local X
        public float depth = 10f;      // box, local Z
        public float yawDeg;
    }

    /// <summary>
    /// Everything that defines a map: terrain, wind, start, finish, gates, obstacles,
    /// rules and medal times. Stored as JSON (see LEVELS.md). Everything that
    /// affects how the level plays goes into <see cref="GetContentHash"/>, so a ghost
    /// recorded on one version of a level is never replayed on a different one.
    /// </summary>
    [Serializable]
    public class LevelDefinition
    {
        public const int CurrentFormatVersion = 1;

        public int formatVersion = CurrentFormatVersion;
        public string id = "new-level";        // lowercase letters, digits, - and _ (used as a folder name)
        public string name = "Untitled";
        public string author = "";
        public string description = "";

        public LevelTerrain terrain = new LevelTerrain();
        public LevelWind wind = new LevelWind();

        public XZ start = new XZ(0f, 0f);
        public float startHeadingDeg;
        public XZ finish = new XZ(500f, 0f);
        public float finishRadius = 30f;       // the craft must come to rest within this distance of the finish

        public float timeLimit;                // seconds, 0 = none
        public float authorTime;               // medal times in seconds, 0 = not set
        public float goldTime;
        public float silverTime;
        public float bronzeTime;

        public List<GateDef> gates = new List<GateDef>();
        public List<ObstacleDef> obstacles = new List<ObstacleDef>();

        [NonSerialized] public string sourcePath;

        /// <summary>
        /// Start, gates and finish when the course is flown low, so scenery can keep off the
        /// line. Empty for levels without gates and for high courses.
        /// </summary>
        public List<Vector2> LowRoute()
        {
            var line = new List<Vector2>();
            if (gates == null || gates.Count == 0) return line;
            float lowest = float.MaxValue;
            foreach (GateDef g in gates) lowest = Mathf.Min(lowest, g.altitude - g.radius);
            if (lowest > 40f) return line;
            line.Add(start.ToVector2());
            foreach (GateDef g in gates) line.Add(new Vector2(g.x, g.z));
            line.Add(finish.ToVector2());
            return line;
        }

        public Medal MedalFor(float time)
        {
            if (authorTime > 0f && time <= authorTime) return Medal.Author;
            if (goldTime > 0f && time <= goldTime) return Medal.Gold;
            if (silverTime > 0f && time <= silverTime) return Medal.Silver;
            if (bronzeTime > 0f && time <= bronzeTime) return Medal.Bronze;
            return Medal.None;
        }

        /// <summary>Returns false with a reason when the file cannot be played.</summary>
        public bool Validate(out string problem)
        {
            problem = null;
            if (formatVersion > CurrentFormatVersion) { problem = "made with a newer game version"; return false; }
            if (string.IsNullOrEmpty(id)) { problem = "id is empty"; return false; }
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                if (!ok) { problem = "id may only contain a-z, 0-9, - and _"; return false; }
            }
            if (terrain == null || wind == null || start == null || finish == null) { problem = "missing section"; return false; }
            if (terrain.size < 500f || terrain.size > 16000f) { problem = "terrain.size must be 500..16000"; return false; }
            if (terrain.heightResolution < 65 || terrain.heightResolution > 2049) { problem = "terrain.heightResolution must be 65..2049"; return false; }
            float half = terrain.size * 0.5f;
            if (Mathf.Abs(start.x) > half || Mathf.Abs(start.z) > half || Mathf.Abs(finish.x) > half || Mathf.Abs(finish.z) > half)
            { problem = "start or finish is outside the terrain"; return false; }
            if (finishRadius < 5f) { problem = "finishRadius must be at least 5"; return false; }
            if (gates == null) gates = new List<GateDef>();
            if (obstacles == null) obstacles = new List<ObstacleDef>();
            foreach (GateDef g in gates)
                if (g == null || g.radius < 3f) { problem = "gate radius must be at least 3"; return false; }
            foreach (ObstacleDef o in obstacles)
            {
                if (o == null) { problem = "empty obstacle"; return false; }
                string t = (o.type ?? "").ToLowerInvariant();
                if (t != "pylon" && t != "box") { problem = "unknown obstacle type '" + o.type + "'"; return false; }
            }
            if (terrain.lakes == null) terrain.lakes = new List<LakeDef>();
            foreach (LakeDef l in terrain.lakes)
                if (l == null || l.radius < 10f || l.radius > 2000f) { problem = "lake radius must be 10..2000"; return false; }
            if (terrain.masks != null)
            {
                foreach (TerrainMaskDef m in terrain.masks)
                {
                    if (m == null || m.points == null || m.points.Count < 2) { problem = "terrain mask needs at least 2 points"; return false; }
                    string mt = (m.type ?? "").ToLowerInvariant();
                    if (mt != "ridge" && mt != "pass" && mt != "valley") { problem = "unknown mask type '" + m.type + "'"; return false; }
                    if (m.widthMeters < 10f) { problem = "mask widthMeters must be at least 10"; return false; }
                    if (m.strength < 0f || m.strength > 2f) { problem = "mask strength must be 0..2"; return false; }
                    foreach (XZ p in m.points)
                        if (p == null) { problem = "empty mask point"; return false; }
                }
            }
            return true;
        }

        /// <summary>
        /// Stable fingerprint of the gameplay-relevant content (not name, author,
        /// description or medal times). Ghosts store it and are only replayed on a match.
        /// </summary>
        public string GetContentHash()
        {
            LevelDefinition copy = JsonUtility.FromJson<LevelDefinition>(JsonUtility.ToJson(this));
            copy.name = "";
            copy.author = "";
            copy.description = "";
            copy.authorTime = copy.goldTime = copy.silverTime = copy.bronzeTime = 0f;
            string json = JsonUtility.ToJson(copy);

            unchecked
            {
                ulong h = 14695981039346656037UL; // FNV-1a, 64 bit
                for (int i = 0; i < json.Length; i++)
                {
                    h ^= json[i];
                    h *= 1099511628211UL;
                }
                return h.ToString("x16");
            }
        }
    }
}
