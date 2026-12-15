using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Third-person chase camera. Sits behind and above the helicopter on a smoothed
    /// heading (so it swings around behind the craft in turns rather than snapping),
    /// stays level regardless of the craft's pitch and roll, and never dips below
    /// the terrain.
    /// </summary>
    public class ChaseCamera : MonoBehaviour
    {
        [Header("Follow")]
        public Transform target;
        public float followDistance = 20f;
        public float followHeight = 6f;
        [Tooltip("1/s. How quickly the camera swings around behind the craft's heading.")]
        public float headingFollowRate = 2.5f;
        [Tooltip("1/s. How quickly the camera position catches up.")]
        public float positionFollowRate = 6f;
        [Tooltip("Metres the camera is kept above the terrain.")]
        public float minGroundClearance = 2f;

        [Header("Look")]
        public float lookHeight = 1.0f;
        [Tooltip("Seconds of velocity to look ahead of the craft.")]
        public float lookAheadSeconds = 0.15f;

        private FlightState state;
        private float heading;
        private bool initialised;

        private void Start()
        {
            state = FlightState.Instance != null ? FlightState.Instance : FindFirstObjectByType<FlightState>();
            if (state != null) state.OnRestart += Snap;
        }

        private void OnDestroy()
        {
            if (state != null) state.OnRestart -= Snap;
        }

        /// <summary>Forces the camera straight to its slot on the next frame.</summary>
        public void Snap() => initialised = false;

        private void LateUpdate()
        {
            Transform t = target != null ? target : (state != null ? state.craftRoot : null);
            if (t == null) return;

            float dt = Time.deltaTime;
            Vector3 flatFwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            float targetHeading = flatFwd.sqrMagnitude > 1e-4f
                ? Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
                : heading;

            if (!initialised) heading = targetHeading;
            else heading = Mathf.LerpAngle(heading, targetHeading, 1f - Mathf.Exp(-headingFollowRate * dt));

            Vector3 back = Quaternion.Euler(0f, heading, 0f) * Vector3.back;
            Vector3 desired = t.position + back * followDistance + Vector3.up * followHeight;

            Vector3 camPos = initialised
                ? Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-positionFollowRate * dt))
                : desired;

            if (TerrainSampler.Instance != null)
            {
                float floor = TerrainSampler.Instance.SampleHeight(camPos.x, camPos.z) + minGroundClearance;
                if (camPos.y < floor) camPos.y = floor;
            }

            Vector3 lookPoint = t.position + Vector3.up * lookHeight;
            if (state != null) lookPoint += state.velocity * lookAheadSeconds;

            Vector3 lookDir = lookPoint - camPos;
            Quaternion lookRot = lookDir.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(lookDir, Vector3.up)
                : transform.rotation;

            transform.SetPositionAndRotation(camPos, lookRot);
            initialised = true;
        }
    }
}
