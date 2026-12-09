using System;
using System.Reflection;
using UnityEngine;

namespace Fifini.Runtime.Focus
{
    /// <summary>
    /// Finds the kicking player for the Player focus. In order:
    /// <list type="number">
    /// <item>an explicit override (<see cref="FocusDirector.KickerOverride"/>), if it is active;</item>
    /// <item>C2's <c>SetPieceDirector.Kicker</c>: the director already picks the highest-priority kicker, so C1's real
    /// player wins over the capsule placeholder, which C2 deactivates;</item>
    /// <item>an active GameObject named "Kicker".</item>
    /// </list>
    /// A kicker whose GameObject is inactive or whose component is disabled counts as missing, so the camera never
    /// frames a hidden placeholder.
    /// <c>SetPieceDirector</c> is read by reflection, so C3 compiles whether or not C2 is merged. Once both are on
    /// <c>main</c>, this can be replaced with a direct reference.
    /// </summary>
    public sealed class FocusKickerLocator
    {
        const string DirectorTypeName = "Fifini.Runtime.SetPieces.SetPieceDirector";
        const string FallbackName = "Kicker";

        Type _directorType;
        PropertyInfo _kickerProperty;
        bool _reflectionResolved;

        /// <summary>Where the current kicker came from: "override", "set-piece director", "by name" or null.</summary>
        public string Source { get; private set; }

        /// <summary>True if the object is alive, its GameObject is active and, for a Behaviour, the component is enabled.</summary>
        public static bool IsUsable(Component c)
        {
            if (c == null) return false;   // also catches destroyed objects (Unity's == null)
            if (c is Behaviour b) return b.isActiveAndEnabled;
            return c.gameObject.activeInHierarchy;
        }

        /// <summary>Returns the kicker's transform, or null if there is none usable.</summary>
        public Transform Find(Transform overrideKicker)
        {
            if (IsUsable(overrideKicker)) { Source = "override"; return overrideKicker; }

            var fromDirector = FromSetPieceDirector();
            if (fromDirector != null) { Source = "set-piece director"; return fromDirector.transform; }

            var go = GameObject.Find(FallbackName);   // only returns active objects
            if (go != null) { Source = "by name"; return go.transform; }

            Source = null;
            return null;
        }

        Component FromSetPieceDirector()
        {
            if (!_reflectionResolved)
            {
                _reflectionResolved = true;
                _directorType = typeof(FocusKickerLocator).Assembly.GetType(DirectorTypeName, false);
                _kickerProperty = _directorType?.GetProperty("Kicker", BindingFlags.Public | BindingFlags.Instance);
            }
            if (_directorType == null || _kickerProperty == null) return null;

            var director = UnityEngine.Object.FindFirstObjectByType(_directorType) as Behaviour;
            if (director == null || !director.isActiveAndEnabled) return null;

            object kicker;
            try { kicker = _kickerProperty.GetValue(director); }
            catch (Exception) { return null; }
            var component = kicker as Component;
            return IsUsable(component) ? component : null;
        }
    }
}
