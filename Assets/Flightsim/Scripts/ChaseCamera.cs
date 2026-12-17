using UnityEngine;
using UnityEngine.InputSystem;

namespace LogisticCaptain
{
    /// <summary>
    /// Flight camera with three views (C cycles them): chase, far chase and nose.
    /// The chase views sit behind the craft on a smoothed heading, stay level and
    /// never dip below the terrain. Hold Left Alt to look around freely with the
    /// mouse; the cyclic is left alone while you do. The view widens a little with
    /// speed so fast feels fast.
    /// </summary>
    public class ChaseCamera : MonoBehaviour
    {
        public enum View { Chase, Far, Nose }

        [Header("Follow")]
        public Transform target;
        public float followDistance = 20f;
        public float followHeight = 6f;
        [Tooltip("Distance multiplier of the far view. Easier to judge a landing from.")]
        public float farScale = 1.7f;
        [Tooltip("1/s. How quickly the camera swings around behind the craft's heading.")]
        public float headingFollowRate = 2.5f;
        [Tooltip("1/s. How quickly the camera position catches up.")]
        public float positionFollowRate = 6f;
        [Tooltip("Metres the camera is kept above the terrain.")]
        public float minGroundClearance = 2f;
        [Tooltip("Nose view position, ahead of the airframe so nothing blocks it.")]
        public Vector3 noseOffset = new Vector3(0f, 0.1f, 3.5f);

        [Header("Look")]
        public float lookHeight = 1.0f;
        [Tooltip("Seconds of velocity to look ahead of the craft.")]
        public float lookAheadSeconds = 0.15f;
        [Tooltip("Degrees of extra field of view at full speed.")]
        public float speedFov = 12f;
        public float freeLookDegPerPixel = 0.15f;

        public static bool FreeLook { get; private set; }

        private const string ViewKey = "lc_set_view";

        private FlightState state;
        private Camera cam;
        private float baseFov = 60f;
        private View view;
        private float heading;
        private Vector3 offset;            // smoothed camera offset from the craft
        private float lookYaw, lookPitch;  // free look, degrees
        private bool initialised;

        private void Start()
        {
            state = FlightState.Instance != null ? FlightState.Instance : FindFirstObjectByType<FlightState>();
            if (state != null)
            {
                state.OnRestart += Snap;
                state.OnRespawn += Snap;
            }
            cam = GetComponent<Camera>();
            if (cam != null) baseFov = cam.fieldOfView;
            view = (View)Mathf.Clamp(PlayerPrefs.GetInt(ViewKey, 0), 0, 2);
        }

        private void OnDestroy()
        {
            FreeLook = false;
            if (state == null) return;
            state.OnRestart -= Snap;
            state.OnRespawn -= Snap;
        }

        /// <summary>Forces the camera straight to its slot on the next frame.</summary>
        public void Snap() => initialised = false;

        public void CycleView()
        {
            view = (View)(((int)view + 1) % 3);
            PlayerPrefs.SetInt(ViewKey, (int)view);
            Snap();
        }

        private void ReadFreeLook(float dt)
        {
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;
            FreeLook = kb != null && mouse != null && kb.leftAltKey.isPressed && !PauseMenu.MenuOpen;
            if (FreeLook)
            {
                Vector2 d = mouse.delta.ReadValue() * freeLookDegPerPixel;
                lookYaw = Mathf.Repeat(lookYaw + d.x + 180f, 360f) - 180f;
                lookPitch = Mathf.Clamp(lookPitch - d.y, -60f, 70f);
            }
            else
            {
                float k = 1f - Mathf.Exp(-9f * dt);
                lookYaw = Mathf.Lerp(lookYaw, 0f, k);
                lookPitch = Mathf.Lerp(lookPitch, 0f, k);
            }
        }

        private void LateUpdate()
        {
            Transform t = target != null ? target : (state != null ? state.craftRoot : null);
            if (t == null) return;
            float dt = Time.deltaTime;
            ReadFreeLook(dt);

            if (cam != null)
            {
                float speed01 = state != null ? Mathf.Clamp01(state.groundSpeed / 80f) : 0f;
                cam.fieldOfView = baseFov + speedFov * speed01 * speed01;
            }

            if (view == View.Nose)
            {
                transform.SetPositionAndRotation(t.TransformPoint(noseOffset), t.rotation * Quaternion.Euler(lookPitch, lookYaw, 0f));
                return;
            }

            Vector3 flatFwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            float targetHeading = flatFwd.sqrMagnitude > 1e-4f
                ? Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
                : heading;
            if (!initialised) heading = targetHeading;
            else heading = Mathf.LerpAngle(heading, targetHeading, 1f - Mathf.Exp(-headingFollowRate * dt));

            float scale = view == View.Far ? farScale : 1f;
            Quaternion orbit = Quaternion.Euler(lookPitch, heading + lookYaw, 0f);
            Vector3 wanted = orbit * new Vector3(0f, followHeight, -followDistance) * scale;
            // Smooth the offset, not the position, so the craft keeps its size on screen at speed.
            offset = initialised ? Vector3.Lerp(offset, wanted, 1f - Mathf.Exp(-positionFollowRate * dt)) : wanted;
            Vector3 camPos = t.position + offset;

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
