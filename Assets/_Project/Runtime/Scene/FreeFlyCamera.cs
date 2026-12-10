using UnityEngine;

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// Free-flying camera, like the Unity Scene view. Put it on a CinemachineCamera with no position/rotation
    /// components: Cinemachine then uses this transform as is.
    /// <list type="bullet">
    /// <item>Hold the right mouse button and move the mouse to look around (the cursor hides while looking).</item>
    /// <item>W/A/S/D fly forward/left/back/right along the view direction; Q/E go down/up.</item>
    /// <item>Shift = fast, Ctrl = slow; the mouse wheel changes the base speed.</item>
    /// <item>F looks at the ball (or the penalty spot when there is no ball).</item>
    /// </list>
    /// Uses unscaled time, so it keeps working in slow motion, pause and replay. Input is read only while the rig
    /// says this camera is active (<see cref="AcceptInput"/>); when it becomes active it starts from the view the
    /// player was seeing, so switching to it never jumps.
    /// </summary>
    public sealed class FreeFlyCamera : MonoBehaviour, IUserCamera
    {
        [Tooltip("Base flying speed, m/s (the mouse wheel changes it at runtime).")]
        [SerializeField] float speed = 8f;
        [SerializeField] float minSpeed = 0.5f;
        [SerializeField] float maxSpeed = 60f;
        [SerializeField] float fastMultiplier = 4f;
        [SerializeField] float slowMultiplier = 0.25f;
        [Tooltip("Degrees per pixel of mouse movement.")]
        [SerializeField] float lookSpeed = 0.15f;
        [Tooltip("Higher = snappier. Smooths both movement and looking.")]
        [SerializeField] float smoothing = 14f;
        [Tooltip("Lowest camera height above the pitch, m.")]
        [SerializeField] float minHeight = 0.15f;
        [Tooltip("The camera stays inside this box (the stadium), m.")]
        [SerializeField] Vector3 boundsMin = new Vector3(-120f, 0f, -80f);
        [SerializeField] Vector3 boundsMax = new Vector3(120f, 80f, 140f);
        [Tooltip("Hide and lock the cursor while looking around.")]
        [SerializeField] bool lockCursorWhileLooking = true;

        public bool AcceptInput { get; set; }

        /// <summary>Base speed, m/s.</summary>
        public float Speed { get => speed; set => speed = Mathf.Clamp(value, minSpeed, maxSpeed); }

        Vector3 _targetPos, _pos;
        float _targetYaw, _targetPitch, _yaw, _pitch;
        bool _looking;
        bool _initialised;

        void OnEnable()
        {
            if (!_initialised) StartFrom(transform.position, transform.rotation);
        }

        void OnDisable() => StopLooking();

        /// <summary>Places the camera at <paramref name="position"/> looking along <paramref name="rotation"/>, immediately.</summary>
        public void StartFrom(Vector3 position, Quaternion rotation)
        {
            Vector3 e = rotation.eulerAngles;
            _targetYaw = _yaw = e.y;
            _targetPitch = _pitch = NormalizePitch(e.x);
            _targetPos = _pos = Clamp(position);
            _initialised = true;
            Apply();
        }

        /// <summary>Turns (smoothly) to look at <paramref name="point"/>, flying closer if it is far away.</summary>
        public void LookAt(Vector3 point)
        {
            Vector3 to = point - _targetPos;
            float dist = to.magnitude;
            if (dist < 1e-3f) return;
            const float maxDistance = 14f;
            if (dist > maxDistance)
            {
                _targetPos = Clamp(point - to / dist * maxDistance + Vector3.up * 1.5f);
                to = point - _targetPos;
            }
            var rot = Quaternion.LookRotation(to.normalized, Vector3.up).eulerAngles;
            _targetYaw = Mathf.MoveTowardsAngle(_yaw, rot.y, 360f);
            _targetPitch = NormalizePitch(rot.x);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (AcceptInput) ReadInput(dt);
            else StopLooking();

            float k = 1f - Mathf.Exp(-smoothing * dt);
            _yaw = Mathf.LerpAngle(_yaw, _targetYaw, k);
            _pitch = Mathf.Lerp(_pitch, _targetPitch, k);
            _pos = Vector3.Lerp(_pos, _targetPos, k);
            Apply();
        }

        void ReadInput(float dt)
        {
            // Look: right mouse button held.
            bool wantLook = SceneInput.MouseHeld(1);
            if (wantLook && !_looking) StartLooking();
            else if (!wantLook && _looking) StopLooking();
            if (_looking)
            {
                Vector2 d = SceneInput.MouseDelta;
                _targetYaw += d.x * lookSpeed;
                _targetPitch = Mathf.Clamp(_targetPitch - d.y * lookSpeed, -89f, 89f);
            }

            // Speed: mouse wheel (multiplicative, so it feels the same at 1 m/s and at 40 m/s).
            float scroll = SceneInput.Scroll;
            if (Mathf.Abs(scroll) > 0.001f) Speed = speed * Mathf.Pow(1.2f, scroll);

            // Move along the view direction (true flying: looking down and pressing W goes down).
            Quaternion view = Quaternion.Euler(_targetPitch, _targetYaw, 0f);
            Vector3 move = Vector3.zero;
            if (SceneInput.LetterHeld('W')) move += view * Vector3.forward;
            if (SceneInput.LetterHeld('S')) move -= view * Vector3.forward;
            if (SceneInput.LetterHeld('D')) move += view * Vector3.right;
            if (SceneInput.LetterHeld('A')) move -= view * Vector3.right;
            if (SceneInput.LetterHeld('E')) move += Vector3.up;
            if (SceneInput.LetterHeld('Q')) move -= Vector3.up;
            if (move != Vector3.zero)
            {
                float s = speed;
                if (SceneInput.ShiftHeld) s *= fastMultiplier;
                if (SceneInput.CtrlHeld) s *= slowMultiplier;
                _targetPos = Clamp(_targetPos + move.normalized * (s * dt));
            }

            if (SceneInput.LetterPressed('F')) LookAt(FindBallPosition());
        }

        void StartLooking()
        {
            _looking = true;
            if (!lockCursorWhileLooking) return;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void StopLooking()
        {
            if (!_looking) return;
            _looking = false;
            if (!lockCursorWhileLooking) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        Vector3 Clamp(Vector3 p)
        {
            p.x = Mathf.Clamp(p.x, boundsMin.x, boundsMax.x);
            p.y = Mathf.Clamp(p.y, Mathf.Max(boundsMin.y, minHeight), boundsMax.y);
            p.z = Mathf.Clamp(p.z, boundsMin.z, boundsMax.z);
            return p;
        }

        static float NormalizePitch(float x)
        {
            if (x > 180f) x -= 360f;
            return Mathf.Clamp(x, -89f, 89f);
        }

        void Apply() => transform.SetPositionAndRotation(_pos, Quaternion.Euler(_pitch, _yaw, 0f));

        // The ball is found by name once in a while (no dependency on the ball workstream's types).
        Transform _ball;
        float _nextBallSearch;

        Vector3 FindBallPosition()
        {
            if (_ball == null && Time.unscaledTime >= _nextBallSearch)
            {
                _nextBallSearch = Time.unscaledTime + 1f;
                var go = GameObject.Find("Ball");
                if (go != null) _ball = go.transform;
            }
            return _ball != null ? _ball.position : new Vector3(0f, 0.11f, 11f);
        }
    }

    /// <summary>A camera the user drives with mouse and keyboard (free orbit, free fly). The rig turns its input on
    /// only while it is active, and automatic camera switching (set pieces) leaves it alone.</summary>
    public interface IUserCamera
    {
        bool AcceptInput { get; set; }
    }
}
