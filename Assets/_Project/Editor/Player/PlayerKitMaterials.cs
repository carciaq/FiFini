using System.IO;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools
{
    /// <summary>A fictional kit: colours, shirt design and number (no real clubs or brands).</summary>
    public sealed class KitDesign
    {
        public string Name;
        public Color Shirt, Accent, Trim, NumberColor, Shorts, Socks, Boots;
        public int Number;
        /// <summary>0 = diagonal sash, 1 = chevrons.</summary>
        public int Pattern;

        /// <summary>Outfield kicker: deep teal with a white sash and gold trim, number 10.</summary>
        public static KitDesign Kicker() => new KitDesign
        {
            Name = "Kicker", Shirt = new Color(0.05f, 0.34f, 0.38f), Accent = new Color(0.94f, 0.94f, 0.92f),
            Trim = new Color(0.86f, 0.66f, 0.18f), NumberColor = new Color(0.97f, 0.97f, 0.95f),
            Shorts = new Color(0.93f, 0.93f, 0.91f), Socks = new Color(0.05f, 0.34f, 0.38f),
            Boots = new Color(0.06f, 0.06f, 0.07f), Number = 10, Pattern = 0,
        };

        /// <summary>Defending outfield players (free-kick wall): charcoal with amber sash, number 4.</summary>
        public static KitDesign Defender() => new KitDesign
        {
            Name = "Defender", Shirt = new Color(0.17f, 0.18f, 0.21f), Accent = new Color(0.95f, 0.56f, 0.10f),
            Trim = new Color(0.95f, 0.56f, 0.10f), NumberColor = new Color(0.95f, 0.95f, 0.93f),
            Shorts = new Color(0.17f, 0.18f, 0.21f), Socks = new Color(0.95f, 0.56f, 0.10f),
            Boots = new Color(0.06f, 0.06f, 0.07f), Number = 4, Pattern = 0,
        };

        /// <summary>Goalkeeper: amber with charcoal chevrons, number 1.</summary>
        public static KitDesign Goalkeeper() => new KitDesign
        {
            Name = "Goalkeeper", Shirt = new Color(0.95f, 0.56f, 0.10f), Accent = new Color(0.16f, 0.16f, 0.18f),
            Trim = new Color(0.16f, 0.16f, 0.18f), NumberColor = new Color(0.12f, 0.12f, 0.14f),
            Shorts = new Color(0.12f, 0.12f, 0.14f), Socks = new Color(0.95f, 0.56f, 0.10f),
            Boots = new Color(0.10f, 0.12f, 0.20f), Number = 1, Pattern = 1,
        };
    }

    /// <summary>
    /// Procedural kit textures (PNG under Rendering/Player/Textures) and materials (under Rendering/Player/Materials):
    /// URP Lit for the body regions, <c>Fifini/Shirt</c> (URP lit + wind/speed vertex ripple,
    /// Rendering/Player/FifiniShirt.shader) for the shirt:
    /// <list type="bullet">
    /// <item>Shirt albedo in the generated shirt's UV layout (torso: U 0–0.8 around the body starting at the left side,
    /// front centre at 0.2, back centre at 0.6, V hem → collar; sleeves: U 0.8–1, left V 0–0.5, right V 0.5–1):
    /// pattern, collar/hem/cuff trim, a crest on the left chest and the number on the back.</item>
    /// <item>Knit normal map (shared), body materials per region (skin, shirt colour, shorts, socks, glossier boots).</item>
    /// </list>
    /// </summary>
    public static class PlayerKitMaterials
    {
        public const int ShirtTextureSize = 1024;
        public const string UrpLitShaderName = "Universal Render Pipeline/Lit";
        public const string ShirtShaderName = "Fifini/Shirt";
        public static readonly Color Skin = new Color(0.78f, 0.58f, 0.45f);

        public sealed class KitMaterials
        {
            public Material Shirt;
            /// <summary>Body submesh order: skin, shirt base, shorts, socks, boots.</summary>
            public Material[] Body;
        }

        public static KitMaterials Ensure(KitDesign kit, bool regenerate)
        {
            PlayerPaths.EnsureFolder(PlayerPaths.TextureFolder);
            PlayerPaths.EnsureFolder(PlayerPaths.MaterialFolder);
            string albedoPath = $"{PlayerPaths.TextureFolder}/Shirt{kit.Name}_Albedo.png";
            string normalPath = $"{PlayerPaths.TextureFolder}/ShirtKnit_Normal.png";
            if (regenerate || !File.Exists(albedoPath)) WritePng(albedoPath, ShirtAlbedo(kit));
            if (regenerate || !File.Exists(normalPath)) WritePng(normalPath, KnitNormal(512));
            var albedo = ImportTexture(albedoPath, false);
            var normal = ImportTexture(normalPath, true);

            var result = new KitMaterials
            {
                Shirt = Material($"Shirt{kit.Name}", Color.white, 0.28f, 0f, albedo, normal, true, ShirtShaderName),
                Body = new[]
                {
                    Material("Skin", Skin, 0.38f, 0f, null, null, false),
                    Material($"ShirtBase{kit.Name}", kit.Shirt, 0.28f, 0f, null, null, false),
                    Material($"Shorts{kit.Name}", kit.Shorts, 0.3f, 0f, null, null, false),
                    Material($"Socks{kit.Name}", kit.Socks, 0.25f, 0f, null, null, false),
                    Material($"Boots{kit.Name}", kit.Boots, 0.78f, 0.05f, null, null, false),
                },
            };
            AssetDatabase.SaveAssets();
            return result;
        }

        static Material Material(string name, Color color, float smoothness, float metallic, Texture2D albedo,
                                 Texture2D normal, bool doubleSided, string shaderName = UrpLitShaderName)
        {
            string path = $"{PlayerPaths.MaterialFolder}/{name}.mat";
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[FiFini] Shader '{shaderName}' not found; {name} uses URP Lit.");
                shader = Shader.Find(UrpLitShaderName);
            }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool create = mat == null;
            if (create) mat = new Material(shader) { name = name };
            else if (shader != null) mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 0.6f);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
            if (create) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        static void WritePng(string path, Texture2D tex)
        {
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        static Texture2D ImportTexture(string path, bool normalMap)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                bool dirty = false;
                var type = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
                if (importer.textureType != type) { importer.textureType = type; dirty = true; }
                if (importer.sRGBTexture == normalMap) { importer.sRGBTexture = !normalMap; dirty = true; }
                var wrap = normalMap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                if (importer.wrapMode != wrap) { importer.wrapMode = wrap; dirty = true; }
                if (importer.maxTextureSize != ShirtTextureSize) { importer.maxTextureSize = ShirtTextureSize; dirty = true; }
                if (importer.anisoLevel != 4) { importer.anisoLevel = 4; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ shirt albedo

        /// <summary>Paints the shirt texture (CPU, then saved as PNG).</summary>
        public static Texture2D ShirtAlbedo(KitDesign kit)
        {
            int size = ShirtTextureSize;
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    px[y * size + x] = ShirtColor(kit, u, v, 1f / size);
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        const float TorsoU = 0.8f;
        const float FrontU = 0.2f, BackU = 0.6f;
        // Torso texture scale: ~0.95 m around (U 0–0.8) and ~0.62 m tall (V 0–1).
        const float MetresPerU = 0.95f / TorsoU, MetresPerV = 0.62f;

        static Color ShirtColor(KitDesign kit, float u, float v, float texel)
        {
            if (u >= TorsoU) return SleeveColor(kit, (u - TorsoU) / (1f - TorsoU), v, texel);

            Color c = kit.Shirt;
            // Subtle vertical tonal stripes (fabric panels).
            float stripe = Mathf.Repeat(u * MetresPerU / 0.08f, 1f);
            c = Color.Lerp(c, c * 0.92f, Smooth(0.48f, 0.52f, stripe) - Smooth(0.98f, 1f, stripe));

            // Pattern: metric coordinates centred on the front, wrapped around the body so designs cross the seam.
            float fx = (Mathf.Repeat(u - FrontU + TorsoU / 2f, TorsoU) - TorsoU / 2f) * MetresPerU; // + toward the right side
            float fy = (v - 0.55f) * MetresPerV;
            if (kit.Pattern == 0)
            {
                // Diagonal sash from the right shoulder to the left hip (leaves the crest on the left chest clear).
                float d = Mathf.Abs(fx * 0.6f - fy * 0.8f);
                float fade = 1f - Smooth(0.34f, 0.42f, Mathf.Abs(fx)); // ends before the back centre
                c = Color.Lerp(c, kit.Accent, Band(d, 0.055f, texel * 2f) * fade);
                c = Color.Lerp(c, kit.Trim, Band(Mathf.Abs(d - 0.062f), 0.006f, texel * 2f) * fade);
            }
            else
            {
                // Chevrons across the chest and back, fading out above the hem and below the collar.
                float cx = Mathf.Abs(Mathf.Repeat(u * MetresPerU, 0.475f) - 0.2375f);
                float chev = Mathf.Repeat((v * MetresPerV - cx * 0.6f) / 0.12f, 1f);
                float window = Smooth(0.18f, 0.28f, v) * (1f - Smooth(0.8f, 0.88f, v));
                c = Color.Lerp(c, kit.Accent, Band(Mathf.Abs(chev - 0.5f), 0.12f, texel * 6f) * 0.85f * window);
            }

            // Crest on the left chest (the character's left is toward U = 0).
            {
                float cu = (u - (FrontU - 0.075f)) * MetresPerU, cv = (v - 0.76f) * MetresPerV;
                float crest = Crest(cu, cv, 0.05f);
                c = Color.Lerp(c, kit.Trim, crest);
                float star = Star(cu, cv + 0.006f, 0.026f);
                c = Color.Lerp(c, kit.Shirt * 0.8f, star);
            }

            // Number on the back.
            {
                // U grows from the player's right side toward the left side, i.e. right-to-left for someone looking at
                // the back: flip it so the number reads correctly.
                float nu = -(u - BackU) * MetresPerU, nv = (v - 0.58f) * MetresPerV;
                float a = Number(kit.Number, nu, nv, 0.2f);
                float outline = Number(kit.Number, nu, nv, 0.2f, 0.008f);
                c = Color.Lerp(c, kit.Trim, outline);
                c = Color.Lerp(c, kit.NumberColor, a);
            }

            // Collar and hem trim.
            c = Color.Lerp(c, kit.Trim, Smooth(0.955f, 0.965f, v));
            c = Color.Lerp(c, kit.Trim, 1f - Smooth(0.025f, 0.035f, v));
            return c;
        }

        static Color SleeveColor(KitDesign kit, float s, float v, float texel)
        {
            Color c = kit.Shirt;
            bool left = v < 0.5f;
            float t = left ? Mathf.InverseLerp(0.02f, 0.48f, v) : Mathf.InverseLerp(0.52f, 0.98f, v); // 0 shoulder … 1 cuff
            // Accent stripe along the sleeve top and a cuff band.
            float top = Mathf.Abs(Mathf.Repeat(s + 0.5f, 1f) - 0.5f);   // 0 at the top seam (φ = 0 is "up")
            c = Color.Lerp(c, kit.Accent, Band(top, 0.03f, texel * 3f) * 0.9f);
            c = Color.Lerp(c, kit.Trim, Smooth(0.86f, 0.9f, t));
            return c;
        }

        static float Band(float d, float halfWidth, float soft) => 1f - Smooth(halfWidth - soft, halfWidth + soft, d);

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-6f, b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Shield silhouette of half-width r centred at (0, 0), 1 inside.</summary>
        static float Crest(float x, float y, float r)
        {
            float ax = Mathf.Abs(x);
            float top = r * 0.9f;
            if (y > top || y < -1.25f * r) return 0f;
            // Straight sides above, curving to a point below.
            float halfWidth = y > 0f ? r : r * Mathf.Sqrt(Mathf.Max(0f, 1f - (y * y) / (1.56f * r * r)));
            return 1f - Smooth(halfWidth - 0.0015f, halfWidth + 0.0015f, ax);
        }

        /// <summary>Five-pointed star of radius r pointing up, 1 inside.</summary>
        static float Star(float x, float y, float r)
        {
            const float sector = 2f * Mathf.PI / 5f;
            float a = Mathf.Atan2(x, y);                                  // 0 = up (a point)
            float phase = Mathf.Abs(Mathf.Repeat(a + sector / 2f, sector) - sector / 2f) / (sector / 2f); // 0 point, 1 notch
            float edge = r * Mathf.Lerp(1f, 0.42f, Mathf.Pow(phase, 0.7f));
            float d = Mathf.Sqrt(x * x + y * y);
            return 1f - Smooth(edge - 0.001f, edge + 0.001f, d);
        }

        /// <summary>Rounded seven-segment number of height h centred at (0, 0); <paramref name="grow"/> thickens it (outline).</summary>
        static float Number(int number, float x, float y, float h, float grow = 0f)
        {
            string s = Mathf.Clamp(number, 0, 99).ToString();
            float w = h * 0.55f, gap = h * 0.14f;
            float total = s.Length * w + (s.Length - 1) * gap;
            float result = 0f;
            for (int i = 0; i < s.Length; i++)
            {
                float cx = -total / 2f + w / 2f + i * (w + gap);
                result = Mathf.Max(result, Digit(s[i] - '0', x - cx, y, w, h, grow));
            }
            return result;
        }

        static readonly int[] Segments =
        {
            0b1111110, 0b0110000, 0b1101101, 0b1111001, 0b0110011, 0b1011011, 0b1011111, 0b1110000, 0b1111111, 0b1111011,
        };

        static float Digit(int d, float x, float y, float w, float h, float grow)
        {
            int mask = Segments[Mathf.Clamp(d, 0, 9)];
            float t = h * 0.13f + grow;          // stroke half-thickness ×2
            float hw = w / 2f, hh = h / 2f;
            float best = 0f;
            // a b c d e f g  (top, top-right, bottom-right, bottom, bottom-left, top-left, middle)
            if ((mask & 0b1000000) != 0) best = Mathf.Max(best, Segment(x, y, -hw, hh, hw, hh, t));
            if ((mask & 0b0100000) != 0) best = Mathf.Max(best, Segment(x, y, hw, hh, hw, 0f, t));
            if ((mask & 0b0010000) != 0) best = Mathf.Max(best, Segment(x, y, hw, 0f, hw, -hh, t));
            if ((mask & 0b0001000) != 0) best = Mathf.Max(best, Segment(x, y, -hw, -hh, hw, -hh, t));
            if ((mask & 0b0000100) != 0) best = Mathf.Max(best, Segment(x, y, -hw, 0f, -hw, -hh, t));
            if ((mask & 0b0000010) != 0) best = Mathf.Max(best, Segment(x, y, -hw, hh, -hw, 0f, t));
            if ((mask & 0b0000001) != 0) best = Mathf.Max(best, Segment(x, y, -hw, 0f, hw, 0f, t));
            // A "1" is a single centred stroke.
            if (d == 1) best = Segment(x, y, 0f, hh, 0f, -hh, t);
            return best;
        }

        static float Segment(float x, float y, float ax, float ay, float bx, float by, float thickness)
        {
            float px = x - ax, py = y - ay, dx = bx - ax, dy = by - ay;
            float len2 = dx * dx + dy * dy;
            float t = len2 > 0f ? Mathf.Clamp01((px * dx + py * dy) / len2) : 0f;
            float ex = px - dx * t, ey = py - dy * t;
            float dist = Mathf.Sqrt(ex * ex + ey * ey);
            return 1f - Smooth(thickness / 2f - 0.0015f, thickness / 2f + 0.0015f, dist);
        }

        // ------------------------------------------------------------------ knit normal map

        /// <summary>Tangent-space normal map of a fine knit (interlocking loops), tileable.</summary>
        public static Texture2D KnitNormal(int size)
        {
            var height = new float[size * size];
            const int loopsX = 128, loopsY = 96;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size * loopsX, v = y / (float)size * loopsY;
                    float row = Mathf.Floor(v);
                    float lu = Mathf.Repeat(u + (row % 2f) * 0.5f, 1f) - 0.5f;
                    float lv = Mathf.Repeat(v, 1f) - 0.5f;
                    // A "V" loop per cell plus a faint mesh hole pattern.
                    float loop = Mathf.Exp(-12f * (lu * lu * 4f + (lv - Mathf.Abs(lu) * 0.8f) * (lv - Mathf.Abs(lu) * 0.8f)));
                    float hole = Mathf.Exp(-60f * (lu * lu + (lv + 0.4f) * (lv + 0.4f)));
                    height[y * size + x] = loop - 0.5f * hole;
                }
            var px = new Color[size * size];
            const float strength = 2.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float hl = height[y * size + (x + size - 1) % size], hr = height[y * size + (x + 1) % size];
                    float hd = height[((y + size - 1) % size) * size + x], hu = height[((y + 1) % size) * size + x];
                    var n = new Vector3((hl - hr) * strength, (hd - hu) * strength, 1f).normalized;
                    px[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true);
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
