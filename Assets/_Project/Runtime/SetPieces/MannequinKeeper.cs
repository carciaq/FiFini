using System;
using System.Collections.Generic;
using Fifini.Core.SetPieces;
using Fifini.Core.Time;
using Fifini.Runtime.Shading;
using UnityEngine;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>
    /// Placeholder goalkeeper: a capsule on the goal line that shifts and rolls sideways toward the intercept for a
    /// dive, rises for a jump, and steps for "stay". Replaced by any <see cref="ISetPieceKeeper"/> with a higher priority.
    /// </summary>
    public sealed class MannequinKeeper : MannequinBase, ISetPieceKeeper
    {
        [Tooltip("Roll of the body at full dive, degrees.")]
        [SerializeField] float diveRoll = 75f;

        SetPiecePose _home;
        KeeperDiveCommand _cmd;
        bool _diving;

        public int Priority => 0;
        public override string ReplayId => "setpiece-keeper";

        public void Idle(SetPiecePose pose)
        {
            _home = pose;
            _diving = false;
            PosePosition = pose.Position;
            PoseRotation = pose.Rotation;
        }

        public void Dive(KeeperDiveCommand command)
        {
            _cmd = command;
            _diving = true;
        }

        public override void Step(float dt, float time)
        {
            if (!_diving) return;
            float span = Mathf.Max(0.05f, _cmd.ArriveTime - _cmd.StartTime);
            float f = Smooth((time - _cmd.StartTime) / span);
            Vector3 home = _home.Position;
            // Body centre (≈ 1 m up) moves so the hands (≈ 0.9 m from the centre) reach the intercept.
            Vector3 lateral = new Vector3(_cmd.Intercept.x - home.x, 0f, 0f);
            float handReach = 0.9f;
            switch (_cmd.Action)
            {
                case KeeperAction.DiveLeft:
                case KeeperAction.DiveRight:
                {
                    float side = Mathf.Sign(lateral.x);
                    float shift = Mathf.Max(0f, Mathf.Abs(lateral.x) - handReach) * side;
                    float lift = Mathf.Clamp(_cmd.Intercept.y - 1f, 0f, 1.2f);
                    PosePosition = home + new Vector3(shift * f, lift * Mathf.Sin(f * Mathf.PI * 0.5f), 0f);
                    // Positive roll about the facing axis tips the head toward −X when facing +Z.
                    PoseRotation = _home.Rotation * Quaternion.AngleAxis(diveRoll * f * side, Vector3.back);
                    break;
                }
                case KeeperAction.Jump:
                {
                    float lift = Mathf.Clamp(_cmd.Intercept.y - 2.2f, 0.2f, 0.6f);
                    PosePosition = home + new Vector3(lateral.x * 0.5f * f, lift * Mathf.Sin(f * Mathf.PI), 0f);
                    PoseRotation = _home.Rotation;
                    break;
                }
                default:
                    PosePosition = home + new Vector3(Mathf.Clamp(lateral.x, -0.5f, 0.5f) * f, 0f, 0f);
                    PoseRotation = _home.Rotation;
                    break;
            }
        }
    }
}
