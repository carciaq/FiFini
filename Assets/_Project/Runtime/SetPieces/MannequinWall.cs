using System;
using System.Collections.Generic;
using Fifini.Core.SetPieces;
using Fifini.Core.Time;
using Fifini.Runtime.Shading;
using UnityEngine;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>
    /// Placeholder wall: one capsule per player, created on demand, lifted together by the jump height.
    /// Records the jump height for the replay.
    /// </summary>
    public sealed class MannequinWall : MonoBehaviour, ISetPieceWallVisual, ISimulated, IReplayable, IPlaceholderActor
    {
        [SerializeField] Material bodyMaterial;
        [SerializeField] Color bodyColor = new Color(0.2f, 0.35f, 0.85f);
        [SerializeField] float height = 1.82f;
        [SerializeField] float radius = 0.24f;

        readonly List<Transform> _players = new List<Transform>();
        readonly List<Vector3> _feet = new List<Vector3>();
        float _jump;
        SimulationHost _host;
        bool _registered;

        public Material BodyMaterial { get => bodyMaterial; set => bodyMaterial = value; }
        public int Priority => 0;
        public string ReplayId => "setpiece-wall";
        public int StateSize => 1;

        void OnEnable() => TryRegister();

        void OnDisable()
        {
            if (_registered && _host != null) _host.Unregister(this, this);
            _registered = false;
        }

        void Update()
        {
            if (!_registered) TryRegister();
        }

        void TryRegister()
        {
            if (_registered) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return;
            _host.Register(this, this);
            _registered = true;
        }

        public void Step(float dt, float time) { }

        public void Show(IReadOnlyList<Vector3> feet, Vector3 lookAt)
        {
            _feet.Clear();
            if (feet != null) _feet.AddRange(feet);
            while (_players.Count < _feet.Count) _players.Add(CreatePlayer(_players.Count));
            Vector3 centre = Vector3.zero;
            foreach (var f in _feet) centre += f;
            if (_feet.Count > 0) centre /= _feet.Count;
            var pose = SetPiecePose.Facing(centre, lookAt);
            for (int i = 0; i < _players.Count; i++)
            {
                bool on = i < _feet.Count;
                _players[i].gameObject.SetActive(on);
                if (on) _players[i].SetPositionAndRotation(_feet[i], pose.Rotation);
            }
            Apply();
        }

        public void SetJumpHeight(float h)
        {
            _jump = Mathf.Max(0f, h);
            Apply();
        }

        void LateUpdate() => Apply();

        void Apply()
        {
            for (int i = 0; i < _feet.Count && i < _players.Count; i++)
                _players[i].position = _feet[i] + Vector3.up * _jump;
        }

        Transform CreatePlayer(int index)
        {
            var root = new GameObject($"Wall player {index + 1}").transform;
            root.SetParent(transform, false);
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            var col = body.GetComponent<Collider>();
            if (col != null) Destroy(col);
            body.transform.SetParent(root, false);
            if (bodyMaterial == null) bodyMaterial = MannequinBase.CreateMaterial(bodyColor);
            MannequinBase.ConfigureBody(body.transform, bodyMaterial, bodyColor, height, radius);
            return root;
        }

        public void WriteState(Span<float> d) => d[0] = _jump;
        public void ReadState(ReadOnlySpan<float> d) => _jump = Mathf.Max(0f, d[0]);
    }
}
