using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// Writes the advertising-board atlas (PNG) procedurally: <see cref="Rows"/> boards stacked vertically, each a
    /// colour gradient with generic text drawn with a built-in 5×7 pixel font (no real brands), plus one dark row
    /// for the board backs. Created once; delete the PNG to regenerate.
    /// </summary>
    public static class AdBoardTexture
    {
        public const string Path = SceneAssets.EnvironmentTextures + "/AdBoards.png";
        public const int Width = 1024;
        public const int RowHeight = 128;

        /// <summary>Board designs: text, background top / bottom, text colour.</summary>
        static readonly (string text, Color32 top, Color32 bottom, Color32 ink)[] Ads =
        {
            ("FIFINI", new Color32(10, 40, 110, 255), new Color32(5, 20, 70, 255), new Color32(255, 255, 255, 255)),
            ("VISUAL COMPUTING", new Color32(240, 240, 240, 255), new Color32(200, 205, 210, 255), new Color32(20, 30, 60, 255)),
            ("MASS-SPRING CLOTH", new Color32(200, 30, 30, 255), new Color32(130, 10, 15, 255), new Color32(255, 240, 220, 255)),
            ("MAGNUS EFFECT", new Color32(20, 20, 24, 255), new Color32(40, 40, 46, 255), new Color32(250, 200, 30, 255)),
            ("WIND FIELD", new Color32(0, 140, 120, 255), new Color32(0, 90, 80, 255), new Color32(255, 255, 255, 255)),
            ("PBR SHADING", new Color32(250, 150, 20, 255), new Color32(210, 90, 10, 255), new Color32(25, 20, 20, 255)),
            ("FAIR PLAY", new Color32(30, 90, 200, 255), new Color32(20, 50, 140, 255), new Color32(255, 255, 255, 255)),
        };

        /// <summary>Total rows including the dark back row (always the last one).</summary>
        public static int Rows => Ads.Length + 1;
        public static int AdCount => Ads.Length;
        public static int Height => NextPow2(Rows * RowHeight);

        /// <summary>UV rectangle (v range) of ad <paramref name="index"/>; index = AdCount gives the dark row.</summary>
        public static Vector2 RowV(int index)
        {
            float h = Height;
            // Row 0 at the top of the image; texture v = 0 at the bottom.
            float top = 1f - index * RowHeight / h;
            float bottom = 1f - (index + 1) * RowHeight / h;
            float pad = 2f / h;
            return new Vector2(bottom + pad, top - pad);
        }

        public static Texture2D LoadOrCreate()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Path);
            if (tex != null) return tex;

            SceneAssets.EnsureFolder(SceneAssets.EnvironmentTextures);
            int height = Height;
            var pixels = new Color32[Width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(12, 12, 14, 255);

            for (int a = 0; a < Ads.Length; a++) DrawAd(pixels, height, a);

            var img = new Texture2D(Width, height, TextureFormat.RGBA32, false);
            img.SetPixels32(pixels);
            img.Apply();
            File.WriteAllBytes(Path, img.EncodeToPNG());
            Object.DestroyImmediate(img);

            AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(Path) as TextureImporter;
            if (importer != null)
            {
                importer.sRGBTexture = true;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.anisoLevel = 8;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(Path);
        }

        static void DrawAd(Color32[] pixels, int height, int index)
        {
            var (text, top, bottom, ink) = Ads[index];
            // Image rows are stored bottom-up: row `index` from the top spans y in [y0, y0 + RowHeight).
            int y0 = height - (index + 1) * RowHeight;
            for (int y = 0; y < RowHeight; y++)
            {
                Color32 c = Color32.Lerp(bottom, top, y / (float)(RowHeight - 1));
                for (int x = 0; x < Width; x++)
                {
                    // Subtle diagonal accent band on the right.
                    bool accent = ((x + y * 2) / 24) % 9 == 0 && x > Width * 0.8f;
                    pixels[(y0 + y) * Width + x] = accent ? Color32.Lerp(c, ink, 0.25f) : c;
                }
            }

            int glyphW = 5, glyphH = 7, spacing = 1;
            int cols = text.Length * (glyphW + spacing) - spacing;
            int scale = Mathf.Clamp(Mathf.Min((Width - 96) / Mathf.Max(1, cols), (RowHeight - 24) / glyphH), 2, 14);
            int textW = cols * scale, textH = glyphH * scale;
            int startX = (Width - textW) / 2;
            int startY = y0 + (RowHeight - textH) / 2;

            int cx = startX;
            foreach (char ch in text)
            {
                if (Glyphs.TryGetValue(char.ToUpperInvariant(ch), out var rows))
                {
                    for (int gy = 0; gy < glyphH; gy++)
                    for (int gx = 0; gx < glyphW; gx++)
                    {
                        if (rows[gy][gx] != '#') continue;
                        // Glyph row 0 is the top: flip into bottom-up image rows.
                        int py0 = startY + (glyphH - 1 - gy) * scale;
                        int px0 = cx + gx * scale;
                        for (int sy = 0; sy < scale; sy++)
                        for (int sx = 0; sx < scale; sx++)
                        {
                            int px = px0 + sx, py = py0 + sy;
                            if (px >= 0 && px < Width && py >= 0 && py < height) pixels[py * Width + px] = ink;
                        }
                    }
                }
                cx += (glyphW + spacing) * scale;
            }
        }

        static int NextPow2(int v)
        {
            int p = 1;
            while (p < v) p <<= 1;
            return p;
        }

        static readonly Dictionary<char, string[]> Glyphs = new Dictionary<char, string[]>
        {
            ['A'] = new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['B'] = new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
            ['C'] = new[] { ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###." },
            ['D'] = new[] { "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####." },
            ['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
            ['F'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#...." },
            ['G'] = new[] { ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".####" },
            ['H'] = new[] { "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['I'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####" },
            ['J'] = new[] { "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##.." },
            ['K'] = new[] { "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#" },
            ['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
            ['M'] = new[] { "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#" },
            ['N'] = new[] { "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#" },
            ['O'] = new[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['P'] = new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
            ['Q'] = new[] { ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#" },
            ['R'] = new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" },
            ['S'] = new[] { ".####", "#....", "#....", ".###.", "....#", "....#", "####." },
            ['T'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." },
            ['U'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['V'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." },
            ['W'] = new[] { "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "#.#.#", ".#.#." },
            ['X'] = new[] { "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#" },
            ['Y'] = new[] { "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." },
            ['Z'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####" },
            ['-'] = new[] { ".....", ".....", ".....", "#####", ".....", ".....", "....." },
            ['!'] = new[] { "..#..", "..#..", "..#..", "..#..", "..#..", ".....", "..#.." },
            [' '] = new[] { ".....", ".....", ".....", ".....", ".....", ".....", "....." },
        };
    }
}
