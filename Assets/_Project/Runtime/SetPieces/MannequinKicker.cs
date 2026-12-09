using System;
using System.Collections.Generic;
using Fifini.Core.SetPieces;
using Fifini.Core.Time;
using Fifini.Runtime.Shading;
using UnityEngine;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>
    /// Placeholder kicker: a capsule that slides from its ready pose to the ball in <see cref="RunUpDuration"/>
    /// simulated seconds, calls the contact callback when it arrives, and follows through a little.
    /// Replaced at runtime by any <see cref="ISetPieceKicker"/> with a higher priority (C1's player).
    /// </summary>
    public sealed class MannequinKicker : MannequinBase, ISetPieceKicker
    {
        [Tooltip("Simulated seconds from the start of the run-up to the contact. 0 = instant kick.")]
        [SerializeField] float runUpDuration = 1.1f;
        [Tooltip("Distance between the body centre and the ball centre at contact, m.")]
        [SerializeField] float contactOffset = 0.45f;
        [SerializeField] float followThrough = 0.6f;
        [SerializeField] float followThroughTime = 0.35f;

        SetPiecePose _ready;
        Vector3 _contactPos, _endPos;
        float _start = float.NaN;
        Action _onContact;

        public float RunUpDuration { get => runUpDuration; set => runUpDuration = Mathf.Max(0f, value); }

        public int Priority => 0;
        public bool IsBusy => !float.IsNaN(_start);
        public override string ReplayId => "setpiece-kicker";

        public void ResetTo(SetPiecePose pose)
        {
            _ready = pose;
            _start = float.NaN;
            _onContact = null;
            PosePosition = pose.Position;
            PoseRotation = pose.Rotation;
        }

        public void BeginRunUp(SetPieceKick kick, Action onContact)
        {
            Vector3 ballPosition = kick.BallPosition;
            Vector3 target = kick.Target;
            Vector3 from = PosePosition;
            Vector3 dir = ballPosition - from;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            Vector3 ballGround = new Vector3(ballPosition.x, 0f, ballPosition.z);
            _contactPos = ballGround - dir * contactOffset;
            Vector3 shot = target - ballPosition;
            shot.y = 0f;
            _endPos = _contactPos + (shot.sqrMagnitude > 1e-6f ? shot.normalized : dir) * followThrough;
            _ready = new SetPiecePose(from, PoseRotation);
            _onContact = onContact;
            _start = SimTime;
            PoseRotation = Quaternion.LookRotation(dir, Vector3.up);
            if (runUpDuration <= 0f) FireContact();
        }

        public void Cancel()
        {
            _onContact = null;
            _start = float.NaN;
        }

        public override void Step(float dt, float time)
        {
            if (float.IsNaN(_start)) return;
            float t = time - _start;
            if (t < runUpDuration)
            {
                PosePosition = Vector3.Lerp(_ready.Position, _contactPos, Smooth(t / Mathf.Max(1e-4f, runUpDuration)));
                return;
            }
            FireContact();
            float f = (t - runUpDuration) / Mathf.Max(1e-4f, followThroughTime);
            PosePosition = Vector3.Lerp(_contactPos, _endPos, Smooth(f));
            if (f >= 1f) _start = float.NaN;
        }

        void FireContact()
        {
            var cb = _onContact;
            _onContact = null;
            cb?.Invoke();
        }
    }
}
