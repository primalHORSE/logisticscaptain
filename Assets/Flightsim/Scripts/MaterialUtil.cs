using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Creates simple solid-colour materials at runtime that work under HDRP, with
    /// fallbacks so the scripts also run under URP or the built-in pipeline.
    /// </summary>
    public static class MaterialUtil
    {
        public static Material Create(bool unlit = false)
        {
            Shader shader = unlit ? Shader.Find("HDRP/Unlit") : null;
            if (shader == null) shader = Shader.Find("HDRP/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            return shader != null ? new Material(shader) : null;
        }

        public static Material Create(Color color, bool unlit = false)
        {
            Material mat = Create(unlit);
            if (mat != null) SetColor(mat, color);
            return mat;
        }

        /// <summary>
        /// See-through unlit material for ghosts. Starts from Resources/GhostMaterial, which
        /// also makes a standalone build keep the transparent HDRP/Unlit shader variant.
        /// </summary>
        public static Material CreateGhost(Color color)
        {
            Material template = Resources.Load<Material>("GhostMaterial");
            Material mat = template != null && template.shader != null && template.shader.isSupported
                ? new Material(template)
                : Create(true);
            if (mat == null) return null;
            if (mat.HasProperty("_SurfaceType"))
            {
                mat.SetFloat("_SurfaceType", 1f);       // transparent
                mat.SetFloat("_BlendMode", 0f);         // alpha blend
                mat.SetFloat("_TransparentZWrite", 1f); // parts hide each other instead of stacking up
                UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(mat);
            }
            SetColor(mat, color);
            return mat;
        }

        /// <summary>Sets the main colour whatever the shader calls it.</summary>
        public static void SetColor(Material mat, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_UnlitColor")) mat.SetColor("_UnlitColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        }
    }
}
