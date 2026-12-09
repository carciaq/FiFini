using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// Uploads the active spot and point lights (e.g. B4's floodlights) to global shader arrays read by the grass
    /// shaders (<c>GrassLighting.hlsl</c>, <c>FifiniGrassAdditionalLights</c>).
    ///
    /// Why not URP's own additional-light loop: the grass is drawn procedurally (RenderPrimitivesIndirect), and in the
    /// Forward renderer URP only fills the per-object light list for renderers, so procedural draws see no additional
    /// lights. Shadows from these lights are not applied to the grass (the main light's shadows still are).
    /// Installs itself when play mode starts; no scene object needed.
    /// </summary>
    public static class GrassAdditionalLights
    {
        public const int MaxLights = 8;   // keep in sync with FIFINI_GRASS_MAX_LIGHTS in GrassLighting.hlsl

        static readonly int CountId = Shader.PropertyToID("_FifiniGrassLightCount");
        static readonly int PositionId = Shader.PropertyToID("_FifiniGrassLightPosition");
        static readonly int ColorId = Shader.PropertyToID("_FifiniGrassLightColor");
        static readonly int DirectionId = Shader.PropertyToID("_FifiniGrassLightDirection");
        static readonly int SpotId = Shader.PropertyToID("_FifiniGrassLightSpot");

        static readonly Vector4[] Positions = new Vector4[MaxLights];
        static readonly Vector4[] Colors = new Vector4[MaxLights];
        static readonly Vector4[] Directions = new Vector4[MaxLights];
        static readonly Vector4[] Spots = new Vector4[MaxLights];
        static readonly List<Light> Lights = new List<Light>();

        static float _nextScan;
        static int _lastFrame = -1;
        static bool _installed;

        /// <summary>Lights uploaded in the last frame.</summary>
        public static int ActiveCount { get; private set; }

        /// <summary>Seconds between scans for lights that were created or destroyed.</summary>
        public static float RescanInterval = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (_installed) return;
            _installed = true;
            _nextScan = 0f;
            RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
            Application.quitting += Uninstall;
        }

        static void Uninstall()
        {
            if (!_installed) return;
            _installed = false;
            RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
            Application.quitting -= Uninstall;
            Lights.Clear();
            Shader.SetGlobalFloat(CountId, 0f);
        }

        static void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (_lastFrame == Time.frameCount) return;   // once per frame, whatever the camera count
            _lastFrame = Time.frameCount;
            Upload();
        }

        /// <summary>Collects up to <see cref="MaxLights"/> enabled spot/point lights and sets the globals.</summary>
        public static void Upload()
        {
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + Mathf.Max(0.1f, RescanInterval);
                Lights.Clear();
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Spot || l.type == LightType.Point) Lights.Add(l);
            }

            int n = 0;
            for (int i = 0; i < Lights.Count && n < MaxLights; i++)
            {
                var l = Lights[i];
                if (l == null || !l.isActiveAndEnabled || l.intensity <= 0f || l.range <= 0f) continue;

                var t = l.transform;
                Vector3 p = t.position;
                Positions[n] = new Vector4(p.x, p.y, p.z, 1f / (l.range * l.range));

                Color c = l.color.linear * l.intensity;
                Colors[n] = new Vector4(c.r, c.g, c.b, 0f);

                Vector3 d = -t.forward;   // URP convention: spot direction points from the light's target back to it
                Directions[n] = new Vector4(d.x, d.y, d.z, 0f);

                if (l.type == LightType.Spot)
                {
                    // URP's spot attenuation: saturate(dot(spotDir, L) * x + y)²
                    float cosOuter = Mathf.Cos(Mathf.Deg2Rad * l.spotAngle * 0.5f);
                    float cosInner = Mathf.Cos(Mathf.Deg2Rad * Mathf.Max(0f, l.innerSpotAngle) * 0.5f);
                    float invRange = 1f / Mathf.Max(cosInner - cosOuter, 0.001f);
                    Spots[n] = new Vector4(invRange, -cosOuter * invRange, 1f, 0f);
                }
                else
                {
                    Spots[n] = new Vector4(0f, 1f, 0f, 0f);   // point light: factor = saturate(0 + 1)² = 1
                }
                n++;
            }

            ActiveCount = n;
            Shader.SetGlobalFloat(CountId, n);
            Shader.SetGlobalVectorArray(PositionId, Positions);
            Shader.SetGlobalVectorArray(ColorId, Colors);
            Shader.SetGlobalVectorArray(DirectionId, Directions);
            Shader.SetGlobalVectorArray(SpotId, Spots);
        }
    }
}
