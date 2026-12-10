using System;
using System.Collections.Generic;
using Fifini.Core.Game;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

// Namespace deliberately NOT Fifini.Runtime.Game.Input: a namespace named "Input" would hide UnityEngine.Input for
// every file in Fifini.Runtime.Game.
namespace Fifini.Runtime.Game
{
    /// <summary>
    /// G2a: mouse / touch swipe capture for a shot. Press on the ball, drag, release → <see cref="SwipeCompleted"/>
    /// with the recorded <see cref="ShotSwipe"/>. Right click or Esc while dragging cancels. A trail
    /// (<see cref="LineRenderer"/>) follows the pointer while dragging.
    /// <para>This component never kicks the ball: the director (G2c) listens to <see cref="SwipeCompleted"/>, maps the
    /// swipe with <see cref="DrawnShotSolver"/> (camera from <see cref="TryGetAimView"/>; without one, with
    /// <see cref="SwipeShotMapper"/> + <see cref="ShotLaunchModel"/> and <see cref="BuildContext"/>) and plays the run-up. Turn <see cref="AcceptInput"/> off outside the Aim phase.</para>
    /// <para>Sample positions are pixels ÷ <see cref="Screen.height"/> (origin bottom-left), times are unscaled real
    /// seconds (a slow-motion time scale must not change the shot power).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SwipeShotInput : MonoBehaviour
    {
        [Tooltip("Camera the player aims with (default: Camera.main).")]
        [SerializeField] Camera aimCamera;

        [Tooltip("The ball the swipe must start on (default: the BallComponent in the scene).")]
        [SerializeField] Transform ball;

        [Tooltip("Ball radius in metres, used for the on-screen press area.")]
        [SerializeField] float ballRadius = 0.11f;

        [Tooltip("The press counts as 'on the ball' within this many ball radii of its centre on screen.")]
        [SerializeField] float pressRadiusScale = 2.5f;

        [Tooltip("…but never less than this many pixels (a far ball is tiny on screen).")]
        [SerializeField] float minPressRadiusPixels = 40f;

        [Tooltip("Swipes whose start→end distance is shorter than this (in screen heights) are ignored as taps.")]
        [SerializeField] float minSwipeLength = 0.03f;

        [Tooltip("New samples are recorded once the pointer moved at least this many pixels.")]
        [SerializeField] float minSampleSpacingPixels = 2f;

        [Tooltip("Upper bound on recorded samples per swipe.")]
        [SerializeField] int maxSamples = 512;

        [Header("Trail")]
        [SerializeField] LineRenderer trail;
        [Tooltip("Material for the auto-created trail (default: Sprites/Default).")]
        [SerializeField] Material trailMaterial;
        [SerializeField] Color trailStartColor = new Color(1f, 1f, 1f, 0.15f);
        [SerializeField] Color trailEndColor = new Color(1f, 0.9f, 0.3f, 0.9f);
        [Tooltip("Trail width on screen, pixels.")]
        [SerializeField] float trailWidthPixels = 8f;
        [Tooltip("Distance in front of the camera's near plane at which the trail is drawn, metres.")]
        [SerializeField] float trailDepth = 0.5f;

        /// <summary>Raised on release with a valid swipe (a new instance each time; the receiver may keep it).</summary>
        public event Action<ShotSwipe> SwipeCompleted;
        /// <summary>Raised when a press on the ball starts a drag.</summary>
        public event Action SwipeStarted;
        /// <summary>Raised when a drag ends without a shot (right click, Esc, a tap, input turned off, pause).</summary>
        public event Action SwipeCancelled;

        /// <summary>When false, presses are ignored and a drag in progress is cancelled. Set by the director.</summary>
        public bool AcceptInput
        {
            get => _acceptInput;
            set
            {
                _acceptInput = value;
                if (!value) Cancel();
            }
        }

        public bool IsDragging => _swipe != null;

        /// <summary>The swipe being recorded (null when not dragging). Read-only use, e.g. for a live preview.</summary>
        public ShotSwipe CurrentSwipe => _swipe;

        public Camera AimCamera
        {
            get => aimCamera != null ? aimCamera : Camera.main;
            set => aimCamera = value;
        }

        public Transform Ball
        {
            get => ball;
            set => ball = value;
        }

        bool _acceptInput = true;
        ShotSwipe _swipe;
        readonly List<Vector2> _pixels = new List<Vector2>();
        Vector3[] _trailPoints = new Vector3[64];

        void Awake()
        {
            if (ball == null)
            {
                var b = FindAnyObjectByType<BallComponent>();
                if (b != null) ball = b.transform;
            }
            EnsureTrail();
        }

        void OnDisable() => Cancel();

        void Update()
        {
            var director = GameDirectorLocator.Current;
            bool paused = director != null && director.Paused;
            if (!_acceptInput || paused)
            {
                if (IsDragging) Cancel();
                return;
            }

            if (IsDragging)
            {
                if (CancelPressed()) { Cancel(); return; }
                Vector2 pos = PointerPosition();
                if (PointerReleased() || !PointerHeld())
                {
                    Record(pos, force: true);
                    Complete();
                    return;
                }
                Record(pos, force: false);
                UpdateTrail();
            }
            else if (PointerPressed())
            {
                Vector2 pos = PointerPosition();
                if (IsOnBall(pos)) Begin(pos);
            }
        }

        /// <summary>Stops a drag in progress without a shot.</summary>
        public void Cancel()
        {
            if (!IsDragging) return;
            _swipe = null;
            _pixels.Clear();
            if (trail != null) { trail.positionCount = 0; trail.enabled = false; }
            SwipeCancelled?.Invoke();
        }

        /// <summary>
        /// Pitch context for <see cref="IShotMapper.Map"/>: the aim camera's forward and right flattened onto the
        /// ground (falls back to <see cref="ShotContext.BehindBall"/> without a camera).
        /// </summary>
        public ShotContext BuildContext()
        {
            Vector3 ballPos = ball != null ? ball.position : Vector3.zero;
            var context = ShotContext.BehindBall(new NVector3(ballPos.x, ballPos.y, ballPos.z));
            var cam = AimCamera;
            if (cam == null) return context;
            Vector3 f = cam.transform.forward; f.y = 0f;
            Vector3 r = cam.transform.right; r.y = 0f;
            if (f.sqrMagnitude < 1e-6f || r.sqrMagnitude < 1e-6f) return context;
            f.Normalize(); r.Normalize();
            context.AimForward = new NVector3(f.x, 0f, f.z);
            context.ScreenRight = new NVector3(r.x, 0f, r.z);
            return context;
        }

        /// <summary>
        /// The aim camera as <see cref="DrawnShotSolver"/> needs it, so the drawn line can be projected onto the goal.
        /// False without a (perspective) camera. Swipe samples are measured over the whole screen, like this pose.
        /// </summary>
        public bool TryGetAimView(out GameCameraPose pose, out float aspect)
        {
            pose = default;
            aspect = Screen.width / (float)Mathf.Max(1, Screen.height);
            var cam = AimCamera;
            if (cam == null || cam.orthographic || aspect <= 0f) return false;
            Vector3 p = cam.transform.position, f = cam.transform.forward;
            var position = new NVector3(p.x, p.y, p.z);
            var forward = new NVector3(f.x, f.y, f.z);
            pose = new GameCameraPose
            {
                Position = position, Forward = forward, LookPoint = position + forward, VerticalFov = cam.fieldOfView,
            };
            return true;
        }

        /// <summary>True if a press at <paramref name="screen"/> (pixels) is on the ball.</summary>
        public bool IsOnBall(Vector2 screen)
        {
            var cam = AimCamera;
            if (cam == null || ball == null) return false;
            Vector3 centre = cam.WorldToScreenPoint(ball.position);
            if (centre.z <= 0f) return false; // behind the camera
            Vector3 edge = cam.WorldToScreenPoint(ball.position + cam.transform.right * Mathf.Max(ballRadius, 1e-3f));
            float pixelRadius = Vector2.Distance(centre, edge);
            float reach = Mathf.Max(minPressRadiusPixels, pixelRadius * pressRadiusScale);
            if (Vector2.Distance(screen, centre) <= reach) return true;

            // A collider on the ball (if any) also counts.
            Ray ray = cam.ScreenPointToRay(screen);
            return Physics.Raycast(ray, out RaycastHit hit, cam.farClipPlane, ~0, QueryTriggerInteraction.Collide)
                   && hit.transform != null && (hit.transform == ball || hit.transform.IsChildOf(ball));
        }

        void Begin(Vector2 pos)
        {
            _swipe = new ShotSwipe();
            _pixels.Clear();
            Record(pos, force: true);
            if (trail != null) trail.enabled = true;
            UpdateTrail();
            SwipeStarted?.Invoke();
        }

        void Record(Vector2 pixels, bool force)
        {
            if (_swipe == null) return;
            if (_pixels.Count >= Mathf.Max(2, maxSamples)) return;
            if (!force && _pixels.Count > 0 && Vector2.Distance(pixels, _pixels[_pixels.Count - 1]) < minSampleSpacingPixels)
                return;
            float h = Mathf.Max(1, Screen.height);
            if (_swipe.Add(new SwipeSample(new NVector2(pixels.x / h, pixels.y / h), Time.unscaledTime)))
                _pixels.Add(pixels);
        }

        void Complete()
        {
            var swipe = _swipe;
            _swipe = null;
            _pixels.Clear();
            if (trail != null) { trail.positionCount = 0; trail.enabled = false; }

            var mapper = new SwipeShotMapper { MinChord = minSwipeLength };
            if (!mapper.IsShot(swipe)) { SwipeCancelled?.Invoke(); return; }
            SwipeCompleted?.Invoke(swipe);
        }

        // ---------- trail ----------

        void EnsureTrail()
        {
            if (trail == null)
            {
                var go = new GameObject("SwipeTrail");
                go.transform.SetParent(transform, false);
                trail = go.AddComponent<LineRenderer>();
                if (trailMaterial == null)
                {
                    var shader = Shader.Find("Sprites/Default");
                    if (shader != null) trailMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
                }
                if (trailMaterial != null) trail.sharedMaterial = trailMaterial;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.receiveShadows = false;
                trail.numCapVertices = 4;
                trail.numCornerVertices = 2;
                trail.alignment = LineAlignment.View;
            }
            trail.useWorldSpace = true;
            trail.startColor = trailStartColor;
            trail.endColor = trailEndColor;
            trail.positionCount = 0;
            trail.enabled = false;
        }

        void UpdateTrail()
        {
            var cam = AimCamera;
            if (trail == null || cam == null) return;
            int n = _pixels.Count;
            if (_trailPoints.Length < n) _trailPoints = new Vector3[Mathf.NextPowerOfTwo(n)];
            float depth = cam.nearClipPlane + Mathf.Max(0.01f, trailDepth);
            for (int i = 0; i < n; i++)
                _trailPoints[i] = cam.ScreenToWorldPoint(new Vector3(_pixels[i].x, _pixels[i].y, depth));
            trail.positionCount = n;
            trail.SetPositions(_trailPoints);

            // World width that covers trailWidthPixels at that depth.
            float worldPerPixel = cam.orthographic
                ? 2f * cam.orthographicSize / Mathf.Max(1, Screen.height)
                : 2f * depth * Mathf.Tan(0.5f * cam.fieldOfView * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
            trail.widthMultiplier = trailWidthPixels * worldPerPixel;
        }

        // ---------- input (Input System; legacy Input Manager as a fallback, like the other input helpers) ----------

        static Vector2 PointerPosition()
        {
#if ENABLE_INPUT_SYSTEM
            var p = Pointer.current;
            if (p != null) return p.position.ReadValue();
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.mousePosition;
#else
            return Vector2.zero;
#endif
        }

        static bool PointerPressed()
        {
#if ENABLE_INPUT_SYSTEM
            var p = Pointer.current;
            if (p != null) return p.press.wasPressedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetMouseButtonDown(0);
#else
            return false;
#endif
        }

        static bool PointerHeld()
        {
#if ENABLE_INPUT_SYSTEM
            var p = Pointer.current;
            if (p != null) return p.press.isPressed;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetMouseButton(0);
#else
            return false;
#endif
        }

        static bool PointerReleased()
        {
#if ENABLE_INPUT_SYSTEM
            var p = Pointer.current;
            if (p != null) return p.press.wasReleasedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetMouseButtonUp(0);
#else
            return false;
#endif
        }

        static bool CancelPressed()
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            var kb = Keyboard.current;
            if (m != null || kb != null)
                return (m != null && m.rightButton.wasPressedThisFrame) || (kb != null && kb.escapeKey.wasPressedThisFrame);
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetMouseButtonDown(1) || UnityEngine.Input.GetKeyDown(KeyCode.Escape);
#else
            return false;
#endif
        }
    }
}
