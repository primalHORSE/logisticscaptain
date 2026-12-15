using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Smooth third-person chase camera. Follows behind/above the helicopter,
    /// damps motion, and can optionally look forward with velocity. Falls back to
    /// the main camera when no craft is present (useful in editor).
    /// </summary>
    public class ChaseCamera : MonoBehaviour
    {
        [Header("Follow")]
        public Transform target;
        public float distance = 16f;
        public float height = 5.5f;
        public float positionStiffness = 4f;   // 1/s approach to desired slot
        public float lookStiffness = 8f;

        [Header("Look-ahead")]
        public float velocityLookAhead = 0.35f;
        [Range(0f, 1f)] public float alignToCraftForward = 0.5f; // 0 = world-fixed yaw, 1 = craft yaw

        private FlightState state;
        private Quaternion desiredRot;

        private void Awake()
        {
            state = FindFirstObjectByType<FlightState>();
            if (state != null && target == null) target = state.craftRoot;
        }

        private void LateUpdate()
        {
            KickWatch.Probe("CC.LateUpdate");
            Transform t = target != null ? target : (state != null ? state.craftRoot : null);
            if (t == null) return;

            // Desired slot: behind the craft along its forward, offset up.
            Vector3 fwd = t.forward;
            if (alignToCraftForward < 1f)
            {
                // Keep a mostly-level heading for a stable camera.
                Vector3 flat = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
                fwd = Vector3.Slerp(Vector3.forward /*fallback*/, flat, alignToCraftForward);
            }
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;

            Vector3 desiredPos = t.position - fwd * distance + Vector3.up * height;

            // Velocity look-ahead
            if (state != null && state.body != null)
                desiredPos -= state.body.linearVelocity * velocityLookAhead;

            transform.position = Vector3.Lerp(transform.position, desiredPos, positionStiffness * Time.unscaledDeltaTime);

            Vector3 lookPoint = t.position + (state != null && state.body != null ? state.body.linearVelocity * 0.2f : Vector3.zero) + Vector3.up * 1.2f;
            Quaternion targetRot = Quaternion.LookRotation(lookPoint - transform.position, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, lookStiffness * Time.unscaledDeltaTime);
        }
    }
}