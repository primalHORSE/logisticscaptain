using UnityEditor;
using UnityEngine;

namespace LogisticCaptain.EditorTools
{
    /// <summary>
    /// Import settings for Resources/Landscape, chosen by file-name suffix, so repainted
    /// textures need no hand setup: _N normal map, _M and _Detail linear data, _D colour.
    /// </summary>
    public class LandscapeTextureImporter : AssetPostprocessor
    {
        private const string Folder = "Assets/Flightsim/Resources/Landscape/";

        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var importer = (TextureImporter)assetImporter;
            string name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            bool atlas = name.StartsWith("Vegetation");

            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.wrapMode = atlas ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            importer.anisoLevel = atlas ? 4 : 8;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;

            if (name.EndsWith("_N"))
            {
                importer.textureType = TextureImporterType.NormalMap;
                return;
            }
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = name.EndsWith("_D");
            if (atlas)
            {
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false; // the painter already bled colour under the cut-outs
                importer.mipMapsPreserveCoverage = true; // keeps far trees from thinning to nothing
                importer.alphaTestReferenceValue = 0.42f;
            }
        }
    }
}
