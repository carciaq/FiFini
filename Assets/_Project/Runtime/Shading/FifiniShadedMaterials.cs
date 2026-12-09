using System.Collections.Generic;
using UnityEngine;

namespace Fifini.Runtime.Shading
{
    /// <summary>
    /// Helpers to make and convert <c>Fifini/Shaded</c> materials. The shader uses URP Lit's property names
    /// (<c>_BaseMap</c>, <c>_BaseColor</c>, <c>_BumpMap</c>, <c>_BumpScale</c>, <c>_Smoothness</c>, <c>_Metallic</c>,
    /// <c>_EmissionColor</c>, <c>_EmissionMap</c>, <c>_AlphaClip</c>/<c>_Cutoff</c>, <c>_Cull</c>), so a Lit material
    /// keeps its values. Other workstreams can create their materials with <see cref="Create"/>.
    /// </summary>
    public static class FifiniShadedMaterials
    {
        public const string ShaderName = "Fifini/Shaded";
        public const string UrpLitShaderName = "Universal Render Pipeline/Lit";
        public const string AlphaTestKeyword = "_ALPHATEST_ON";

        /// <summary>
        /// Finds Fifini/Shaded. In a player build the shader is only included if something references it (a material,
        /// or the <see cref="ShadingModeSwitcher"/> set up by the scene build), so prefer a serialized reference.
        /// </summary>
        public static Shader FindShader() => Shader.Find(ShaderName);

        /// <summary>A new Fifini/Shaded material (not saved as an asset).</summary>
        public static Material Create(Shader shader, Color color, float smoothness = 0.5f, float metallic = 0f,
                                      Texture baseMap = null)
        {
            if (shader == null) shader = FindShader();
            if (shader == null) return null;
            var m = new Material(shader) { name = "Fifini Shaded" };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
            m.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            if (baseMap != null) m.SetTexture("_BaseMap", baseMap);
            return m;
        }

        /// <summary>
        /// True for opaque (or alpha-clipped) URP Lit materials. Transparent Lit materials are left alone:
        /// Fifini/Shaded has no transparent surface type.
        /// </summary>
        public static bool IsConvertible(Material m)
        {
            if (m == null || m.shader == null || m.shader.name != UrpLitShaderName) return false;
            return !(m.HasProperty("_Surface") && m.GetFloat("_Surface") > 0.5f);
        }

        /// <summary>A Fifini/Shaded copy of a URP Lit material (same colour, maps, smoothness, metallic, clip, cull).</summary>
        public static Material CreateShadedCopy(Material lit, Shader shaded)
        {
            if (lit == null) return null;
            if (shaded == null) shaded = FindShader();
            if (shaded == null) return null;
            var m = new Material(shaded) { name = lit.name + " (Fifini Shaded)", hideFlags = HideFlags.DontSave };
            m.CopyPropertiesFromMaterial(lit);
            ApplyLitKeywords(lit, m);
            m.renderQueue = lit.renderQueue;
            return m;
        }

        /// <summary>Sets the alpha-clip keyword of a Fifini/Shaded material from a Lit material's settings.</summary>
        public static void ApplyLitKeywords(Material lit, Material shaded)
        {
            bool clip = lit.IsKeywordEnabled(AlphaTestKeyword) ||
                        (lit.HasProperty("_AlphaClip") && lit.GetFloat("_AlphaClip") > 0.5f);
            if (shaded.HasProperty("_AlphaClip")) shaded.SetFloat("_AlphaClip", clip ? 1f : 0f);
            if (clip) shaded.EnableKeyword(AlphaTestKeyword);
            else shaded.DisableKeyword(AlphaTestKeyword);
        }
    }

    /// <summary>
    /// Swaps the URP Lit materials of scene renderers for Fifini/Shaded copies (one copy per source material, shared
    /// by every renderer that used it), and puts the originals back. Runtime only: assets are never modified.
    /// Used by <see cref="ShadingModeSwitcher"/> so objects built with URP Lit by other workstreams also show the
    /// Flat / Gouraud / Phong modes before they adopt Fifini/Shaded themselves.
    /// </summary>
    public sealed class LitMaterialSwap
    {
        readonly Dictionary<Material, Material> _copies = new Dictionary<Material, Material>();
        readonly Dictionary<Renderer, Material[]> _originals = new Dictionary<Renderer, Material[]>();

        public LitMaterialSwap(Shader shaded) { Shader = shaded; }

        public Shader Shader { get; set; }

        /// <summary>Renderers currently showing converted materials.</summary>
        public int SwappedRenderers => _originals.Count;

        /// <summary>Converted materials created so far.</summary>
        public int CopyCount => _copies.Count;

        /// <summary>Converts every renderer in the loaded scenes. Returns how many were newly swapped.</summary>
        public int SwapScene()
        {
            if (Shader == null) return 0;
            int n = 0;
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if (Swap(r)) n++;
            return n;
        }

        /// <summary>Converts one renderer's URP Lit material slots. False if it had none or was already swapped.</summary>
        public bool Swap(Renderer renderer)
        {
            if (renderer == null || Shader == null || _originals.ContainsKey(renderer)) return false;
            var materials = renderer.sharedMaterials;
            Material[] swapped = null;
            for (int i = 0; i < materials.Length; i++)
            {
                if (!FifiniShadedMaterials.IsConvertible(materials[i])) continue;
                var copy = CopyOf(materials[i]);
                if (copy == null) continue;
                if (swapped == null) swapped = (Material[])materials.Clone();
                swapped[i] = copy;
            }
            if (swapped == null) return false;
            _originals[renderer] = materials;
            renderer.sharedMaterials = swapped;
            return true;
        }

        /// <summary>Puts the original materials back on every swapped renderer (copies are kept for next time).</summary>
        public void RestoreAll()
        {
            foreach (var pair in _originals)
                if (pair.Key != null) pair.Key.sharedMaterials = pair.Value;
            _originals.Clear();
        }

        /// <summary>Restores the originals and destroys the copies.</summary>
        public void Dispose()
        {
            RestoreAll();
            foreach (var copy in _copies.Values)
            {
                if (copy == null) continue;
                if (Application.isPlaying) Object.Destroy(copy);
                else Object.DestroyImmediate(copy);
            }
            _copies.Clear();
        }

        Material CopyOf(Material lit)
        {
            if (_copies.TryGetValue(lit, out var copy) && copy != null) return copy;
            copy = FifiniShadedMaterials.CreateShadedCopy(lit, Shader);
            if (copy != null) _copies[lit] = copy;
            return copy;
        }
    }
}
