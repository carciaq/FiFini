using Fifini.Core.Player;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// Foot IK applied after every animation update of a <see cref="PlayerCharacter"/>: an analytic two-bone solve
    /// (<see cref="TwoBoneIkSolver"/>, thigh → shin → ankle) per leg, blended by a weight.
    /// <list type="bullet">
    /// <item><b>Kick goal</b>: moves the leg so the instep (between ankle and toes) reaches a point — the ball's back
    /// at the contact instant.</item>
    /// <item><b>Plant goal</b>: moves the supporting ankle horizontally onto a ground point beside the ball (its
    /// height stays animated, so the heel strike is kept).</item>
    /// </list>
    /// Done on the bone transforms (not with Animation Rigging or OnAnimatorIK) because the Animator is stepped
    /// manually from the simulation clock, and the solve must see this step's pose so the foot meets the ball at the
    /// exact step the ball is launched.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerFootIk : MonoBehaviour
    {
        [SerializeField] Animator animator;

        [Tooltip("The ankle never goes below this height, m.")]
        [SerializeField] float minAnkleHeight = 0.065f;

        [Tooltip("Draw the goals with the Skeleton overlay.")]
        [SerializeField] bool drawGoals = true;

        struct Leg
        {
            public Transform Upper, Lower, Foot, Toes;
            public bool Valid => Upper != null && Lower != null && Foot != null;
        }

        struct Goal
        {
            public bool Kick;
            public Vector3 Target;
            public float Weight;
        }

        Leg _left, _right;
        Goal _goalLeft, _goalRight;
        Vector3 _instepLeft, _instepRight;
        bool _resolved;

        public float MinAnkleHeight { get => minAnkleHeight; set => minAnkleHeight = value; }

        void Awake() => Resolve();

        void Resolve()
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (animator == null || !animator.isHuman) return;
            _left = new Leg
            {
                Upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                Lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                Foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot),
                Toes = animator.GetBoneTransform(HumanBodyBones.LeftToes),
            };
            _right = new Leg
            {
                Upper = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                Lower = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                Foot = animator.GetBoneTransform(HumanBodyBones.RightFoot),
                Toes = animator.GetBoneTransform(HumanBodyBones.RightToes),
            };
            _resolved = _left.Valid && _right.Valid;
        }

        /// <summary>Kicking foot goal: the instep should reach <paramref name="instepTarget"/> (world).</summary>
        public void SetKickGoal(bool rightFoot, Vector3 instepTarget, float weight)
        {
            var g = new Goal { Kick = true, Target = instepTarget, Weight = Mathf.Clamp01(weight) };
            if (rightFoot) _goalRight = g; else _goalLeft = g;
        }

        /// <summary>Supporting foot goal: the ankle should land above <paramref name="groundPoint"/> (world).</summary>
        public void SetPlantGoal(bool rightFoot, Vector3 groundPoint, float weight)
        {
            var g = new Goal { Kick = false, Target = groundPoint, Weight = Mathf.Clamp01(weight) };
            if (rightFoot) _goalRight = g; else _goalLeft = g;
        }

        public void ClearGoals()
        {
            _goalLeft = default;
            _goalRight = default;
        }

        /// <summary>Instep position of a foot as animated in the last update, before IK (world).</summary>
        public Vector3 InstepBeforeIk(bool rightFoot) => rightFoot ? _instepRight : _instepLeft;

        /// <summary>Current instep position of a foot (after IK).</summary>
        public Vector3 Instep(bool rightFoot)
        {
            if (!_resolved) Resolve();
            if (!_resolved) return transform.position;
            return InstepOf(rightFoot ? _right : _left);
        }

        static Vector3 InstepOf(Leg leg)
        {
            if (leg.Toes != null) return 0.5f * (leg.Foot.position + leg.Toes.position);
            return leg.Foot.position + leg.Foot.forward * 0.08f;
        }

        /// <summary>Runs the solve for both legs (called by <see cref="PlayerCharacter"/> after each animation update).</summary>
        public void Apply()
        {
            if (!_resolved) Resolve();
            if (!_resolved) return;
            _instepLeft = InstepOf(_left);
            _instepRight = InstepOf(_right);
            Solve(_left, _goalLeft, _instepLeft);
            Solve(_right, _goalRight, _instepRight);
        }

        void Solve(Leg leg, Goal goal, Vector3 instep)
        {
            if (goal.Weight <= 1e-3f) return;
            Vector3 hip = leg.Upper.position, knee = leg.Lower.position, ankle = leg.Foot.position;
            Vector3 desired;
            if (goal.Kick)
            {
                desired = ankle + (goal.Target - instep) * goal.Weight;
            }
            else
            {
                Vector3 d = goal.Target - ankle;
                d.y = 0f;
                desired = ankle + d * goal.Weight;
            }
            desired.y = Mathf.Max(desired.y, minAnkleHeight);

            // Keep the knee bending the way it already bends (forward), whatever the IK does.
            Vector3 mid = 0.5f * (hip + ankle);
            Vector3 bend = knee - mid;
            if (bend.sqrMagnitude < 1e-6f) bend = transform.forward;
            Vector3 hint = knee + bend.normalized * 0.5f;

            TwoBoneIkSolver.Solve(hip.ToNumerics(), knee.ToNumerics(), ankle.ToNumerics(), desired.ToNumerics(),
                                  hint.ToNumerics(), out var newKnee, out var newAnkle);

            Quaternion footRotation = leg.Foot.rotation;
            leg.Upper.rotation = Quaternion.FromToRotation(knee - hip, newKnee.ToUnity() - hip) * leg.Upper.rotation;
            Vector3 k2 = leg.Lower.position, a2 = leg.Foot.position;
            leg.Lower.rotation = Quaternion.FromToRotation(a2 - k2, newAnkle.ToUnity() - k2) * leg.Lower.rotation;
            leg.Foot.rotation = footRotation;

            if (drawGoals && OverlaysOn())
            {
                Color c = goal.Kick ? new Color(1f, 0.4f, 0.1f) : new Color(0.3f, 0.8f, 1f);
                DebugLines.Circle(goal.Target, Vector3.up, 0.05f + 0.05f * goal.Weight, c, 16);
                DebugLines.Line(ankle, desired, c);
            }
        }

        static bool OverlaysOn()
        {
            var host = SimulationHost.Instance;
            return host != null && host.Settings != null && host.Settings.Has(Fifini.Core.Settings.DebugOverlays.Skeleton);
        }
    }
}
