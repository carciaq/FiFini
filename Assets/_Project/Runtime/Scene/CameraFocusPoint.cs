using UnityEngine;

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// A smoothed point the broadcast / pitch-side cameras look at. It rests near the penalty area and, when a
    /// target exists (the ball), drifts toward it with a soft lag, like a camera operator following play.
    /// If <see cref="target"/> is empty it looks for a GameObject named <see cref="autoFindName"/> once per second,
    /// so the ball built by another workstream is picked up without wiring.
    /// </summary>
    public sealed class CameraFocusPoint : MonoBehaviour
    {
        public Transform target;
        [SerializeField] string autoFindName = "Ball";
        [SerializeField] Vector3 restPosition = new Vector3(0f, 0.5f, 9f);
        [Tooltip("0 = always look at the rest point, 1 = look exactly at the target.")]
        [Range(0f, 1f)] [SerializeField] float targetWeight = 0.8f;
        [SerializeField] float smoothTime = 0.5f;
        [SerializeField] float maxHeight = 6f;

        Vector3 _velocity;
        float _nextSearch;

        public Vector3 RestPosition { get => restPosition; set => restPosition = value; }

        void OnEnable()
        {
            transform.position = Desired();
            _velocity = Vector3.zero;
        }

        Vector3 Desired()
        {
            Vector3 p = target != null ? Vector3.Lerp(restPosition, target.position, targetWeight) : restPosition;
            p.y = Mathf.Clamp(p.y, 0f, maxHeight);
            return p;
        }

        void LateUpdate()
        {
            if (target == null && !string.IsNullOrEmpty(autoFindName) && Time.unscaledTime >= _nextSearch)
            {
                _nextSearch = Time.unscaledTime + 1f;
                var go = GameObject.Find(autoFindName);
                if (go != null) target = go.transform;
            }
            // Camera smoothing is presentation, not simulation: real (unscaled) time keeps it responsive in slow-mo.
            transform.position = Vector3.SmoothDamp(transform.position, Desired(), ref _velocity, smoothTime,
                Mathf.Infinity, Time.unscaledDeltaTime);
        }
    }
}
