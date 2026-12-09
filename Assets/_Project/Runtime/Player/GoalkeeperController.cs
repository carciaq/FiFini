using Fifini.Core.SetPieces;
using Fifini.Runtime.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>What the goalkeeper does for a shot (mirrors C2's <c>KeeperAction</c>).</summary>
    public enum GoalkeeperMove { Stay, DiveLeft, DiveRight, Jump }

    /// <summary>
    /// Goalkeeper animation on the shared character: ready stance, dives and catches timed on the simulation clock.
    /// The keeper only animates; deflecting the ball is up to the set-piece logic (C2), so physics stays deterministic.
    ///
    /// A dive is chosen by the side of the intercept point (the Mixamo clip names don't matter: the side each dive
    /// clip moves to is measured, <see cref="PlayerKickProfiles.diveALateralSign"/>). The animator speed makes the
    /// hands arrive at <c>arriveTime</c>, and the sideways root motion is scaled so they arrive at the intercept.
    /// Implements C2's <see cref="ISetPieceKeeper"/> (priority 10, above the capsule mannequin).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GoalkeeperController : MonoBehaviour, ISetPieceKeeper
    {
        [SerializeField] PlayerCharacter character;
        [SerializeField] PlayerKickProfiles profiles;
        [Tooltip("Forward travel of the dive clips is scaled by this (the clips leap ~1.8 m off the line).")]
        [SerializeField] float forwardScale = 0.25f;
        [SerializeField] Vector2 speedRange = new Vector2(0.6f, 2.5f);
        [SerializeField] bool log = true;

        bool _pending, _diving;
        GoalkeeperMove _move;
        Vector3 _intercept;
        float _startTime, _arriveTime, _lateralScale = 1f, _forwardScale = 1f;

        public PlayerCharacter Character { get => character; set { Unhook(); character = value; Hook(); } }
        public PlayerKickProfiles Profiles { get => profiles; set => profiles = value; }

        /// <summary>Higher than C2's placeholder keeper (0).</summary>
        public int Priority => 10;
        public bool IsDiving => _diving;

        void Awake()
        {
            if (character == null) character = GetComponent<PlayerCharacter>();
        }

        void OnEnable() => Hook();
        void OnDisable() => Unhook();

        // The shared controller starts in the outfield idle: take the goalkeeper stance.
        void Start() => Idle(transform.position, transform.rotation);

        void Hook()
        {
            if (character == null || !isActiveAndEnabled) return;
            Unhook();
            character.Animated += OnAnimated;
            character.RootMotionOverride = HandleRootMotion;
        }

        void Unhook()
        {
            if (character == null) return;
            character.Animated -= OnAnimated;
            if (character.RootMotionOverride == HandleRootMotion) character.RootMotionOverride = null;
        }

        /// <summary>Stand set at a pose, ready (also cancels any dive).</summary>
        public void Idle(Vector3 position, Quaternion rotation)
        {
            _pending = false;
            _diving = false;
            if (character == null) return;
            character.Teleport(position, rotation);
            character.Play(PlayerAnimatorIds.KeeperIdle);
        }

        /// <summary>
        /// Dive / jump / stay toward <paramref name="intercept"/> (world): start moving at simulated time
        /// <paramref name="startTime"/>, hands there at <paramref name="arriveTime"/>.
        /// </summary>
        public void Dive(GoalkeeperMove move, Vector3 intercept, float startTime, float arriveTime)
        {
            _move = move;
            _intercept = intercept;
            _startTime = startTime;
            _arriveTime = Mathf.Max(startTime + 0.05f, arriveTime);
            _pending = true;
        }

        void ISetPieceKeeper.Idle(SetPiecePose pose) => Idle(pose.Position, pose.Rotation);

        void ISetPieceKeeper.Dive(KeeperDiveCommand command) =>
            Dive(ToMove(command.Action), command.Intercept, command.StartTime, command.ArriveTime);

        public static GoalkeeperMove ToMove(KeeperAction action)
        {
            switch (action)
            {
                case KeeperAction.DiveLeft: return GoalkeeperMove.DiveLeft;
                case KeeperAction.DiveRight: return GoalkeeperMove.DiveRight;
                case KeeperAction.Jump: return GoalkeeperMove.Jump;
                default: return GoalkeeperMove.Stay;
            }
        }

        /// <summary>Picks the move from the intercept point (for callers without a goalkeeper brain).</summary>
        public void React(Vector3 intercept, float startTime, float arriveTime)
        {
            float lateral = Vector3.Dot(intercept - transform.position, transform.right);
            GoalkeeperMove move = Mathf.Abs(lateral) < 0.6f
                ? (intercept.y > 1.9f ? GoalkeeperMove.Jump : GoalkeeperMove.Stay)
                : (lateral < 0f ? GoalkeeperMove.DiveLeft : GoalkeeperMove.DiveRight);
            Dive(move, intercept, startTime, arriveTime);
        }

        void OnAnimated(float dt)
        {
            if (!_pending || character.SimTime + 1e-4f < _startTime) return;
            _pending = false;
            StartMove();
        }

        void StartMove()
        {
            var p = profiles;
            float reach = p != null ? p.diveReachTime : 1f;
            float hipTravel = p != null ? p.diveHipTravel : 1.31f;
            float armReach = p != null ? p.diveArmReach : 0.62f;
            float signA = p != null ? Mathf.Sign(p.diveALateralSign) : 1f;
            float lateral = Vector3.Dot(_intercept - transform.position, transform.right);
            int moveId;
            string state;

            if (_move == GoalkeeperMove.DiveLeft || _move == GoalkeeperMove.DiveRight)
            {
                float side = Mathf.Abs(lateral) > 0.05f ? Mathf.Sign(lateral) : (_move == GoalkeeperMove.DiveRight ? 1f : -1f);
                bool useA = Mathf.Approximately(side, signA);
                moveId = useA ? PlayerAnimatorIds.KeeperMoveDiveA : PlayerAnimatorIds.KeeperMoveDiveB;
                state = useA ? PlayerAnimatorIds.KeeperDiveA : PlayerAnimatorIds.KeeperDiveB;
                _lateralScale = Mathf.Clamp((Mathf.Abs(lateral) - armReach) / Mathf.Max(0.1f, hipTravel), 0.2f, 1.6f);
                _forwardScale = forwardScale;
            }
            else
            {
                reach = p != null ? p.catchReachTime : 0.8f;
                moveId = _move == GoalkeeperMove.Jump ? PlayerAnimatorIds.KeeperMoveJump : PlayerAnimatorIds.KeeperMoveCatch;
                state = PlayerAnimatorIds.KeeperCatch;
                _lateralScale = 1f;
                _forwardScale = forwardScale;
            }

            float available = Mathf.Max(0.05f, _arriveTime - character.SimTime);
            float speed = Mathf.Clamp(reach / available, speedRange.x, speedRange.y);
            character.SetInteger(PlayerAnimatorIds.KeeperMoveHash, moveId);
            character.SetTrigger(PlayerAnimatorIds.KeeperGoHash);
            character.Animator.speed = speed;
            _diving = true;
            if (log)
                Debug.Log($"[FiFini] Keeper: {_move} → {state}, lateral {lateral:F2} m (root scale {_lateralScale:F2}), " +
                          $"speed ×{speed:F2}", this);
        }

        bool HandleRootMotion(Vector3 deltaPosition, Quaternion deltaRotation, float dt)
        {
            if (!_diving) return false;
            Vector3 local = transform.InverseTransformDirection(deltaPosition);
            local.x *= _lateralScale;
            local.z *= _forwardScale;
            local.y = 0f;
            transform.position += transform.TransformDirection(local);
            return true;
        }
    }
}
