using System.Text;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>Temporary spawn-kick detector: logs rb state from every callback phase. DELETE after debug.</summary>
    public static class KickWatch
    {
        private static Rigidbody _rb;
        private static bool _scanned;
        private static int _calls;

        public static void Probe(string who)
        {
            if (_calls++ > 600) return;
            if (!_scanned)
            {
                _scanned = true;
                var fm = Object.FindFirstObjectByType<HelicopterFlightModel>();
                if (fm != null) _rb = fm.GetComponent<Rigidbody>();
            }
            var sb = new StringBuilder();
            sb.Append("who=").Append(who)
              .Append(" t=").Append(Time.time.ToString("F3"))
              .Append(" frame=").Append(Time.frameCount);
            if (_rb != null)
            {
                var pos = _rb.transform.position;
                sb.Append(" rbpos=").Append(_rb.position)
                  .Append(" vel=").Append(_rb.linearVelocity)
                  .Append(" ang=").Append(_rb.angularVelocity)
                  .Append(" sleep=").Append(_rb.IsSleeping());
                var cs = _rb.GetComponents<Collider>();
                for (int i = 0; i < cs.Length; i++)
                    sb.Append(" [c").Append(i).Append(":").Append(cs[i].GetType().Name)
                      .Append(" en=").Append(cs[i].enabled)
                      .Append(" trig=").Append(cs[i].isTrigger).Append("]");
            }
            else sb.Append(" NO-RB");
            sb.Append("\n");
            System.IO.File.AppendAllText("/tmp/ls_eval/kickwatch.log", sb.ToString());
        }
    }
}