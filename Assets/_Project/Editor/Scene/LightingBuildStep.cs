using System.Collections.Generic;
using Fifini.Runtime.Stadium;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// B4 · 140: key light (the core "Sun", refined: soft cascaded shadows), trilight ambient, haze, a realtime
    /// box-projected reflection probe over the pitch, and the <see cref="LightingPresets"/> component that switches
    /// Day / Floodlit (the game uses Day) using the floodlight towers built by <see cref="StadiumBuildStep"/>.
    /// </summary>
    public sealed class LightingBuildStep : ISceneBuildStep
    {
        public int Order => 140;
        public string Name => "B4 Lighting (sun/floodlights, probe, presets)";

        public void Build(SceneBuildContext ctx)
        {
            Light key = null;
            if (ctx.TryGet(SceneKeys.Sun, out var sunGo) && sunGo != null) key = sunGo.GetComponent<Light>();
            if (key == null)
            {
                sunGo = ctx.Create("Sun", ctx.Lighting);
                key = sunGo.AddComponent<Light>();
                key.type = LightType.Directional;
                ctx.Register(SceneKeys.Sun, sunGo);
            }
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.9f;
            key.shadowNearPlane = 0.2f;
            key.lightmapBakeType = LightmapBakeType.Realtime;
            RenderSettings.sun = key;

            var probeGo = ctx.Create("Reflection Probe", ctx.Lighting);
            probeGo.transform.localPosition = new Vector3(0f, 4f, StadiumLayout.PitchLength * 0.5f);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            probe.size = new Vector3(StadiumLayout.HalfWidth * 2f + 100f, 70f, StadiumLayout.PitchLength + 100f);
            probe.center = new Vector3(0f, 25f, 0f);
            probe.boxProjection = true;
            probe.resolution = 256;
            probe.hdr = true;
            probe.importance = 1;
            probe.intensity = 1f;
            probe.nearClipPlane = 0.3f;
            probe.farClipPlane = 500f;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;

            var lights = new List<Light>();
            var lamps = new List<Renderer>();
            if (ctx.TryGet(StadiumBuildStep.FloodlightsKey, out var towers) && towers != null)
            {
                foreach (var l in towers.GetComponentsInChildren<Light>(true)) lights.Add(l);
                foreach (var r in towers.GetComponentsInChildren<Renderer>(true))
                    if (r.gameObject.name == "Lamp Panel") lamps.Add(r);
            }

            var presetsGo = ctx.Create("Lighting Presets", ctx.Lighting);
            var presets = presetsGo.AddComponent<LightingPresets>();
            presets.key = key;
            presets.floodlights = lights.ToArray();
            presets.lampRenderers = lamps.ToArray();
            presets.reflectionProbe = probe;
            presets.day = new LightingPresets.Preset
            {
                keyColor = new Color(1f, 0.95f, 0.87f),
                keyIntensity = 1.9f,
                // Sun behind the broadcast camera (−X side), high enough that the main stand's roof only shades
                // the far side of the run-off and the touchline.
                keyEuler = new Vector3(48f, 110f, 0f),
                shadowStrength = 0.9f,
                skyExposure = 1.2f,
                skyTint = new Color(0.5f, 0.52f, 0.56f),
                ambientSky = new Color(0.52f, 0.62f, 0.78f),
                ambientEquator = new Color(0.42f, 0.45f, 0.42f),
                ambientGround = new Color(0.16f, 0.2f, 0.12f),
                fogColor = new Color(0.68f, 0.74f, 0.8f),
                fogDensity = 0.0011f,
                floodlightIntensity = 0f,
                lampEmission = 0.4f,
            };
            presets.Apply(LightingMood.Day);
        }
    }
}
