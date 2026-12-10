using System;
using System.Collections.Generic;
using System.Reflection;
using Fifini.Core.Cloth;
using Fifini.Core.Time;
using UnityEngine;

namespace Fifini.Runtime.Diagnostics
{
    /// <summary>Counters shown by the perf HUD (<see cref="PerfHudSource"/>, F9). Systems add to them in <see cref="IHudStatsSource.CollectHudStats"/>.</summary>
    public sealed class HudStats
    {
        public int Particles;
        public int Springs;
        public int Blades;
        /// <summary>Extra "name: value" lines.</summary>
        public readonly List<KeyValuePair<string, string>> Extra = new List<KeyValuePair<string, string>>();

        public void Clear()
        {
            Particles = 0;
            Springs = 0;
            Blades = 0;
            Extra.Clear();
        }
    }

    /// <summary>
    /// Implement on any MonoBehaviour to feed the perf HUD (e.g. the grass system's blade count). Defined here so it doesn't
    /// depend on other workstreams' types.
    /// </summary>
    public interface IHudStatsSource
    {
        void CollectHudStats(HudStats stats);
    }

    /// <summary>
    /// Gathers <see cref="HudStats"/>: cloth particles and springs from the host's replayables (stage-A
    /// <see cref="ClothSystem"/>), every <see cref="IHudStatsSource"/> in the scene, and — until the grass implements
    /// the interface — the public <c>CandidateBlades</c> property of a component named <c>GrassSystem</c>, read by
    /// reflection so this assembly doesn't need the grass types.
    /// </summary>
    public sealed class HudStatsCollector
    {
        readonly List<IHudStatsSource> _sources = new List<IHudStatsSource>();
        readonly List<(Component component, PropertyInfo property)> _bladeProbes = new List<(Component, PropertyInfo)>();
        float _nextScan;

        public HudStats Stats { get; } = new HudStats();

        public float RescanInterval { get; set; } = 2f;

        public HudStats Collect(IReadOnlyList<IReplayable> replayables)
        {
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + Mathf.Max(0.25f, RescanInterval);
                Rescan();
            }

            Stats.Clear();
            if (replayables != null)
            {
                for (int i = 0; i < replayables.Count; i++)
                {
                    if (replayables[i] is ClothSystem cloth)
                    {
                        Stats.Particles += cloth.ParticleCount;
                        Stats.Springs += cloth.Springs.Count;
                    }
                }
            }
            for (int i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source is UnityEngine.Object o && o == null) continue;
                source.CollectHudStats(Stats);
            }
            if (Stats.Blades == 0)
            {
                foreach (var (component, property) in _bladeProbes)
                {
                    if (component == null || !(component is Behaviour b) || !b.isActiveAndEnabled) continue;
                    try
                    {
                        if (property.GetValue(component) is int blades) Stats.Blades += blades;
                    }
                    catch (Exception)
                    {
                        // ignore: the probe is best effort
                    }
                }
            }
            return Stats;
        }

        void Rescan()
        {
            _sources.Clear();
            _bladeProbes.Clear();
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb is IHudStatsSource source)
                {
                    _sources.Add(source);
                    continue;
                }
                var type = mb.GetType();
                if (type.Name != "GrassSystem") continue;
                var prop = type.GetProperty("CandidateBlades", BindingFlags.Instance | BindingFlags.Public);
                if (prop != null && prop.PropertyType == typeof(int) && prop.GetIndexParameters().Length == 0)
                    _bladeProbes.Add((mb, prop));
            }
        }
    }
}
