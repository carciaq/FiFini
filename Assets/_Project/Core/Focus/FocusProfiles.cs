using System;
using Fifini.Core.Settings;

namespace Fifini.Core.Focus
{
    /// <summary>What one focus mode does: its camera, the debug overlays it switches on and its slow-motion factor.</summary>
    public sealed class FocusProfile
    {
        public FocusProfile(FocusTarget target, string cameraName, DebugOverlays overlays, float timeScale, float fieldOfView)
        {
            Target = target;
            CameraName = cameraName;
            Overlays = overlays;
            TimeScale = timeScale;
            FieldOfView = fieldOfView;
        }

        public FocusTarget Target { get; }

        /// <summary>Name of the camera in the CameraRig (null for <see cref="FocusTarget.Full"/>).</summary>
        public string CameraName { get; }

        /// <summary>Overlays added on top of the user's own choice while this focus is active.</summary>
        public DebugOverlays Overlays { get; }

        /// <summary>Upper bound for <c>SimSettings.TimeScale</c> while active (1 = no slow motion).</summary>
        public float TimeScale { get; }

        /// <summary>Vertical field of view of the focus camera, degrees.</summary>
        public float FieldOfView { get; }

        public bool HasCamera => CameraName != null;
    }

    /// <summary>The table of focus modes (step 49). One entry per <see cref="FocusTarget"/>.</summary>
    public static class FocusProfiles
    {
        /// <summary>Prefix of every focus camera name in the CameraRig ("Focus · Flag", ...).</summary>
        public const string CameraPrefix = "Focus · ";

        static readonly FocusProfile[] Table =
        {
            new FocusProfile(FocusTarget.Full, null, DebugOverlays.None, 1f, 0f),
            new FocusProfile(FocusTarget.Flag, CameraPrefix + "Flag",
                DebugOverlays.Springs | DebugOverlays.PinnedParticles | DebugOverlays.WindVectors, 1f, 40f),
            new FocusProfile(FocusTarget.Net, CameraPrefix + "Net",
                DebugOverlays.Springs | DebugOverlays.Colliders, 0.4f, 55f),
            new FocusProfile(FocusTarget.Player, CameraPrefix + "Player",
                DebugOverlays.Skeleton | DebugOverlays.Colliders, 1f, 38f),
            new FocusProfile(FocusTarget.Ball, CameraPrefix + "Ball",
                DebugOverlays.BallForces | DebugOverlays.Trajectory, 0.5f, 45f),
            new FocusProfile(FocusTarget.Grass, CameraPrefix + "Grass",
                DebugOverlays.WindVectors, 1f, 50f),
        };

        public static int Count => Table.Length;

        /// <summary>The profile of <paramref name="target"/> (searched by value, so the enum order doesn't matter);
        /// Full view's profile for an unknown value.</summary>
        public static FocusProfile Get(FocusTarget target)
        {
            for (int i = 0; i < Table.Length; i++)
                if (Table[i].Target == target) return Table[i];
            return Table[0];
        }

        /// <summary>Finds the focus whose camera has this name (case-insensitive). False for any other camera.</summary>
        public static bool TryGetByCameraName(string cameraName, out FocusTarget target)
        {
            if (!string.IsNullOrEmpty(cameraName))
            {
                for (int i = 0; i < Table.Length; i++)
                {
                    if (Table[i].CameraName != null &&
                        string.Equals(Table[i].CameraName, cameraName, StringComparison.OrdinalIgnoreCase))
                    {
                        target = Table[i].Target;
                        return true;
                    }
                }
            }
            target = FocusTarget.Full;
            return false;
        }

        public static bool IsFocusCamera(string cameraName) => TryGetByCameraName(cameraName, out _);
    }
}
