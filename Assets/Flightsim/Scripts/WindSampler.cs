using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Samples atmospheric wind: a steady base wind plus smooth Perlin gusts.
    /// Wind shear with altitude and a turbulence intensity knob the HUD/Mission can drive.
    /// </summary>
    public class WindSampler : MonoBehaviour
    {
        public static WindSampler Instance { get; private set; }

        [Header("Wind")]
        public Vector3 baseWind = new Vector3(2.5f, 0f, 0f); // m/s at 10 m, world space
        public float shearExp = 0.14f;                        // wind increases with altitude
        public float gustAmount = 2.2f;                       // m/s of gust swing
        public float gustFrequency = 0.08f;                   // 1/s
        [Range(0f, 1f)] public float turbulence = 0.15f;      // 0 = glass, 1 = storm

        [Header("Thermals")]
        public float thermalStrength = 0f;      // m/s updrafts over terrain mottling
        public float thermalScale = 240f;       // m, size of thermal cells

        private void Awake() => Instance = this;
        private void OnDestroy() { if (Instance == this) Instance = null; }

        public Vector3 GetWind(Vector3 pos, out float turbulenceOut)
        {
            float t = Time.time;

            // Altitude shear (power-law profile, capped for sanity)
            float groundH = TerrainGnd(pos);
            float shear = Mathf.Pow(Mathf.Max(pos.y - groundH, 1f) / 10f, shearExp);
            shear = Mathf.Clamp(shear, 0.05f, 1.6f);

            Vector3 wind = baseWind * shear;

            // Smooth gusts (three decorrelated Perlin channels)
            float gx = Mathf.PerlinNoise(t * gustFrequency, 11.1f) - 0.5f;
            float gz = Mathf.PerlinNoise(t * gustFrequency * 1.13f, 47.3f) - 0.5f;
            float gy = (Mathf.PerlinNoise(t * gustFrequency * 0.7f, 83.9f) - 0.5f) * 0.5f;
            // Scaled so each channel swings roughly +/- gustAmount * turbulence.
            wind += new Vector3(gx, gy, gz) * (2f * gustAmount * turbulence * shear);

            // Local turbulence patchiness tied to horizontal position and altitude
            float localTurb = turbulence * (0.6f + 0.8f * (Mathf.PerlinNoise(pos.x * 0.002f, pos.z * 0.002f + t * 0.05f)));
            float h1 = Mathf.PerlinNoise(pos.x * 0.01f + t, pos.y * 0.01f) - 0.5f;
            float h2 = Mathf.PerlinNoise(pos.z * 0.01f, pos.y * 0.01f + t * 1.2f) - 0.5f;
            wind += new Vector3(h1, h2 * 0.6f, h2) * (gustAmount * localTurb * 1.6f);

            // Thermals: rising warm air over dark/high ground, sinks over valleys
            if (thermalStrength > 0f)
            {
                float cell = Mathf.PerlinNoise(pos.x / thermalScale, pos.z / thermalScale);
                float warmth = cell + groundH * 0.0009f;
                wind.y += (warmth - 0.4f) * thermalStrength * (2f - shear);
            }

            turbulenceOut = localTurb;
            return wind;
        }

        private float TerrainGnd(Vector3 pos)
        {
            return TerrainSampler.Instance != null ? TerrainSampler.Instance.SampleHeight(pos.x, pos.z) : 0f;
        }

        /// <summary>Convenience: wind relative to a moving craft.</summary>
        public Vector3 GetWindAt(Vector3 pos, Vector3 craftVelocity)
        {
            return GetWind(pos, out _) - craftVelocity;
        }
    }
}