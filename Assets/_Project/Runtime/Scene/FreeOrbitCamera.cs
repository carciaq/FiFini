using UnityEngine;

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// Mouse orbit for the free camera. Put it on a CinemachineCamera that has no position/rotation components:
    /// Cinemachine then uses this transform as is. Right-drag orbits, middle-drag (or Shift + right-drag) pans,
    /// wheel zooms, W/A/S/D move the pivot, Q/E lower/raise it. Input is read only while the rig says this camera
    /// is active (<see cref="AcceptInput"/>).
    /// </summary>
    public sealed class FreeOrbitCamera : MonoBehaviour, IUserCamera
    {
        [SerializeField] Vector3 pivot = new Vector3(0f, 0.5f, 9f);
        [SerializeField] float yaw = -150f;
        [SerializeField] float pitch = 22f;
        [SerializeField] float distance = 28f;

        [SerializeField] float minDistance = 2f;
        [SerializeField] float maxDistance = 150f;
        [SerializeField] float minPitch = -5f;
        [SerializeField] float maxPitch = 85f;
        [Tooltip("Degrees per pixel of mouse movement.")]
        [SerializeField] float rotateSpeed = 0.2f;
        [Tooltip("Fraction of the distance per wheel notch.")]
        [SerializeField] float zoomStep = 0.12f;
        [SerializeField] float moveSpeed = 12f;
        [Tooltip("Higher = snappier.")]
        [SerializeField] float smoothing = 12f;
        [SerializeField] float minCameraHeight = 0.2f;

        float _yaw, _pitch, _distance;
        Vector3 _pivot;

        public bool AcceptInput { get; set; } = true;

        public Vector3 Pivot => pivot;

        /// <summary>Moves the orbit to look at <paramref name="newPivot"/> from <paramref name="newDistance"/>.</summary>
        public void Frame(Vector3 newPivot, float newDistance)
        {
            pivot = newPivot;
            distance = Mathf.Clamp(newDistance, minDistance, maxDistance);
        }

        /// <summary>Sets the orbit state immediately (used by the build step and on enable).</summary>
        public void SetState(Vector3 newPivot, float newYaw, float newPitch, float newDistance)
        {
            pivot = newPivot;
            yaw = newYaw;
            pitch = Mathf.Clamp(newPitch, minPitch, maxPitch);
            distance = Mathf.Clamp(newDistance, minDistance, maxDistance);
            Snap();
        }

        void OnEnable() => Snap();

        void Snap()
        {
            _yaw = yaw;
            _pitch = pitch;
            _distance = distance;
            _pivot = pivot;
            ApplyTransform();
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (AcceptInput) ReadInput(dt);

            float k = 1f - Mathf.Exp(-smoothing * dt);
            _yaw = Mathf.LerpAngle(_yaw, yaw, k);
            _pitch = Mathf.Lerp(_pitch, pitch, k);
            _distance = Mathf.Lerp(_distance, distance, k);
            _pivot = Vector3.Lerp(_pivot, pivot, k);
            ApplyTransform();
        }

        void ReadInput(float dt)
        {
            Vector2 delta = SceneInput.MouseDelta;
            bool right = SceneInput.MouseHeld(1);
            bool middle = SceneInput.MouseHeld(2);
            bool pan = middle || (right && SceneInput.ShiftHeld);

            Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
            Vector3 fwd = flat * Vector3.forward;
            Vector3 rightDir = flat * Vector3.right;

            if (pan)
            {
                float s = distance * 0.0015f;
                pivot -= rightDir * (delta.x * s) + fwd * (delta.y * s);
            }
            else if (right)
            {
                yaw += delta.x * rotateSpeed;
                pitch = Mathf.Clamp(pitch - delta.y * rotateSpeed, minPitch, maxPitch);
            }

            float scroll = SceneInput.Scroll;
            if (Mathf.Abs(scroll) > 0.001f)
                distance = Mathf.Clamp(distance * Mathf.Pow(1f - zoomStep, scroll), minDistance, maxDistance);

            Vector3 move = Vector3.zero;
            if (SceneInput.LetterHeld('W')) move += fwd;
            if (SceneInput.LetterHeld('S')) move -= fwd;
            if (SceneInput.LetterHeld('D')) move += rightDir;
            if (SceneInput.LetterHeld('A')) move -= rightDir;
            if (SceneInput.LetterHeld('E')) move += Vector3.up;
            if (SceneInput.LetterHeld('Q')) move -= Vector3.up;
            if (move != Vector3.zero)
            {
                float speed = moveSpeed * (SceneInput.ShiftHeld ? 3f : 1f) * Mathf.Max(0.3f, distance / 30f);
                pivot += move.normalized * (speed * dt);
            }
            pivot.y = Mathf.Max(0f, pivot.y);
        }

        void ApplyTransform()
        {
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 pos = _pivot - rot * Vector3.forward * _distance;
            if (pos.y < minCameraHeight) pos.y = minCameraHeight;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(_pivot - pos, Vector3.up));
        }
    }
}
