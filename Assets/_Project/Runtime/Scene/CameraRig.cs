using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// Holds the game's Cinemachine cameras (<see cref="Overview"/>, <see cref="Aim"/>, <see cref="Flight"/>,
    /// <see cref="Goal"/>) and the <see cref="CinemachineBrain"/> on the main camera, and switches between them by
    /// priority: the active one gets <see cref="ActivePriority"/>, the others <see cref="InactivePriority"/>; the brain
    /// blends. <c>GameCameraDirector</c> (Runtime/Game/Cameras) decides which one is live per game phase and places
    /// them; nothing else should switch cameras.
    /// <para><see cref="Activate(string, CinemachineBlendDefinition)"/> sets the brain's default blend just before the
    /// switch, so each transition can have its own blend (or a cut) without a blender-settings asset.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraRig : MonoBehaviour
    {
        /// <summary>Calm wide shot / slow swing for menus, level cards and game over.</summary>
        public const string Overview = "Overview";
        /// <summary>Static, behind the ball, framing ball + goal mouth (the swipe uses this camera's orientation).</summary>
        public const string Aim = "Aim";
        /// <summary>Follows the ball from behind/above with damping.</summary>
        public const string Flight = "Flight";
        /// <summary>Behind the net on the side the ball went in.</summary>
        public const string Goal = "Goal";

        [Serializable]
        public sealed class Entry
        {
            public string name;
            public CinemachineCamera camera;
        }

        [SerializeField] List<Entry> cameras = new List<Entry>();
        [Tooltip("Brain on the main camera (default: the one on Camera.main).")]
        [SerializeField] CinemachineBrain brain;
        [SerializeField] int startIndex;
        [SerializeField] int activePriority = 20;
        [SerializeField] int inactivePriority = 0;

        public static CameraRig Instance { get; private set; }

        public int ActiveIndex { get; private set; } = -1;
        public int Count => cameras.Count;
        public int ActivePriority => activePriority;
        public int InactivePriority => inactivePriority;

        public CinemachineCamera ActiveCamera =>
            ActiveIndex >= 0 && ActiveIndex < cameras.Count ? cameras[ActiveIndex].camera : null;

        public string ActiveName => ActiveIndex >= 0 && ActiveIndex < cameras.Count ? cameras[ActiveIndex].name : null;

        /// <summary>The brain that blends the rig's cameras (on the main camera, which stays <c>Camera.main</c>).</summary>
        public CinemachineBrain Brain
        {
            get
            {
                if (brain == null)
                {
                    var main = Camera.main;
                    if (main != null) brain = main.GetComponent<CinemachineBrain>();
                }
                return brain;
            }
            set => brain = value;
        }

        /// <summary>Raised after the active camera changed: (index, name).</summary>
        public event Action<int, string> ActiveCameraChanged;

        public string GetName(int index) => cameras[index].name;
        public CinemachineCamera GetCamera(int index) => cameras[index].camera;

        /// <summary>The camera registered under <paramref name="cameraName"/>, or null.</summary>
        public CinemachineCamera Get(string cameraName)
        {
            int i = IndexOf(cameraName);
            return i >= 0 ? cameras[i].camera : null;
        }

        /// <summary>Adds a camera to the rig (used by the scene build step).</summary>
        public void Add(string cameraName, CinemachineCamera cam)
        {
            cameras.Add(new Entry { name = cameraName, camera = cam });
        }

        public int IndexOf(string cameraName)
        {
            for (int i = 0; i < cameras.Count; i++)
                if (string.Equals(cameras[i].name, cameraName, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Makes <paramref name="cameraName"/> live with the brain's current default blend. Returns false for
        /// an unknown name (e.g. the removed "Broadcast" / "Behind goal" cameras: such calls do nothing).</summary>
        public bool Activate(string cameraName)
        {
            int i = IndexOf(cameraName);
            if (i < 0) return false;
            Activate(i);
            return true;
        }

        /// <summary>Makes <paramref name="cameraName"/> live, blending with <paramref name="blend"/>
        /// (<see cref="CinemachineBlendDefinition.Styles.Cut"/> for an instant switch).</summary>
        public bool Activate(string cameraName, CinemachineBlendDefinition blend)
        {
            int i = IndexOf(cameraName);
            if (i < 0) return false;
            var b = Brain;
            if (b != null) b.DefaultBlend = blend;
            Activate(i);
            return true;
        }

        public void Activate(int index)
        {
            if (cameras.Count == 0) return;
            index = Mathf.Clamp(index, 0, cameras.Count - 1);

            for (int i = 0; i < cameras.Count; i++)
            {
                var cam = cameras[i].camera;
                if (cam == null) continue;
                cam.Priority = i == index ? activePriority : inactivePriority;
            }
            bool changed = index != ActiveIndex;
            ActiveIndex = index;
            if (changed) ActiveCameraChanged?.Invoke(index, cameras[index].name);
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // The game camera director may already have picked a camera in its OnEnable; don't override it.
        void Start()
        {
            if (ActiveIndex < 0) Activate(startIndex);
        }
    }
}
