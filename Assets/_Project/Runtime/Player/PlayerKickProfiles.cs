using System;
using System.Collections.Generic;
using Fifini.Core.Player;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>Which kick animation to use.</summary>
    public enum KickStyle
    {
        /// <summary>Penalty clip for penalties, side-foot pass for slow short kicks, instep strike otherwise.</summary>
        Auto,
        Penalty,
        InstepStrike,
        SidePass,
    }

    /// <summary>Animator state and parameter names of the generated controller (Art/Player/PlayerAnimator.controller).</summary>
    public static class PlayerAnimatorIds
    {
        public const string Idle = "Idle";
        public const string RunUp = "RunUp";
        public const string KickPenalty = "KickPenalty";
        public const string KickStrike = "KickStrike";
        public const string KickPass = "KickPass";
        public const string KeeperIdle = "GKIdle";
        public const string KeeperDiveA = "GKDiveA";
        public const string KeeperDiveB = "GKDiveB";
        public const string KeeperCatch = "GKCatch";
        public const string WallJump = "WallJump";

        /// <summary>Every state, in a fixed order (the index is stored in replays).</summary>
        public static readonly string[] States =
        {
            Idle, RunUp, KickPenalty, KickStrike, KickPass, KeeperIdle, KeeperDiveA, KeeperDiveB, KeeperCatch, WallJump,
        };

        public const string Running = "Running";
        public const string RunAngle = "RunAngle";
        public const string Kick = "Kick";
        public const string KickType = "KickType";
        public const string KeeperGo = "KeeperGo";
        public const string KeeperMove = "KeeperMove";

        /// <summary>Values of the KickType parameter.</summary>
        public const int KickTypeStrike = 0, KickTypePenalty = 1, KickTypePass = 2;
        /// <summary>Values of the KeeperMove parameter.</summary>
        public const int KeeperMoveDiveA = 1, KeeperMoveDiveB = 2, KeeperMoveCatch = 3, KeeperMoveJump = 4;

        /// <summary>Name of the animation event added to the kick clips at foot contact.</summary>
        public const string FootContactEvent = "OnFootContact";

        public static readonly int RunningHash = Animator.StringToHash(Running);
        public static readonly int RunAngleHash = Animator.StringToHash(RunAngle);
        public static readonly int KickHash = Animator.StringToHash(Kick);
        public static readonly int KickTypeHash = Animator.StringToHash(KickType);
        public static readonly int KeeperGoHash = Animator.StringToHash(KeeperGo);
        public static readonly int KeeperMoveHash = Animator.StringToHash(KeeperMove);

        public static string StateFor(KickStyle style)
        {
            switch (style)
            {
                case KickStyle.Penalty: return KickPenalty;
                case KickStyle.SidePass: return KickPass;
                default: return KickStrike;
            }
        }

        public static int KickTypeFor(KickStyle style)
        {
            switch (style)
            {
                case KickStyle.Penalty: return KickTypePenalty;
                case KickStyle.SidePass: return KickTypePass;
                default: return KickTypeStrike;
            }
        }
    }

    /// <summary>Unity-serializable copy of a <see cref="KickClipProfile"/>.</summary>
    [Serializable]
    public sealed class KickProfileData
    {
        public string name = "Kick";
        [Tooltip("Clip length at speed 1, s.")] public float duration = 1.3f;
        [Tooltip("Normalized time of foot contact (detected by FiFini ▸ Player ▸ Build Player Assets).")]
        [Range(0f, 1f)] public float contactTime = 0.3f;
        [Tooltip("Instep at contact in the clip frame (root at the first frame = origin, facing +Z), m.")]
        public Vector3 contactPoint = new Vector3(0f, 0.15f, 1.4f);
        public Vector3 plantFoot = new Vector3(-0.1f, 0.1f, 1.45f);
        public Vector3 rootAtContact = new Vector3(0f, 0f, 1.3f);
        public float plantLeadTime = 0.15f;
        public bool rightFooted = true;
        [Tooltip("The contact time was detected from the imported clip (otherwise it is the built-in default).")]
        public bool detected;

        public KickClipProfile ToCore() => new KickClipProfile
        {
            Name = name, Duration = duration, ContactTime = contactTime,
            ContactPoint = contactPoint.ToNumerics(), PlantFoot = plantFoot.ToNumerics(),
            RootAtContact = rootAtContact.ToNumerics(), PlantLeadTime = plantLeadTime, RightFooted = rightFooted,
        };

        public static KickProfileData From(KickClipProfile p) => new KickProfileData
        {
            name = p.Name, duration = p.Duration, contactTime = p.ContactTime,
            contactPoint = p.ContactPoint.ToUnity(), plantFoot = p.PlantFoot.ToUnity(),
            rootAtContact = p.RootAtContact.ToUnity(), plantLeadTime = p.PlantLeadTime, rightFooted = p.RightFooted,
        };
    }

    /// <summary>
    /// Timing and geometry of the player's animations, generated by FiFini ▸ Player ▸ Build Player Assets
    /// (Art/Player/PlayerKickProfiles.asset). The kick profiles feed <see cref="KickApproachPlanner"/>; the editor
    /// postprocessor reads <see cref="KickProfileData.contactTime"/> to place the foot-contact animation events.
    /// </summary>
    [CreateAssetMenu(menuName = "FiFini/Player Kick Profiles", fileName = "PlayerKickProfiles")]
    public sealed class PlayerKickProfiles : ScriptableObject
    {
        public KickProfileData penalty = KickProfileData.From(KickClipProfile.Penalty());
        public KickProfileData instepStrike = KickProfileData.From(KickClipProfile.InstepStrike());
        public KickProfileData sidePass = KickProfileData.From(KickClipProfile.SidePass());

        [Header("Locomotion")]
        [Tooltip("Root-motion speed of the jog clip, m/s.")] public float jogSpeed = 2.59f;
        [Tooltip("Angle between the facing and the motion of the diagonal jog clip, degrees.")]
        public float diagonalAngle = 45f;

        [Header("Goalkeeper")]
        [Tooltip("Seconds into a dive clip when the hands are furthest out.")] public float diveReachTime = 1.0f;
        [Tooltip("Sideways hip travel of a dive clip at the reach time, m.")] public float diveHipTravel = 1.31f;
        [Tooltip("Sideways reach of the hands beyond the hips at full stretch, m.")] public float diveArmReach = 0.62f;
        [Tooltip("+1 if the GKDiveA clip (GoalkeeperDivingLeft) moves toward the keeper's right (+X when facing +Z).")]
        public float diveALateralSign = 1f;
        [Tooltip("Seconds into the catch clip when the hands are highest.")] public float catchReachTime = 0.8f;

        public KickProfileData For(KickStyle style)
        {
            switch (style)
            {
                case KickStyle.Penalty: return penalty;
                case KickStyle.SidePass: return sidePass;
                default: return instepStrike;
            }
        }

        public IEnumerable<(KickStyle style, KickProfileData data)> All()
        {
            yield return (KickStyle.Penalty, penalty);
            yield return (KickStyle.InstepStrike, instepStrike);
            yield return (KickStyle.SidePass, sidePass);
        }

        /// <summary>Built-in defaults (measured from the imported clips) when no asset is assigned.</summary>
        public static KickClipProfile DefaultProfile(KickStyle style)
        {
            switch (style)
            {
                case KickStyle.Penalty: return KickClipProfile.Penalty();
                case KickStyle.SidePass: return KickClipProfile.SidePass();
                default: return KickClipProfile.InstepStrike();
            }
        }
    }
}
