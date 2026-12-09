using Fifini.Core.Settings;
using UnityEngine;

namespace Fifini.Runtime.Shading
{
    /// <summary>
    /// The global shader keywords of the shading contract (CONTRACTS.md § 6). Exactly one of them is enabled for
    /// Flat / Gouraud / Phong; none for PBR. Every <c>Fifini/*</c> shader declares them with
    /// <c>#pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG</c>.
    /// </summary>
    public static class ShadingKeywords
    {
        public const string Flat = "FIFINI_SHADING_FLAT";
        public const string Gouraud = "FIFINI_SHADING_GOURAUD";
        public const string Phong = "FIFINI_SHADING_PHONG";

        /// <summary>All keywords of the set, in <see cref="ShadingMode"/> order (PBR has none).</summary>
        public static readonly string[] All = { Flat, Gouraud, Phong };

        /// <summary>The keyword for a mode, or null for <see cref="ShadingMode.Pbr"/>.</summary>
        public static string For(ShadingMode mode)
        {
            switch (mode)
            {
                case ShadingMode.Flat: return Flat;
                case ShadingMode.Gouraud: return Gouraud;
                case ShadingMode.Phong: return Phong;
                default: return null;
            }
        }

        /// <summary>Enables the mode's global keyword and disables the other two.</summary>
        public static void Apply(ShadingMode mode)
        {
            string on = For(mode);
            for (int i = 0; i < All.Length; i++)
            {
                if (All[i] == on) Shader.EnableKeyword(All[i]);
                else Shader.DisableKeyword(All[i]);
            }
        }

        /// <summary>The mode currently selected by the global keywords (PBR when none or several are on).</summary>
        public static ShadingMode Current()
        {
            bool flat = Shader.IsKeywordEnabled(Flat);
            bool gouraud = Shader.IsKeywordEnabled(Gouraud);
            bool phong = Shader.IsKeywordEnabled(Phong);
            int count = (flat ? 1 : 0) + (gouraud ? 1 : 0) + (phong ? 1 : 0);
            if (count != 1) return ShadingMode.Pbr;
            return flat ? ShadingMode.Flat : gouraud ? ShadingMode.Gouraud : ShadingMode.Phong;
        }
    }
}
