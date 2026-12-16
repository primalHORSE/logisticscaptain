using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LogisticCaptain.Landscape
{
    /// <summary>
    /// Materials and terrain layers for the landscape. Textures live in
    /// Resources/Landscape (painted by Tools/landscape_textures.py); if one is missing
    /// the game falls back to a flat procedural stand-in rather than failing.
    /// </summary>
    public static class LandscapeMaterials
    {
        // Terrain layer order, shared with TerrainGenerator.PaintGround.
        public const int Meadow = 0, Sedge = 1, Duff = 2, Granite = 3, Grus = 4, Sage = 5, LayerCount = 6;

        public static Texture2D Load(string name) => Resources.Load<Texture2D>("Landscape/" + name);

        public static TerrainLayer[] GroundLayers(List<Object> owned)
        {
            var layers = new TerrainLayer[LayerCount];
            layers[Meadow] = Layer("Meadow", 9f, new Color(0.50f, 0.42f, 0.24f), 1.0f, owned);
            layers[Sedge] = Layer("Sedge", 7f, new Color(0.30f, 0.34f, 0.15f), 1.0f, owned);
            layers[Duff] = Layer("Duff", 6f, new Color(0.27f, 0.20f, 0.13f), 1.0f, owned);
            layers[Granite] = Layer("Granite", 15f, new Color(0.58f, 0.47f, 0.40f), 1.3f, owned);
            layers[Grus] = Layer("Grus", 5f, new Color(0.56f, 0.45f, 0.36f), 0.9f, owned);
            layers[Sage] = Layer("Sage", 11f, new Color(0.42f, 0.41f, 0.29f), 1.0f, owned);
            return layers;
        }

        private static TerrainLayer Layer(string name, float tile, Color fallback, float normalScale, List<Object> owned)
        {
            var layer = new TerrainLayer { name = name };
            Texture2D colour = Load(name + "_D"), normal = Load(name + "_N"), mask = Load(name + "_M");
            if (colour == null)
            {
                Debug.LogWarning("[Landscape] Missing texture Resources/Landscape/" + name + "_D; using a stand-in.");
                LogisticCaptain.Graphics.ProceduralTextures.MakeTerrainLayerTextures(
                    out colour, out normal, fallback * 0.85f, fallback * 1.15f, name.Length, 512);
                owned.Add(colour);
                owned.Add(normal);
            }
            layer.diffuseTexture = colour;
            layer.normalMapTexture = normal;
            layer.maskMapTexture = mask;
            layer.maskMapRemapMin = new Vector4(0f, 0f, 0f, 0f);
            layer.maskMapRemapMax = new Vector4(1f, 1f, 1f, 1f);
            layer.normalScale = normalScale;
            layer.tileSize = new Vector2(tile, tile);
            owned.Add(layer);
            return layer;
        }

        /// <summary>HDRP terrain material with normal maps and height-aware blending between layers.</summary>
        public static Material Terrain()
        {
            Shader shader = Shader.Find("HDRP/TerrainLit"); // the built-in terrain material renders magenta under HDRP
            if (shader == null) return null;
            var mat = new Material(shader) { name = "Landscape Ground" };
            mat.SetFloat("_EnableHeightBlend", 1f);
            mat.SetFloat("_HeightTransition", 0.35f);
            HDMaterial.ValidateMaterial(mat);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_MASKMAP");
            mat.EnableKeyword("_TERRAIN_8_LAYERS"); // six layers; the default variant samples four
            mat.EnableKeyword("_TERRAIN_BLEND_HEIGHT");
            mat.EnableKeyword("_TERRAIN_INSTANCED_PERPIXEL_NORMAL");
            return mat;
        }

        /// <summary>Bare granite, projected from three sides in world space so no boulder shows a seam.</summary>
        public static Material Rock(Color tint)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            mat.name = "Landscape Granite";
            Texture2D colour = Load("Granite_D");
            MaterialUtil.SetColor(mat, colour != null ? tint : new Color(0.58f, 0.47f, 0.40f) * tint);
            Set(mat, "_BaseColorMap", colour);
            Set(mat, "_NormalMap", Load("Granite_N"));
            Set(mat, "_MaskMap", Load("Granite_M"));
            mat.SetFloat("_NormalScale", 1.6f);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.15f);
            mat.SetFloat("_UVBase", 5f);            // triplanar
            mat.SetFloat("_TexWorldScale", 1f / 9f); // one repeat every 9 m
            mat.enableInstancing = true;
            HDMaterial.ValidateMaterial(mat);
            return mat;
        }

        /// <summary>Cut-out foliage, bark and grass: one atlas, lit from both sides.</summary>
        public static Material Vegetation(Color tint, float cutoff = 0.42f)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            mat.name = "Landscape Vegetation";
            Texture2D atlas = Load("Vegetation_D");
            MaterialUtil.SetColor(mat, atlas != null ? tint : new Color(0.14f, 0.20f, 0.10f) * tint);
            Set(mat, "_BaseColorMap", atlas);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.12f);
            mat.SetFloat("_DoubleSidedEnable", 1f);
            mat.SetFloat("_DoubleSidedNormalMode", 2f); // keep the crown-shaped vertex normals on both faces
            if (atlas != null)
            {
                mat.SetFloat("_AlphaCutoffEnable", 1f);
                mat.SetFloat("_AlphaCutoff", cutoff);
                mat.SetFloat("_Cutoff", cutoff);
            }
            mat.doubleSidedGI = true;
            mat.enableInstancing = true;
            HDMaterial.ValidateMaterial(mat);
            return mat;
        }

        /// <summary>Still mountain water: an opaque dark mirror coloured by depth, with fine drifting ripples.</summary>
        public static Material Water(Texture2D depthColour)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            mat.name = "Landscape Water";
            MaterialUtil.SetColor(mat, Color.white);
            Set(mat, "_BaseColorMap", depthColour);
            Set(mat, "_DetailMap", Load("Water_Detail"));
            mat.SetFloat("_DetailNormalScale", 0.22f);
            mat.SetFloat("_DetailAlbedoScale", 0f);
            mat.SetFloat("_DetailSmoothnessScale", 0f);
            mat.SetFloat("_LinkDetailsWithBase", 0f);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.965f); // above the SSR threshold, so hills reflect
            HDMaterial.ValidateMaterial(mat);
            return mat;
        }

        /// <summary>Matte surface with a painted colour map, for the far country.</summary>
        public static Material Painted(Texture2D colour)
        {
            Material mat = MaterialUtil.Create();
            if (mat == null) return null;
            mat.name = "Landscape Backdrop";
            MaterialUtil.SetColor(mat, Color.white);
            Set(mat, "_BaseColorMap", colour);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.05f);
            HDMaterial.ValidateMaterial(mat);
            return mat;
        }

        private static void Set(Material mat, string name, Texture tex)
        {
            if (tex != null && mat.HasProperty(name)) mat.SetTexture(name, tex);
        }
    }
}
