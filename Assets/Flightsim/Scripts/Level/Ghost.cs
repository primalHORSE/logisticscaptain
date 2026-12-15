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
    /// File format (little endian, .ghost), version 1:
    ///   int32  magic 'LCGH'      int32  format version
    ///   string levelId           string levelHash (see LevelDefinition.GetContentHash)
    ///   string playerName        float  finishTime (s)       int64 recordedAtTicks (UTC)
    ///   float  sampleRate (Hz)   int32  gateCount, float[gateCount] gate times (s)
    ///   int32  sampleCount, then per sample:
    ///          float x y z, float qx qy qz qw, float rotorFraction, float diskPitchDeg, float diskRollDeg
    /// Strings use BinaryWriter's length-prefixed UTF-8.
    /// </summary>
    public class GhostData
    {
        public const int Magic = 0x4847434C; // "LCGH"
        public const int FormatVersion = 1;

        public string levelId = "";
        public string levelHash = "";
        public string playerName = "";
        public float finishTime;
        public long recordedAtTicks;
        public float sampleRate = 25f;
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
            if (version != FormatVersion) throw new InvalidDataException("unsupported ghost version " + version);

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

            int count = r.ReadInt32();
            if (count < 0 || count > 2_000_000) throw new InvalidDataException("bad sample count");
            if (d.sampleRate < 1f || d.sampleRate > 240f) throw new InvalidDataException("bad sample rate");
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
            return new GhostSample
            {
                pos = Vector3.Lerp(p.pos, q.pos, a),
                rot = Quaternion.Slerp(p.rot, q.rot, a),
                rotor = Mathf.Lerp(p.rotor, q.rotor, a),
                diskPitch = Mathf.Lerp(p.diskPitch, q.diskPitch, a),
                diskRoll = Mathf.Lerp(p.diskRoll, q.diskRoll, a),
            };
        }
    }

    /// <summary>
    /// Ghost files live in <c>persistentDataPath/Ghosts/&lt;levelId&gt;/</c>. Your own best
    /// run is saved as pb_&lt;name&gt;.ghost. Any other .ghost file dropped into the folder
    /// (a friend's run, a downloaded one) is picked up too: the fastest valid ghost
    /// for the level is the one that races you.
    /// </summary>
    public static class GhostStorage
    {
        private const string NameKey = "lc_player_name";

        public static string RootFolder => Path.Combine(Application.persistentDataPath, "Ghosts");
        public static string LevelFolder(string levelId) => Path.Combine(RootFolder, levelId);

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

        public static void SavePersonalBest(GhostData data)
        {
            try
            {
                string dir = LevelFolder(data.levelId);
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "pb_" + Sanitize(data.playerName) + ".ghost");
                using (FileStream fs = File.Create(path))
                using (var w = new BinaryWriter(fs))
                    data.Write(w);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Ghost] Could not save ghost: " + e.Message);
            }
        }

        /// <summary>Fastest ghost for this exact version of the level, or null.</summary>
        public static GhostData LoadFastest(string levelId, string levelHash)
        {
            try
            {
                string dir = LevelFolder(levelId);
                if (!Directory.Exists(dir)) return null;

                string bestPath = null;
                float bestTime = float.MaxValue;
                foreach (string file in Directory.GetFiles(dir, "*.ghost"))
                {
                    try
                    {
                        using (FileStream fs = File.OpenRead(file))
                        using (var r = new BinaryReader(fs))
                        {
                            GhostData header = GhostData.Read(r, true);
                            if (header.levelId != levelId || header.levelHash != levelHash) continue;
                            if (header.finishTime <= 0f || header.finishTime >= bestTime) continue;
                            bestTime = header.finishTime;
                            bestPath = file;
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Ghost] Ignoring {Path.GetFileName(file)}: {e.Message}");
                    }
                }

                if (bestPath == null) return null;
                using (FileStream fs = File.OpenRead(bestPath))
                using (var r = new BinaryReader(fs))
                {
                    GhostData data = GhostData.Read(r, false);
                    return data.samples.Length > 1 ? data : null;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Ghost] Could not load ghost: " + e.Message);
                return null;
            }
        }
    }

    /// <summary>Samples the flight model at a fixed rate while a run is in progress.</summary>
    [DefaultExecutionOrder(200)] // after the flight model has stepped
    public class GhostRecorder : MonoBehaviour
    {
        public const float SampleRate = 25f;

        private readonly List<GhostSample> samples = new List<GhostSample>(4096);
        private HelicopterFlightModel model;
        private FlightState state;
        private float accumulator;
        private bool recording;

        public bool IsRecording => recording;

        public void Begin(HelicopterFlightModel flightModel, FlightState flightState)
        {
            model = flightModel;
            state = flightState;
            samples.Clear();
            accumulator = 0f;
            recording = model != null && state != null;
            if (recording) Capture();
        }

        public void Cancel()
        {
            recording = false;
            samples.Clear();
        }

        private void FixedUpdate()
        {
            if (!recording) return;
            accumulator += Time.fixedDeltaTime;
            float interval = 1f / SampleRate;
            while (accumulator >= interval)
            {
                accumulator -= interval;
                Capture();
            }
        }

        private void Capture()
        {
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
        public GhostData Finish(string levelId, string levelHash, string playerName, float finishTime, List<float> gateTimes)
        {
            recording = false;
            int keep = Mathf.Min(samples.Count, Mathf.CeilToInt(finishTime * SampleRate) + 2);
            var data = new GhostData
            {
                levelId = levelId,
                levelHash = levelHash,
                playerName = playerName,
                finishTime = finishTime,
                recordedAtTicks = DateTime.UtcNow.Ticks,
                sampleRate = SampleRate,
                gateTimes = gateTimes.ToArray(),
                samples = new GhostSample[keep],
            };
            samples.CopyTo(0, data.samples, 0, keep);
            samples.Clear();
            return data;
        }
    }

    /// <summary>Shows a recorded run as a tinted copy of the helicopter, driven by the run clock.</summary>
    public class GhostPlayer : MonoBehaviour
    {
        private const float HideWithinMetres = 3f;

        private HelicopterVisual visual;

        public GhostData Data { get; private set; }

        public void SetGhost(GhostData data)
        {
            Data = data;
            if (data == null)
            {
                if (visual != null) visual.gameObject.SetActive(false);
                return;
            }
            if (visual == null) visual = HelicopterVisual.CreateGhost(FlightState.Instance != null ? FlightState.Instance.config : new HelicopterConfig());
        }

        /// <summary>Poses the ghost at run time t. Hidden when not racing or when it overlaps the player.</summary>
        public void Show(float t, bool visible, Vector3 playerPosition)
        {
            if (visual == null) return;
            if (Data == null || !visible)
            {
                if (visual.gameObject.activeSelf) visual.gameObject.SetActive(false);
                return;
            }

            GhostSample s = Data.Evaluate(t);
            bool near = (s.pos - playerPosition).sqrMagnitude < HideWithinMetres * HideWithinMetres;
            if (visual.gameObject.activeSelf == near) visual.gameObject.SetActive(!near);
            if (near) return;

            visual.transform.SetPositionAndRotation(s.pos, s.rot);
            visual.ghostRotorFraction = s.rotor;
            visual.ghostDiskPitch = s.diskPitch;
            visual.ghostDiskRoll = s.diskRoll;
        }

        private void OnDestroy()
        {
            if (visual != null) Destroy(visual.gameObject);
        }
    }
}
