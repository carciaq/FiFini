using System;
using System.Reflection;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.Cloth
{
    /// <summary>
    /// Goal net pinned to the frame perimeter (posts + crossbar), the ground pegs and the rear support bar, with
    /// regulation dimensions from <see cref="PitchGeometry"/>. The transform is the centre of the goal line
    /// (identity for the scene's goal). Reads <c>SimSettings.Net</c>.
    ///
    /// Ball coupling: if a ball is found, its sphere becomes a collider of the net and the net pushes back on the ball
    /// through <see cref="ClothBallCoupling"/>. The ball is found from <see cref="ballObject"/> (or, if empty and
    /// <see cref="autoFindBall"/> is on, anywhere in the scene) as any component exposing a public field or property of
    /// type <see cref="BallSimulator"/>; or call <see cref="SetBall"/> directly.
    /// </summary>
    public sealed class GoalNetCloth : ClothComponent
    {
        [Header("Net")]
        [SerializeField] float width = PitchGeometry.GoalWidth;
        [SerializeField] float height = PitchGeometry.GoalHeight;
        [SerializeField] float depthTop = PitchGeometry.GoalDepthTop;
        [SerializeField] float depthBottom = PitchGeometry.GoalDepthBottom;
        [SerializeField] float frameDiameter = PitchGeometry.PostDiameter;
        [Tooltip("Simulation cell size, m. The visible mesh holes come from the texture.")]
        [SerializeField] [Range(0.12f, 0.6f)] float cellSize = 0.25f;
        [SerializeField] NetBackSupport backSupport = NetBackSupport.Bar;
        [SerializeField] bool pinToGround = true;

        [Header("Ball coupling")]
        [Tooltip("Object with the ball component (B2). Empty = search the scene when play mode starts.")]
        [SerializeField] GameObject ballObject;
        [SerializeField] bool autoFindBall = true;

        public ClothBallCoupling Coupling { get; private set; }
        public GameObject BallObject { get => ballObject; set => ballObject = value; }

        void Reset()
        {
            preset = ClothPresetSlot.Net;
            replayId = "goal-net";
        }

        public GoalNetSpec Spec => new GoalNetSpec
        {
            Width = width, Height = height, DepthTop = depthTop, DepthBottom = depthBottom,
            FrameDiameter = frameDiameter, CellSize = cellSize, BackSupport = backSupport, PinGround = pinToGround,
        };

        public void Configure(GoalNetSpec spec)
        {
            if (spec == null) return;
            width = spec.Width; height = spec.Height; depthTop = spec.DepthTop; depthBottom = spec.DepthBottom;
            frameDiameter = spec.FrameDiameter; cellSize = spec.CellSize; backSupport = spec.BackSupport;
            pinToGround = spec.PinGround;
            if (isActiveAndEnabled) Rebuild();
        }

        protected override ClothSystem CreateCloth(ClothSettings settings, PhysicsEnvironment environment)
        {
            // Ground plane at the transform's height (local y = 0).
            // Stage D: the cell size follows the quality preset (Low = larger cells, fewer particles).
            var spec = Spec;
            spec.CellSize = Quality.ScaledNetCellSize(spec.CellSize);
            return ClothLayouts.CreateGoalNet(replayId, spec, settings, environment, 0f);
        }

        protected override void OnClothReady()
        {
            DisposeCoupling();
            _searchesLeft = 6;
            _nextSearchTime = float.NegativeInfinity;
        }

        // The ball component may create its simulator after the net is enabled: look for it during the first
        // simulated seconds instead of only once.
        protected override void BeforeStep(float dt, float time)
        {
            if (Coupling != null || _searchesLeft <= 0 || time < _nextSearchTime) return;
            _searchesLeft--;
            _nextSearchTime = time + 0.5f;
            var ball = ResolveBall();
            if (ball != null) SetBall(ball);
        }

        int _searchesLeft;
        float _nextSearchTime;

        /// <summary>Couples the net to a ball simulator (null removes the coupling).</summary>
        public void SetBall(BallSimulator ball)
        {
            DisposeCoupling();
            if (ball == null || Cloth == null) return;
            Coupling = new ClothBallCoupling(Cloth, ball);
        }

        protected override void OnDisable()
        {
            DisposeCoupling();
            base.OnDisable();
        }

        void DisposeCoupling()
        {
            Coupling?.Dispose();
            Coupling = null;
        }

        BallSimulator ResolveBall()
        {
            if (ballObject != null)
            {
                foreach (var mb in ballObject.GetComponentsInChildren<MonoBehaviour>(true))
                    if (TryGetBall(mb, out var b)) return b;
                return null;
            }
            if (!autoFindBall) return null;
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (TryGetBall(mb, out var b)) return b;
            return null;
        }

        static bool TryGetBall(MonoBehaviour mb, out BallSimulator ball)
        {
            ball = null;
            if (mb == null) return false;
            var type = mb.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            foreach (var p in type.GetProperties(flags))
                if (p.PropertyType == typeof(BallSimulator) && p.GetIndexParameters().Length == 0 && p.CanRead)
                {
                    try { ball = p.GetValue(mb) as BallSimulator; }
                    catch (Exception) { ball = null; }
                    if (ball != null) return true;
                }
            foreach (var f in type.GetFields(flags))
                if (f.FieldType == typeof(BallSimulator))
                {
                    ball = f.GetValue(mb) as BallSimulator;
                    if (ball != null) return true;
                }
            return false;
        }
    }
}
