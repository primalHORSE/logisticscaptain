using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>One recorded instant of a flight.</summary>
    public struct GhostSample
    {
        public Vector3 pos;
        public Quaternion rot;
        public float rotor;       // rotor RPM fraction, for the spinning blades
        public float diskPitch;   // degrees
        public float diskRoll;
    }

    /// <summary>
    /// A recorded run: who flew which level, how fast, the gate split times and a
    /// fixed-rate pose track. This is the unit that gets shared between players.
    ///
    /// File format (little endian, .ghost), version 2:
    ///   int32  magic 'LCGH'      int32  format version
    ///   string levelId           string levelHash (see GhostStorage.RunKey)
    ///   string playerName        float  finishTime (s)       int64 recordedAtTicks (UTC)
    ///   float  sampleRate (Hz)   int32  gateCount, float[gateCount] gate times (s)
    ///   int32  respawns (version 2 and later)
    ///   int32  sampleCount, then per sample:
    ///          float x y z, float qx qy qz qw, float rotorFraction, float diskPitchDeg, float diskRollDeg
    /// Strings use BinaryWriter's length-prefixed UTF-8.
    /// </summary>
    public class GhostData
    {
        public const int Magic = 0x4847434C; // "LCGH"
        public const int FormatVersion = 2;

        /// <summary>A jump longer than this between two samples is a respawn, not flight.</summary>
        private const float TeleportMetres = 12f;

        public string levelId = "";
        public string levelHash = "";
        public string playerName = "";
        public float finishTime;
        public long recordedAtTicks;
        public float sampleRate = 25f;
        public int respawns;
        public float[] gateTimes = new float[0];
        public GhostSample[] samples = new GhostSample[0];

        public void Write(BinaryWriter w)
        {
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write(levelId ?? "");
            w.Write(levelHash ?? "");
            w.Write(playerName ?? "");
            w.Write(finishTime);
            w.Write(recordedAtTicks);
            w.Write(sampleRate);
            w.Write(gateTimes.Length);
            for (int i = 0; i < gateTimes.Length; i++) w.Write(gateTimes[i]);
            w.Write(respawns);
            w.Write(samples.Length);
            for (int i = 0; i < samples.Length; i++)
            {
                GhostSample s = samples[i];
                w.Write(s.pos.x); w.Write(s.pos.y); w.Write(s.pos.z);
                w.Write(s.rot.x); w.Write(s.rot.y); w.Write(s.rot.z); w.Write(s.rot.w);
                w.Write(s.rotor); w.Write(s.diskPitch); w.Write(s.diskRoll);
            }
        }

        /// <summary>Reads a ghost. With headerOnly the sample track is skipped (samples stays empty).</summary>
        public static GhostData Read(BinaryReader r, bool headerOnly)
        {
            if (r.ReadInt32() != Magic) throw new InvalidDataException("not a ghost file");
            int version = r.ReadInt32();
            if (version < 1 || version > FormatVersion) throw new InvalidDataException("unsupported ghost version " + version);

            var d = new GhostData();
            d.levelId = r.ReadString();
            d.levelHash = r.ReadString();
            d.playerName = r.ReadString();
            d.finishTime = r.ReadSingle();
            d.recordedAtTicks = r.ReadInt64();
            d.sampleRate = r.ReadSingle();

            int gateCount = r.ReadInt32();
            if (gateCount < 0 || gateCount > 1000) throw new InvalidDataException("bad gate count");
            d.gateTimes = new float[gateCount];
            for (int i = 0; i < gateCount; i++) d.gateTimes[i] = r.ReadSingle();

            if (version >= 2) d.respawns = r.ReadInt32();
            int count = r.ReadInt32();
            if (count < 0 || count > 2_000_000) throw new InvalidDataException("bad sample count");
            if (d.sampleRate < 1f || d.sampleRate > 240f) throw new InvalidDataException("bad sample rate");
            if (!float.IsFinite(d.finishTime) || d.finishTime <= 0f) throw new InvalidDataException("bad finish time");
            if (headerOnly) return d;

            d.samples = new GhostSample[count];
            for (int i = 0; i < count; i++)
            {
                var s = new GhostSample();
                s.pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                s.rot = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                s.rotor = r.ReadSingle();
                s.diskPitch = r.ReadSingle();
                s.diskRoll = r.ReadSingle();
                if (!float.IsFinite(s.pos.sqrMagnitude) || !float.IsFinite(s.rot.x + s.rot.y + s.rot.z + s.rot.w))
                    throw new InvalidDataException("bad sample " + i);
                d.samples[i] = s;
            }
            return d;
        }

        /// <summary>Pose at run time t seconds, interpolated; clamps to the first / last sample.</summary>
        public GhostSample Evaluate(float t)
        {
            if (samples.Length == 0) return default;
            float f = Mathf.Clamp(t * sampleRate, 0f, samples.Length - 1);
            int i = Mathf.Min((int)f, samples.Length - 1);
            int j = Mathf.Min(i + 1, samples.Length - 1);
            float a = f - i;
            GhostSample p = samples[i], q = samples[j];
            if ((p.pos - q.pos).sqrMagnitude > TeleportMetres * TeleportMetres) return p;
            return new GhostSample
            {
                pos = Vector3.Lerp(p.pos, q.pos, a),
                rot = Quaternion.Slerp(p.rot, q.rot, a),
                rotor = Mathf.Lerp(p.rotor, q.rotor, a),
                diskPitch = Mathf.Lerp(p.diskPitch, q.diskPitch, a),
                diskRoll = Mathf.Lerp(p.diskRoll, q.diskRoll, a),
            };
        }

        /// <summary>
        /// When was this ghost closest to a position? Compared with the race clock this
        /// is the live gap. The search runs forward from <paramref name="cursor"/> (kept
        /// by the caller), so a course that crosses itself cannot confuse it.
        /// Returns a negative number when the ghost never came near.
        /// </summary>
        public float TimeNear(Vector3 position, ref int cursor, float maxDistance = 80f)
        {
            if (samples.Length == 0) return -1f;
            int from = Mathf.Clamp(cursor - 10, 0, samples.Length - 1);
            int to = Mathf.Min(samples.Length - 1, from + Mathf.CeilToInt(sampleRate * 6f));
            int best = from;
            float bestSq = float.MaxValue;
            for (int i = from; i <= to; i++)
            {
                float sq = (samples[i].pos - position).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            cursor = best;
            return bestSq <= maxDistance * maxDistance ? best / sampleRate : -1f;
        }
    }

    /// <summary>
    /// Ghost files live in <c>persistentDataPath/Ghosts/&lt;levelId&gt;/</c>. Your own best
    /// run is saved as pb_&lt;name&gt;_&lt;level version&gt;.ghost. Any other .ghost file dropped
    /// into the folder (a friend's run, a downloaded one) is picked up too and races you.
    /// </summary>
    public static class GhostStorage
    {
        /// <summary>
        /// Raise this whenever a change to the clock or the flight model makes old times
        /// unfair. 2: countdown start, sprung collective, WARDOGS-style assists.
        /// </summary>
        public const int RulesVersion = 2;

        private const string NameKey = "lc_player_name";

        public static string RootFolder => Path.Combine(Application.persistentDataPath, "Ghosts");
        public static string LevelFolder(string levelId) => Path.Combine(RootFolder, levelId);

        /// <summary>Identifies what a time was set on: this exact level under these exact rules.</summary>
        public static string RunKey(LevelDefinition level) => level.GetContentHash() + "-r" + RulesVersion;

        private static string BestKey(string levelId, string runKey) => "lc_best_" + levelId + "_" + runKey;

        /// <summary>Your best time, or float.MaxValue when you have not finished the level.</summary>
        public static float LoadBestTime(string levelId, string runKey)
        {
            float best = PlayerPrefs.GetFloat(BestKey(levelId, runKey), float.MaxValue);
            return float.IsFinite(best) && best > 0f ? best : float.MaxValue;
        }

        public static void SaveBestTime(string levelId, string runKey, float time)
        {
            PlayerPrefs.SetFloat(BestKey(levelId, runKey), time);
            PlayerPrefs.Save();
        }

        public static string PlayerName
        {
            get
            {
                string n = PlayerPrefs.GetString(NameKey, "");
                if (string.IsNullOrWhiteSpace(n))
                {
                    n = Sanitize(Environment.UserName);
                    PlayerPrefs.SetString(NameKey, n);
                }
                return n;
            }
        }

        public static string Sanitize(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "Pilot";
            var chars = new List<char>(s.Length);
            foreach (char c in s)
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') chars.Add(c);
            return chars.Count == 0 ? "Pilot" : new string(chars.ToArray(), 0, Mathf.Min(chars.Count, 24));
        }

        private static string PersonalBestPath(string levelId, string playerName, string runKey)
        {
            string version = Sanitize(runKey);
            version = version.Substring(0, Mathf.Min(8, version.Length)) + "r" + RulesVersion;
            return Path.Combine(LevelFolder(levelId), "pb_" + Sanitize(playerName) + "_" + version + ".ghost");
        }

        /// <summary>Saves your best run. Written to a side file first, so a crash mid-save cannot destroy the old ghost.</summary>
        public static bool SavePersonalBest(GhostData data)
        {
            string temp = null;
            try
            {
                string path = PersonalBestPath(data.levelId, data.playerName, data.levelHash);
                Directory.CreateDirectory(LevelFolder(data.levelId));
                temp = path + ".tmp";
                using (FileStream fs = File.Create(temp))
                using (var w = new BinaryWriter(fs))
                    data.Write(w);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Ghost] Could not save ghost: " + e.Message);
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
                return false;
            }
        }

        /// <summary>Changes whenever a file is added to or removed from a level's ghost folder.</summary>
        public static long FolderStamp(string levelId)
        {
            string dir = LevelFolder(levelId);
            return Directory.Exists(dir) ? Directory.GetLastWriteTimeUtc(dir).Ticks : 0L;
        }

        public static GhostData LoadPersonalBest(string levelId, string runKey)
        {
            string path = PersonalBestPath(levelId, PlayerName, runKey);
            GhostData data = File.Exists(path) ? TryRead(path, false) : null;
            return Playable(data, levelId, runKey) && data.samples.Length > 1 ? data : null;
        }

        /// <summary>Other players' ghosts for this exact level version, fastest first, at most <paramref name="max"/>.</summary>
        public static List<GhostData> LoadRivals(string levelId, string runKey, int max)
        {
            var result = new List<GhostData>();
            string dir = LevelFolder(levelId);
            if (!Directory.Exists(dir)) return result;

            string own = Path.GetFileName(PersonalBestPath(levelId, PlayerName, runKey));
            var found = new List<KeyValuePair<float, string>>();
            foreach (string file in Directory.GetFiles(dir, "*.ghost"))
            {
                if (Path.GetFileName(file) == own) continue;
                GhostData header = TryRead(file, true);
                if (Playable(header, levelId, runKey)) found.Add(new KeyValuePair<float, string>(header.finishTime, file));
            }
            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (KeyValuePair<float, string> f in found)
            {
                if (result.Count >= max) break;
                GhostData data = TryRead(f.Value, false);
                if (data != null && data.samples.Length > 1) result.Add(data);
            }
            return result;
        }

        private static bool Playable(GhostData d, string levelId, string runKey)
            => d != null && d.levelId == levelId && d.levelHash == runKey;

        private static GhostData TryRead(string file, bool headerOnly)
        {
            try
            {
                using (FileStream fs = File.OpenRead(file))
                using (var r = new BinaryReader(fs))
                    return GhostData.Read(r, headerOnly);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Ghost] Ignoring {Path.GetFileName(file)}: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// Samples the flight on the race clock's own physics ticks, so sample k is the
    /// exact pose at k / SampleRate seconds whatever the frame rate.
    /// </summary>
    public class GhostRecorder
    {
        private const float TargetRate = 25f;

        private readonly List<GhostSample> samples = new List<GhostSample>(4096);
        private int ticksPerSample = 1;
        private float sampleRate = TargetRate;

        public bool IsRecording { get; private set; }

        /// <summary>Starts at time zero; call <see cref="Tick"/> with tick 0 straight after.</summary>
        public void Begin(float tickSeconds)
        {
            samples.Clear();
            ticksPerSample = Mathf.Max(1, Mathf.RoundToInt(1f / (TargetRate * tickSeconds)));
            sampleRate = 1f / (ticksPerSample * tickSeconds);
            IsRecording = true;
        }

        public void Cancel()
        {
            IsRecording = false;
            samples.Clear();
        }

        public void Tick(int tick, HelicopterFlightModel model, FlightState state)
        {
            if (!IsRecording || tick % ticksPerSample != 0) return;
            samples.Add(new GhostSample
            {
                pos = model.SimPosition,
                rot = model.SimRotation,
                rotor = state.rotorRPMFraction,
                diskPitch = state.diskPitchDeg,
                diskRoll = state.diskRollDeg,
            });
        }

        /// <summary>Stops recording and packages the run (trimmed to the finish time).</summary>
        public GhostData Finish(string levelId, string runKey, string playerName, float finishTime, List<float> gateTimes, int respawns)
        {
            IsRecording = false;
            int keep = Mathf.Min(samples.Count, Mathf.CeilToInt(finishTime * sampleRate) + 2);
            var data = new GhostData
            {
                levelId = levelId,
                levelHash = runKey,
                playerName = playerName,
                finishTime = finishTime,
                recordedAtTicks = DateTime.UtcNow.Ticks,
                sampleRate = sampleRate,
                respawns = respawns,
                gateTimes = gateTimes.ToArray(),
                samples = new GhostSample[keep],
            };
            samples.CopyTo(0, data.samples, 0, keep);
            samples.Clear();
            return data;
        }
    }

    /// <summary>One opponent on the track: a recorded run plus the see-through helicopter that replays it.</summary>
    public class GhostRacer
    {
        public GhostData Data;
        public bool IsOwn;
        public Color Color;
        public HelicopterVisual Visual;

        /// <summary>Where the ghost is right now, for the name tag.</summary>
        public Vector3 Position;
        public bool Visible;
    }

    /// <summary>Replays a set of recorded runs against the race clock.</summary>
    public class GhostPlayer : MonoBehaviour
    {
        // A ghost fades out as it gets close, so flying through it never blocks the view.
        private const float FadeStart = 22f;
        private const float FadeEnd = 5f;
        private const float MaxAlpha = 0.6f;

        private readonly List<GhostRacer> racers = new List<GhostRacer>();
        public IReadOnlyList<GhostRacer> Racers => racers;

        public void SetGhosts(GhostData own, List<GhostData> rivals)
        {
            Clear();
            if (own != null) Add(own, true, 0);
            if (rivals != null)
                for (int i = 0; i < rivals.Count; i++) Add(rivals[i], false, i);
        }

        private void Add(GhostData data, bool own, int rivalIndex)
        {
            Color color = Brand.GhostColor(own, rivalIndex);
            racers.Add(new GhostRacer
            {
                Data = data,
                IsOwn = own,
                Color = color,
                Visual = HelicopterVisual.CreateGhost(
                    FlightState.Instance != null ? FlightState.Instance.config : new HelicopterConfig(), color),
            });
        }

        /// <summary>Poses every ghost at race time t. After its finish a ghost waits on the pad.</summary>
        public void Show(float t, bool visible, Vector3 playerPosition)
        {
            foreach (GhostRacer g in racers)
            {
                GhostSample s = g.Data.Evaluate(t);
                g.Position = s.pos;
                float fade = Mathf.InverseLerp(FadeEnd, FadeStart, Vector3.Distance(s.pos, playerPosition));
                g.Visible = visible && fade > 0.01f;
                if (g.Visual.gameObject.activeSelf != g.Visible) g.Visual.gameObject.SetActive(g.Visible);
                if (!g.Visible) continue;

                g.Visual.SetGhostAlpha(fade * MaxAlpha);
                g.Visual.transform.SetPositionAndRotation(s.pos, s.rot);
                g.Visual.ghostRotorFraction = s.rotor;
                g.Visual.ghostDiskPitch = s.diskPitch;
                g.Visual.ghostDiskRoll = s.diskRoll;
            }
        }

        private void Clear()
        {
            foreach (GhostRacer g in racers)
                if (g.Visual != null) Destroy(g.Visual.gameObject);
            racers.Clear();
        }

        private void OnDestroy() => Clear();
    }
}
