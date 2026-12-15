using UnityEngine;

namespace LogisticCaptain.Graphics
{
    /// <summary>
    /// Builds the airframe materials: painted metal skin with a panel normal map,
    /// transparent glazing and emissive navigation lights. Each factory degrades
    /// gracefully under URP or the built-in pipeline.
    /// </summary>
    public static class HeliMaterials
    {
        /// <summary>Painted skin: base-colour panel texture (if given), seam normal map, medium gloss.</summary>
        public static Material CreatePaint(Color color, Texture2D baseTex, Texture2D normalTex)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            MaterialUtil.SetColor(mat, color);
            SetTexture(mat, "_BaseMap", baseTex);
            SetTexture(mat, "_BaseColorMap", baseTex); // HDRP naming in some versions
            SetTexture(mat, "_NormalMap", normalTex);
            SetTexture(mat, "_BumpMap", normalTex);    // built-in naming
            if (baseTex != null && mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            SetFloat(mat, "_Metallic", 0.25f);
            SetFloat(mat, "_Smoothness", 0.55f);
            SetFloat(mat, "_Glossiness", 0.55f);
            SetFloat(mat, "_GlossMapScale", 0.55f);
            return mat;
        }

        /// <summary>Rough dark composite: skids, cowling, rotor hardware.</summary>
        public static Material CreateComposite(Color color)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            MaterialUtil.SetColor(mat, color);
            SetFloat(mat, "_Metallic", 0.05f);
            SetFloat(mat, "_Smoothness", 0.3f);
            SetFloat(mat, "_Glossiness", 0.3f);
            return mat;
        }

        /// <summary>Canopy glazing: transparent surface, near-mirror smooth.</summary>
        public static Material CreateGlass(Color tint)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            // Prefer a dedicated transparent mode on HDRP; fall back to vertex-alpha blending elsewhere.
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_ALPHABLEND_ON"); // built-in
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_AlphaCutoffEnable", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            var c = new Color(tint.r * 0.5f, tint.g * 0.6f, tint.b * 0.8f, 0.45f);
            MaterialUtil.SetColor(mat, c);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
            SetFloat(mat, "_Metallic", 0.1f);
            SetFloat(mat, "_Smoothness", 0.95f);
            SetFloat(mat, "_Glossiness", 0.95f);
            SetFloat(mat, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            SetFloat(mat, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            SetFloat(mat, "_ZWrite", 0f);
            return mat;
        }

        /// <summary>Dark blade composite tinted by the blade skin texture.</summary>
        public static Material CreateBlades(Texture2D skin)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            SetTexture(mat, "_BaseMap", skin);
            SetTexture(mat, "_BaseColorMap", skin);
            SetFloat(mat, "_Metallic", 0.1f);
            SetFloat(mat, "_Smoothness", 0.4f);
            SetFloat(mat, "_Glossiness", 0.4f);
            return mat;
        }

        private static readonly System.Collections.Generic.Dictionary<Material, Color> EmissiveColors =
            new System.Collections.Generic.Dictionary<Material, Color>();

        /// <summary>
        /// Bloom-feeding light material. The colour is pushed above 1.0 so HDRP's
        /// bloom threshold picks it up; works on unlit as well as emissive Lit.
        /// </summary>
        public static Material CreateEmissive(Color colour)
        {
            Material mat = MaterialUtil.Create(unlit: true);
            if (mat == null) return null;
            EmissiveColors[mat] = colour;
            mat.EnableKeyword("_EMISSION");
            SetColorProperty(mat, "_EmissiveColor", colour);
            MaterialUtil.SetColor(mat, colour);
            return mat;
        }

        /// <summary>Toggle an emissive material's glow (used for the anti-collision strobe).</summary>
        public static void SetEmissiveOn(Material mat, bool on)
        {
            if (mat == null) return;
            Color colour = EmissiveColors.TryGetValue(mat, out var c) ? c : Color.black;
            SetColorProperty(mat, "_EmissiveColor", on ? colour : Color.black);
            MaterialUtil.SetColor(mat, on ? colour : Color.black);
        }

        private static void SetColorProperty(Material mat, string name, Color colour)
        {
            int id = Shader.PropertyToID(name);
            if (mat.HasProperty(id)) mat.SetColor(id, colour);
        }

        private static void SetTexture(Material mat, string name, Texture tex)
        {
            if (mat == null || tex == null) return;
            int id = Shader.PropertyToID(name);
            if (mat.HasProperty(id)) mat.SetTexture(id, tex);
        }

        private static void SetFloat(Material mat, string name, float value)
        {
            if (mat == null) return;
            int id = Shader.PropertyToID(name);
            if (mat.HasProperty(id)) mat.SetFloat(id, value);
        }
    }
}