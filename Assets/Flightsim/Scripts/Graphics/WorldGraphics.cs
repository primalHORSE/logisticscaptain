using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace LogisticCaptain.Graphics
{
    /// <summary>
    /// Adds the scene-wide post stack (tonemapping, colour grade, bloom, vignette)
    /// through a global Volume, so the flat primitive look gets depth and the
    /// navigation lights actually bloom. Spawns itself at runtime; also offered
    /// as an editor menu item for baking into a scene.
    /// </summary>
    public class WorldGraphics : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreate()
        {
            EnsureExists();
        }

        [MenuItem("Flightsim/Add World Graphics Volume")]
        private static void MenuCreate() => EnsureExists();

        public static WorldGraphics EnsureExists()
        {
            var existing = FindFirstObjectByType<WorldGraphics>();
            if (existing != null) return existing;
            var go = new GameObject("World Graphics");
            return go.AddComponent<WorldGraphics>();
        }

        private void Awake()
        {
            var profile = new VolumeProfile();
            profile.name = "World Graphics Profile";

            var tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.value = TonemappingMode.Neutral;

            var colour = profile.Add<ColorAdjustments>(true);
            colour.contrast.value = 8f;
            colour.saturation.value = 6f;

            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.value = 1.0f;   // only genuinely bright things glow
            bloom.intensity.value = 0.35f;
            bloom.scatter.value = 0.65f;
            bloom.anamorphic.value = true;

            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.value = 0.2f;
            vignette.smoothness.value = 0.45f;
            vignette.rounded.value = true;

            var volume = gameObject.AddComponent<Volume>();
            volume.profile = profile;
            volume.isGlobal = true;
            volume.priority = 10;
        }
    }
}