using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Fifini.Runtime.UI
{
    /// <summary>
    /// Requests the UI raises for features owned by other workstreams. Set pieces (C2) subscribe to these to start
    /// ball placement, target picking or the kick; the UI shows the buttons as unavailable while nobody listens.
    /// </summary>
    public static class SetPieceUIHooks
    {
        /// <summary>"Place ball" pressed: start the placement mode (click on the pitch).</summary>
        public static event Action PlacementRequested;

        /// <summary>"Pick target" pressed: start the target mode (click in the goal mouth).</summary>
        public static event Action TargetPickRequested;

        /// <summary>"Kick" pressed: play the configured set piece (SimSettings.SetPiece).</summary>
        public static event Action KickRequested;

        public static bool HasPlacement => PlacementRequested != null;
        public static bool HasTargetPick => TargetPickRequested != null;
        public static bool HasKick => KickRequested != null;

        public static void RequestPlacement() => PlacementRequested?.Invoke();
        public static void RequestTargetPick() => TargetPickRequested?.Invoke();
        public static void RequestKick() => KickRequested?.Invoke();
    }

    /// <summary>
    /// Lets the UI list and switch the scene cameras without referencing the camera rig's type (B4). It looks for a
    /// component named <c>CameraRig</c> with <c>int Count</c>, <c>int ActiveIndex</c>, <c>string GetName(int)</c> and
    /// <c>void Activate(int)</c>, and calls them by reflection. Replace with an interface once B4 is merged.
    /// </summary>
    public sealed class CameraSelectorProbe
    {
        Component _rig;
        PropertyInfo _count, _active;
        MethodInfo _getName, _activate;
        float _nextScan;

        public bool Available => _rig != null;

        public int Count => Available ? (int)_count.GetValue(_rig) : 0;

        public int ActiveIndex => Available ? (int)_active.GetValue(_rig) : -1;

        public string GetName(int index) => Available ? _getName.Invoke(_rig, new object[] { index }) as string : null;

        public void Activate(int index)
        {
            if (Available) _activate.Invoke(_rig, new object[] { index });
        }

        /// <summary>Camera names (empty when no rig is found).</summary>
        public List<string> Names()
        {
            var list = new List<string>();
            int n = Count;
            for (int i = 0; i < n; i++) list.Add(GetName(i) ?? $"Camera {i + 1}");
            return list;
        }

        /// <summary>Looks for the rig at most once per <paramref name="interval"/> seconds. True if it was found now.</summary>
        public bool Refresh(float interval = 2f)
        {
            if (_rig != null) return false;
            if (Time.unscaledTime < _nextScan) return false;
            _nextScan = Time.unscaledTime + interval;
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                var type = mb.GetType();
                if (type.Name != "CameraRig") continue;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
                var count = type.GetProperty("Count", flags);
                var active = type.GetProperty("ActiveIndex", flags);
                var getName = type.GetMethod("GetName", flags, null, new[] { typeof(int) }, null);
                var activate = type.GetMethod("Activate", flags, null, new[] { typeof(int) }, null);
                if (count == null || active == null || getName == null || activate == null) continue;
                if (count.PropertyType != typeof(int) || active.PropertyType != typeof(int)) continue;
                _rig = mb;
                _count = count;
                _active = active;
                _getName = getName;
                _activate = activate;
                return true;
            }
            return false;
        }
    }
}
