using System.Collections;
using System.Text;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>Temporary per-frame attitude/rate logger for play-mode stability verification.</summary>
    public class StabilityProfiler : MonoBehaviour
    {
        public StringBuilder Log = new StringBuilder();
        public Rigidbody CachedRb;

        public IEnumerator Run(float seconds)
        {
            CachedRb = GetComponent<Rigidbody>();
            var fm = GetComponent<HelicopterFlightModel>();
            float t = 0f;
            while (t < seconds)
            {
                var e = transform.localEulerAngles;
                var w = CachedRb.angularVelocity;
                Log.AppendLine($"t={t:F2} p={w.x:F4} y={w.y:F4} r={w.z:F4} pitch={e.x:F2} roll={e.z:F2} alt={(fm == null ? -1f : fm.state.altitudeAGL):F2}");
                t += Time.deltaTime;
                yield return null;
            }
            Log.AppendLine("=== END ===");
        }

        public string Dump()
        {
            // Return only the last ~120 lines to keep payload small
            var lines = Log.ToString().Split('\n');
            var sb = new StringBuilder();
            int start = Mathf.Max(0, lines.Length - 120);
            for (int i = start; i < lines.Length; i++) sb.AppendLine(lines[i]);
            return sb.ToString();
        }
    }
}