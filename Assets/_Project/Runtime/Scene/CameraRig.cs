using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// Switches between the scene's Cinemachine cameras (broadcast, pitch-side, behind goal) by priority:
    /// the active one gets <see cref="ActivePriority"/>, the others <see cref="InactivePriority"/>, and the
    /// CinemachineBrain on the main camera blends between them. Other systems (the set-piece director) call
    /// <see cref="Activate(int)"/> / <see cref="Activate(string)"/>; a camera with a higher priority than
    /// <see cref="ActivePriority"/> still wins.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraRig : MonoBehaviour
    {
        [Serializable]
        public sealed class Entry
        {
            public string name;
            public CinemachineCamera camera;
        }

        [SerializeField] List<Entry> cameras = new List<Entry>();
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

        /// <summary>Raised after the active camera changed: (index, name).</summary>
        public event Action<int, string> ActiveCameraChanged;

        public string GetName(int index) => cameras[index].name;
        public CinemachineCamera GetCamera(int index) => cameras[index].camera;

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

        public bool Activate(string cameraName)
        {
            int i = IndexOf(cameraName);
            if (i < 0) return false;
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

        public void Next() => Activate(cameras.Count == 0 ? 0 : (ActiveIndex + 1) % cameras.Count);

        void Awake()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start() => Activate(startIndex);
    }
}
