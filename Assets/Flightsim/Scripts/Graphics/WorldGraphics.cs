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

#if UNITY_EDITOR
        [MenuItem("Flightsim/Add World Graphics Volume")]
        private static void MenuCreate() => EnsureExists();
#endif

        public static WorldGraphics EnsureExists()
        {
            var existing = FindFirstObjectByType<WorldGraphics>();
            if (existing != null) return existing;
            var go = new GameObject("World Graphics");
            return go.AddComponent<WorldGraphics>();
        }

        private void Awake()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "World Graphics Profile";
            profile.hideFlags = HideFlags.DontSave;

            var tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.value = TonemappingMode.ACES;

            var colour = profile.Add<ColorAdjustments>(true);
            colour.postExposure.value = 0.35f;
            colour.contrast.value = 12f;
            colour.saturation.value = 8f;
            colour.hueShift.value = 0f;

            var curves = profile.Add<ColorCurves>(true);
            var grade = new AnimationCurve(
                new Keyframe(0f, 0f, 0f, 0f),
                new Keyframe(0.25f, 0.18f, 0.9f, 0.9f),   // gentle S-curve for punch
                new Keyframe(0.75f, 0.85f, 0.9f, 0.9f),
                new Keyframe(1f, 1f, 0f, 0f));
            curves.master.value = new TextureCurve(grade, 0f, false, new Vector2(0f, 1f));

            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.value = 1.0f;
            bloom.intensity.value = 0.35f;
            bloom.scatter.value = 0.65f;
            bloom.anamorphic.value = true;
            bloom.highQualityFiltering = true;

            var ao = profile.Add<ScreenSpaceAmbientOcclusion>(true);
            ao.intensity.value = 1.0f;
            ao.radius.value = 2.0f;
            ao.spatialBilateralAggressiveness.value = 0.7f;
            ao.temporalAccumulation.value = true;
            ao.ghostingReduction.value = 0.35f;
            ao.blurSharpness.value = 0.4f;
            ao.directLightingStrength.value = 0.25f;
            ao.specularOcclusion.value = 0.6f;

            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.value = 0.2f;
            vignette.smoothness.value = 0.45f;
            vignette.rounded.value = true;

            AddAtmosphere(profile);

            var volume = gameObject.AddComponent<Volume>();
            volume.profile = profile;
            volume.isGlobal = true;
            volume.priority = 10;
        }

        /// <summary>
        /// Dry, high-country air: a horizon you can see from 2,500 m up, fair-weather
        /// cumulus, shadows long enough for hills, and reflections for the lakes. The clouds
        /// and reflections need support switched on in the HDRP asset (on in High Fidelity).
        /// </summary>
        private static void AddAtmosphere(VolumeProfile profile)
        {
            var fog = profile.Add<Fog>();
            fog.enabled.Override(true);
            fog.meanFreePath.Override(9000f);     // the scene default of 400 m hides everything past the first ridge
            fog.baseHeight.Override(40f);
            fog.maximumHeight.Override(900f);
            fog.maxFogDistance.Override(14000f);
            fog.mipFogFar.Override(6000f);
            fog.albedo.Override(new Color(0.80f, 0.88f, 1.0f));
            fog.enableVolumetricFog.Override(false);

            var shadows = profile.Add<HDShadowSettings>();
            shadows.maxShadowDistance.Override(700f);
            shadows.cascadeShadowSplitCount.Override(4);
            shadows.cascadeShadowSplit0.Override(0.05f);
            shadows.cascadeShadowSplit1.Override(0.16f);
            shadows.cascadeShadowSplit2.Override(0.42f);

            var reflections = profile.Add<ScreenSpaceReflection>();
            reflections.enabled.Override(true);
            reflections.reflectSky.Override(true);

            var clouds = profile.Add<VolumetricClouds>();
            clouds.enable.Override(true);
            clouds.cloudControl.Override(VolumetricClouds.CloudControl.Simple);
            clouds.bottomAltitude.Override(1500f);
            clouds.altitudeRange.Override(1300f);
            clouds.densityMultiplier.Override(0.32f);
            clouds.shapeFactor.Override(0.93f);   // higher = more blue between the clouds
            clouds.shapeScale.Override(5.5f);
            clouds.erosionFactor.Override(0.82f);
        }

        /// <summary>The pause menu lives on its own GameObject, created with the volume.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsurePauseMenu()
        {
            if (FindFirstObjectByType<PauseMenu>() == null)
            {
                var go = new GameObject("Pause Menu");
                go.AddComponent<PauseMenu>();
            }
        }
    }
}