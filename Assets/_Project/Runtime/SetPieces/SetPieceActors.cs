using System;
using System.Collections.Generic;
using Fifini.Core.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>Where an actor stands and which way it faces (feet on the ground).</summary>
    [Serializable]
    public struct SetPiecePose
    {
        public Vector3 Position;
        public Quaternion Rotation;

        public SetPiecePose(Vector3 position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        /// <summary>Standing at <paramref name="position"/> (Y forced to 0), facing <paramref name="lookAt"/> horizontally.</summary>
        public static SetPiecePose Facing(Vector3 position, Vector3 lookAt)
        {
            position.y = 0f;
            Vector3 d = lookAt - position;
            d.y = 0f;
            var rot = d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d.normalized, Vector3.up) : Quaternion.identity;
            return new SetPiecePose(position, rot);
        }
    }

    /// <summary>
    /// The player who takes the set piece (contract between C2 and C1). The <see cref="SetPieceDirector"/> finds every
    /// enabled MonoBehaviour implementing it and uses the one with the highest <see cref="Priority"/>; the capsule
    /// placeholder (<see cref="MannequinKicker"/>) has priority 0, so any real implementation with a higher priority wins.
    /// All timing must follow the simulation clock (<c>SimulationHost.Instance.Clock.Time</c>), never <c>Time.deltaTime</c>.
    /// </summary>
    public interface ISetPieceKicker
    {
        /// <summary>Higher wins when several kickers exist. Placeholders return 0; real ones should return ≥ 10.</summary>
        int Priority { get; }

        /// <summary>True from <see cref="BeginRunUp"/> until the run-up (and follow-through) is over.</summary>
        bool IsBusy { get; }

        /// <summary>Stand ready, still, at <paramref name="pose"/> (called in Setup/Aim and after every reset).</summary>
        void ResetTo(SetPiecePose pose);

        /// <summary>
        /// Run up to the ball at <paramref name="ballPosition"/> and kick toward <paramref name="target"/>. Must call
        /// <paramref name="onContact"/> exactly once, at the moment the foot meets the ball (an animation event, a
        /// timer on simulated time, or synchronously from this call for a kicker without animation). The director
        /// launches the ball from that callback.
        /// </summary>
        void BeginRunUp(Vector3 ballPosition, Vector3 target, Action onContact);

        /// <summary>Abort a run-up without calling the contact callback (sequence reset).</summary>
        void Cancel();
    }

    /// <summary>What the goalkeeper must do for one shot (times are simulated seconds, <c>SimClock.Time</c>).</summary>
    public struct KeeperDiveCommand
    {
        public KeeperAction Action;
        /// <summary>Where the hands should be at <see cref="ArriveTime"/> (world space).</summary>
        public Vector3 Intercept;
        /// <summary>When the keeper starts moving (contact time + reaction delay).</summary>
        public float StartTime;
        /// <summary>When the hands reach <see cref="Intercept"/>.</summary>
        public float ArriveTime;
        /// <summary>The keeper will touch the ball (the director applies the parry to the ball itself).</summary>
        public bool WillSave;
    }

    /// <summary>
    /// The goalkeeper (contract between C2 and C1). Found like <see cref="ISetPieceKicker"/>; placeholder:
    /// <see cref="MannequinKeeper"/>. The keeper only animates: the save itself (ball deflection) is applied by the
    /// director so physics stays deterministic. ("Reset" is not used as a name because MonoBehaviour.Reset is an
    /// editor message; <see cref="Idle"/> is the reset.)
    /// </summary>
    public interface ISetPieceKeeper
    {
        int Priority { get; }

        /// <summary>Stand set at <paramref name="pose"/>, ready (also cancels any dive).</summary>
        void Idle(SetPiecePose pose);

        /// <summary>Dive / jump / stay as planned by the goalkeeper brain.</summary>
        void Dive(KeeperDiveCommand command);
    }

    /// <summary>
    /// Visuals of the free-kick wall (optional contract for C1: copies of the player in idle/jump animations).
    /// The ball collides with capsules owned by the director (<see cref="FreeKickWall"/>), not with these visuals.
    /// </summary>
    public interface ISetPieceWallVisual
    {
        int Priority { get; }

        /// <summary>Show one player per foot position, all facing <paramref name="lookAt"/>; an empty list hides the wall.</summary>
        void Show(IReadOnlyList<Vector3> feet, Vector3 lookAt);

        /// <summary>Current jump height of every player (feet above the ground), m.</summary>
        void SetJumpHeight(float height);
    }

    /// <summary>Finds the highest-priority enabled implementation of an actor interface in the loaded scenes.</summary>
    public static class SetPieceActorFinder
    {
        public static T FindBest<T>(Func<T, int> priority) where T : class
        {
            T best = null;
            int bestPriority = int.MinValue;
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude,
                                                                                  FindObjectsSortMode.None))
            {
                if (!mb.isActiveAndEnabled || !(mb is T candidate)) continue;
                int p = priority(candidate);
                if (best == null || p > bestPriority)
                {
                    best = candidate;
                    bestPriority = p;
                }
            }
            return best;
        }

        /// <summary>Disables the GameObjects of placeholder implementations other than <paramref name="chosen"/>.</summary>
        public static void HidePlaceholders<T>(T chosen) where T : class
        {
            if (chosen == null || chosen is IPlaceholderActor) return;
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude,
                                                                                  FindObjectsSortMode.None))
                if (mb is T && mb is IPlaceholderActor && !ReferenceEquals(mb, chosen)) mb.gameObject.SetActive(false);
        }
    }

    /// <summary>Marks C2's capsule placeholders, which step aside when a real actor exists.</summary>
    public interface IPlaceholderActor { }
}
