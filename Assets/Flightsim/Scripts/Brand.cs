using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// primalHORSE look, in one place. Colours come from the official icon set:
    /// Sleeping Beauty turquoise, eggshell white and near-black, plus warm
    /// wood-burn browns taken from the emblem's original material.
    /// </summary>
    public static class Brand
    {
        public const string Name = "primalHORSE";

        public static readonly Color Turquoise = new Color32(0x40, 0xC9, 0xD0, 0xFF);
        public static readonly Color Eggshell = new Color32(0xF8, 0xF6, 0xF0, 0xFF);
        public static readonly Color NearBlack = new Color32(0x15, 0x15, 0x15, 0xFF);
        public static readonly Color Wood = new Color32(0xC6, 0x8B, 0x52, 0xFF);

        // Interface
        public static readonly Color Panel = new Color32(0x15, 0x15, 0x15, 0xCC);
        public static readonly Color PanelSolid = new Color32(0x19, 0x1A, 0x1B, 0xF5);
        public static readonly Color Hairline = new Color(0.97f, 0.96f, 0.94f, 0.12f);
        public static readonly Color Track = new Color(0.97f, 0.96f, 0.94f, 0.12f);
        public static readonly Color TextDim = new Color32(0xB4, 0xB0, 0xA6, 0xFF);

        // Race feedback: ahead / behind are TrackMania's blue and red.
        public static readonly Color Ahead = new Color32(0x5A, 0xA9, 0xFF, 0xFF);
        public static readonly Color Behind = new Color32(0xFF, 0x5E, 0x4D, 0xFF);
        public static readonly Color Warning = new Color32(0xFF, 0xB8, 0x3D, 0xFF);

        private static readonly Color[] RivalColors =
        {
            new Color32(0xF8, 0xF6, 0xF0, 0xFF),
            new Color32(0xE8, 0x9A, 0x4C, 0xFF),
            new Color32(0xB5, 0x8C, 0xFF, 0xFF),
            new Color32(0xFF, 0x7A, 0x8A, 0xFF),
        };

        /// <summary>Your own ghost is turquoise; each rival gets its own colour.</summary>
        public static Color GhostColor(bool own, int rivalIndex)
            => own ? Turquoise : RivalColors[rivalIndex % RivalColors.Length];

        public static Color MedalColor(Medal medal)
        {
            switch (medal)
            {
                case Medal.Author: return Turquoise;
                case Medal.Gold: return new Color32(0xFF, 0xD2, 0x4A, 0xFF);
                case Medal.Silver: return new Color32(0xCF, 0xD6, 0xDC, 0xFF);
                case Medal.Bronze: return new Color32(0xD0, 0x8A, 0x55, 0xFF);
                default: return TextDim;
            }
        }

        /// <summary>White emblem texture for the interface (tint it through the image colour).</summary>
        public static Texture2D EmblemTexture => Resources.Load<Texture2D>("Brand/pH-white");

        public static string Hex(Color c)
        {
            Color32 v = c;
            return v.r.ToString("X2") + v.g.ToString("X2") + v.b.ToString("X2");
        }

        /// <summary>Race time, m:ss.cc.</summary>
        public static string FormatTime(float seconds)
        {
            int hundredths = Mathf.Max(0, Mathf.FloorToInt(seconds * 100f + 0.001f));
            return (hundredths / 6000) + ":" + (hundredths / 100 % 60).ToString("00") + "." + (hundredths % 100).ToString("00");
        }

        public static string FormatDelta(float seconds)
            => (seconds < 0f ? "-" : "+") + Mathf.Abs(seconds).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }
}
