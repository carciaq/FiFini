using UnityEngine;

namespace Fifini.Runtime.Shared
{
    /// <summary>
    /// Uploads the pitch-marking geometry as shader globals (<c>_FifiniPitchLine*</c>, read by
    /// <c>Rendering/Shared/FifiniPitchLines.hlsl</c>) so systems other than the pitch ground, such as the grass
    /// blades, can paint the lines too. The values are copied from the material that uses <c>Fifini/PitchGround</c>
    /// (B4 writes them there from PitchGeometry), so the ground and the grass always agree. Until a pitch material is
    /// found the globals stay "disabled" and the mask is 0.
    /// </summary>
    public static class PitchLineGlobals
    {
        const string PitchShaderName = "Fifini/PitchGround";
        const float RescanInterval = 1f;

        static readonly int Params0 = Shader.PropertyToID("_FifiniPitchLineParams0");
        static readonly int Params1 = Shader.PropertyToID("_FifiniPitchLineParams1");
        static readonly int Params2 = Shader.PropertyToID("_FifiniPitchLineParams2");
        static readonly int Params3 = Shader.PropertyToID("_FifiniPitchLineParams3");
        static readonly int LineColor = Shader.PropertyToID("_FifiniPitchLineColor");

        static Material _material;
        static float _nextScan;
        static bool _installed;

        /// <summary>True once the globals hold values copied from a pitch material.</summary>
        public static bool Uploaded { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (_installed) return;
            _installed = true;
            _material = null;
            _nextScan = 0f;
            Uploaded = false;
            Shader.SetGlobalVector(Params0, Vector4.zero);
            Application.onBeforeRender += Refresh;
        }

        /// <summary>
        /// Copies the values from the pitch material (searched at most once per second until found). Cheap: a few
        /// SetGlobalVector calls per frame, so material tweaks in the Inspector show up on the grass immediately.
        /// </summary>
        public static void Refresh()
        {
            if (_material == null)
            {
                if (Time.unscaledTime < _nextScan) return;
                _nextScan = Time.unscaledTime + RescanInterval;
                _material = FindPitchMaterial();
                if (_material == null)
                {
                    if (Uploaded) Shader.SetGlobalVector(Params0, Vector4.zero);
                    Uploaded = false;
                    return;
                }
            }
            Upload(_material);
        }

        /// <summary>Uploads the values of <paramref name="m"/> (a Fifini/PitchGround material).</summary>
        public static void Upload(Material m)
        {
            if (m == null) return;
            Shader.SetGlobalVector(Params0, new Vector4(Get(m, "_PitchHalfWidth", 34f), Get(m, "_PitchLength", 105f),
                                                        Get(m, "_LineWidth", 0.12f), 1f));
            Shader.SetGlobalVector(Params1, new Vector4(Get(m, "_GoalAreaDepth", 5.5f), Get(m, "_GoalAreaHalfWidth", 9.16f),
                                                        Get(m, "_PenaltyAreaDepth", 16.5f),
                                                        Get(m, "_PenaltyAreaHalfWidth", 20.16f)));
            Shader.SetGlobalVector(Params2, new Vector4(Get(m, "_PenaltySpotDistance", 11f), Get(m, "_PenaltyArcRadius", 9.15f),
                                                        Get(m, "_CornerArcRadius", 1f), Get(m, "_CentreCircleRadius", 9.15f)));
            Shader.SetGlobalVector(Params3, new Vector4(Get(m, "_SpotRadius", 0.11f), Get(m, "_LineWear", 0f),
                                                        Get(m, "_LineBrightness", 1f), 0f));
            Color c = m.HasProperty("_LineColor") ? m.GetColor("_LineColor") : new Color(0.95f, 0.95f, 0.92f);
            Shader.SetGlobalVector(LineColor, (Vector4)c.linear);
            Uploaded = true;
        }

        static float Get(Material m, string name, float fallback) => m.HasProperty(name) ? m.GetFloat(name) : fallback;

        static Material FindPitchMaterial()
        {
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var m = r.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name == PitchShaderName) return m;
            }
            return null;
        }
    }
}
