using System.Collections.Generic;
using UnityEngine;

namespace Fifini.EditorTools
{
    /// <summary>Shared state passed to every <see cref="ISceneBuildStep"/>: well-known parent objects and a registry
    /// so later steps can find what earlier steps created.</summary>
    public sealed class SceneBuildContext
    {
        readonly Dictionary<string, GameObject> _objects = new Dictionary<string, GameObject>();

        /// <summary>Root containers created before any step runs.</summary>
        public Transform Simulation, Environment, Pitch, Goal, Props, Characters, Cameras, Lighting, UI;

        public void Register(string key, GameObject go) => _objects[key] = go;

        public bool TryGet(string key, out GameObject go) => _objects.TryGetValue(key, out go);

        public GameObject Get(string key) => _objects.TryGetValue(key, out var go) ? go : null;

        public GameObject Create(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }
    }

    /// <summary>Well-known registry keys. Add new ones here only through the integration branch.</summary>
    public static class SceneKeys
    {
        public const string SimulationHost = "SimulationHost";
        public const string Sun = "Sun";
        public const string MainCamera = "MainCamera";
        public const string Ground = "Ground";
        public const string GoalFrame = "GoalFrame";
        public const string GoalNet = "GoalNet";
        public const string CornerFlag = "CornerFlag";
        public const string Ball = "Ball";
        public const string Grass = "Grass";
        public const string Kicker = "Kicker";
        public const string Goalkeeper = "Goalkeeper";
        public const string UIRoot = "UIRoot";
    }
}
