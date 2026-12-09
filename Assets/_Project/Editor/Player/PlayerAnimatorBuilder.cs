using System.Collections.Generic;
using Fifini.Core.Player;
using Fifini.Runtime;
using Fifini.Runtime.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Fifini.EditorTools
{
    /// <summary>
    /// Builds Art/Player/PlayerAnimator.controller from the imported clips:
    /// <code>
    /// Idle ⇄ RunUp (1D blend Jog → JogDiagonal on RunAngle)       Running
    /// Idle/RunUp → KickStrike | KickPenalty | KickPass          Kick + KickType (0/1/2)
    /// Kick* → Idle                                              exit time
    /// Any → GKDiveA | GKDiveB | GKCatch | WallJump              KeeperGo + KeeperMove (1/2/3/4)
    /// GKCatch, WallJump → GKIdle                                exit time (dives stay down until reset)
    /// </code>
    /// The scripts also jump straight into states with Animator.Play for resets.
    /// </summary>
    public static class PlayerAnimatorBuilder
    {
        public static AnimatorController Build()
        {
            PlayerPaths.EnsureFolder(PlayerPaths.ArtFolder);
            if (AssetDatabase.LoadAssetAtPath<Object>(PlayerPaths.Controller) != null)
                AssetDatabase.DeleteAsset(PlayerPaths.Controller);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(PlayerPaths.Controller);

            controller.AddParameter(PlayerAnimatorIds.Running, AnimatorControllerParameterType.Bool);
            controller.AddParameter(PlayerAnimatorIds.RunAngle, AnimatorControllerParameterType.Float);
            controller.AddParameter(PlayerAnimatorIds.Kick, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(PlayerAnimatorIds.KickType, AnimatorControllerParameterType.Int);
            controller.AddParameter(PlayerAnimatorIds.KeeperGo, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(PlayerAnimatorIds.KeeperMove, AnimatorControllerParameterType.Int);

            var sm = controller.layers[0].stateMachine;
            var idle = State(sm, PlayerAnimatorIds.Idle, "OffensiveIdle", new Vector3(300, 0));
            var runUp = controller.CreateBlendTreeInController(PlayerAnimatorIds.RunUp, out var tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = PlayerAnimatorIds.RunAngle;
            tree.useAutomaticThresholds = false;
            AddChild(tree, "JogForward", 0f);
            AddChild(tree, "JogForwardDiagonal", 1f);
            SetPosition(sm, runUp, new Vector3(300, 120));

            var strike = State(sm, PlayerAnimatorIds.KickStrike, "StrikeFowardJog", new Vector3(600, 0));
            var penalty = State(sm, PlayerAnimatorIds.KickPenalty, "SoccerPenaltyKick", new Vector3(600, 80));
            var pass = State(sm, PlayerAnimatorIds.KickPass, "SoccerPass", new Vector3(600, 160));

            var gkIdle = State(sm, PlayerAnimatorIds.KeeperIdle, "GoalkeeperIdle", new Vector3(300, 320));
            var diveA = State(sm, PlayerAnimatorIds.KeeperDiveA, "GoalkeeperDivingLeft", new Vector3(600, 280));
            var diveB = State(sm, PlayerAnimatorIds.KeeperDiveB, "GoalkeeperDivingRight", new Vector3(600, 340));
            var catchState = State(sm, PlayerAnimatorIds.KeeperCatch, "GoalkeeperCatch", new Vector3(600, 400));
            var wallJump = State(sm, PlayerAnimatorIds.WallJump, "Jumping", new Vector3(600, 460));
            sm.defaultState = idle;

            // Kicks (from the run-up or standing). Added first so they are checked before RunUp → Idle.
            foreach (var from in new[] { idle, runUp })
            {
                KickTransition(from, strike, PlayerAnimatorIds.KickTypeStrike);
                KickTransition(from, penalty, PlayerAnimatorIds.KickTypePenalty);
                KickTransition(from, pass, PlayerAnimatorIds.KickTypePass);
            }
            // Locomotion (after the kicks: a kick wins when Running turns off in the same step)
            Transition(idle, runUp, 0.15f).AddCondition(AnimatorConditionMode.If, 0f, PlayerAnimatorIds.Running);
            Transition(runUp, idle, 0.2f).AddCondition(AnimatorConditionMode.IfNot, 0f, PlayerAnimatorIds.Running);

            foreach (var kick in new[] { strike, penalty, pass })
            {
                var back = kick.AddTransition(idle);
                back.hasExitTime = true;
                back.exitTime = 0.92f;
                back.duration = 0.25f;
            }

            // Goalkeeper
            KeeperTransition(sm, diveA, PlayerAnimatorIds.KeeperMoveDiveA);
            KeeperTransition(sm, diveB, PlayerAnimatorIds.KeeperMoveDiveB);
            KeeperTransition(sm, catchState, PlayerAnimatorIds.KeeperMoveCatch);
            KeeperTransition(sm, wallJump, PlayerAnimatorIds.KeeperMoveJump);
            foreach (var s in new[] { catchState, wallJump })
            {
                var back = s.AddTransition(gkIdle);
                back.hasExitTime = true;
                back.exitTime = 0.95f;
                back.duration = 0.25f;
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        static AnimatorState State(AnimatorStateMachine sm, string name, string clipFile, Vector3 position)
        {
            var state = sm.AddState(name, position);
            state.motion = PlayerClips.Load(clipFile);
            state.writeDefaultValues = true;
            if (state.motion == null) Debug.LogWarning($"[FiFini] Clip {clipFile}.fbx not found or not imported; state {name} is empty.");
            return state;
        }

        static void AddChild(BlendTree tree, string clipFile, float threshold)
        {
            var clip = PlayerClips.Load(clipFile);
            if (clip == null)
            {
                Debug.LogWarning($"[FiFini] Clip {clipFile}.fbx not found; the run-up blend is incomplete.");
                return;
            }
            tree.AddChild(clip, threshold);
        }

        static void SetPosition(AnimatorStateMachine sm, AnimatorState state, Vector3 position)
        {
            var states = sm.states;
            for (int i = 0; i < states.Length; i++)
                if (states[i].state == state) states[i].position = position;
            sm.states = states;
        }

        static AnimatorStateTransition Transition(AnimatorState from, AnimatorState to, float duration)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = duration;
            return t;
        }

        static void KickTransition(AnimatorState from, AnimatorState to, int type)
        {
            var t = Transition(from, to, 0.08f);
            t.AddCondition(AnimatorConditionMode.If, 0f, PlayerAnimatorIds.Kick);
            t.AddCondition(AnimatorConditionMode.Equals, type, PlayerAnimatorIds.KickType);
        }

        static void KeeperTransition(AnimatorStateMachine sm, AnimatorState to, int move)
        {
            var t = sm.AddAnyStateTransition(to);
            t.hasExitTime = false;
            t.duration = 0.1f;
            t.canTransitionToSelf = false;
            t.AddCondition(AnimatorConditionMode.If, 0f, PlayerAnimatorIds.KeeperGo);
            t.AddCondition(AnimatorConditionMode.Equals, move, PlayerAnimatorIds.KeeperMove);
        }
    }

    /// <summary>
    /// Detects the foot-contact time of each kick clip: the clip is played on a hidden copy of the character with a
    /// PlayableGraph (60 samples/s), and <see cref="FootContactDetector"/> picks the fastest low instep sample of the
    /// right foot. Results go into the profiles asset; the clips are then reimported so the contact events move.
    /// </summary>
    public static class PlayerContactDetection
    {
        static float MaxDisplacement(List<System.Numerics.Vector3> positions)
        {
            float max = 0f;
            for (int i = 1; i < positions.Count; i++)
                max = Mathf.Max(max, System.Numerics.Vector3.Distance(positions[i], positions[0]));
            return max;
        }

        public static List<string> Detect(PlayerKickProfiles profiles)
        {
            var report = new List<string>();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPaths.Model);
            if (model == null)
            {
                report.Add("Player.fbx not found");
                return report;
            }
            var go = Object.Instantiate(model);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var animator = go.GetComponent<Animator>();
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                {
                    report.Add("Player.fbx is not imported as Humanoid yet");
                    return report;
                }
                animator.applyRootMotion = false;
                var toes = animator.GetBoneTransform(HumanBodyBones.RightToes);
                var foot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (foot == null)
                {
                    report.Add("no right foot bone");
                    return report;
                }

                foreach (var (style, data) in profiles.All())
                {
                    var role = PlayerClips.ForKick(style);
                    var clip = PlayerClips.Load(role.File);
                    if (clip == null)
                    {
                        report.Add($"{role.File}: clip missing, default timing kept");
                        continue;
                    }
                    var times = new List<float>();
                    var positions = new List<System.Numerics.Vector3>();
                    var graph = PlayableGraph.Create("FiFini contact detection");
                    try
                    {
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var output = AnimationPlayableOutput.Create(graph, "pose", animator);
                        var playable = AnimationClipPlayable.Create(graph, clip);
                        playable.SetApplyFootIK(false);
                        output.SetSourcePlayable(playable);
                        int samples = Mathf.Max(3, Mathf.CeilToInt(clip.length * 60f));
                        for (int i = 0; i <= samples; i++)
                        {
                            float t = clip.length * i / samples;
                            playable.SetTime(t);
                            graph.Evaluate(0f);
                            Vector3 instep = toes != null ? 0.5f * (foot.position + toes.position) : foot.position;
                            times.Add(t);
                            positions.Add(instep.ToNumerics());
                        }
                    }
                    finally
                    {
                        graph.Destroy();
                    }
                    // Integration fix: some editor/batch setups evaluate the PlayableGraph without writing the bone
                    // transforms (the foot never moves). Then sample the clip directly instead.
                    string method = "graph";
                    if (MaxDisplacement(positions) < 0.05f)
                    {
                        method = "SampleAnimation";
                        positions.Clear();
                        foreach (float t in times)
                        {
                            clip.SampleAnimation(go, t);
                            Vector3 instep = toes != null ? 0.5f * (foot.position + toes.position) : foot.position;
                            positions.Add(instep.ToNumerics());
                        }
                    }
                    // Heights relative to the lowest instep sample, so a pose offset (root height) can't hide the strike.
                    float ground = float.MaxValue;
                    foreach (var p in positions) ground = Mathf.Min(ground, p.Y);
                    float fallback = PlayerKickProfiles.DefaultProfile(style).ContactTime;
                    float n = FootContactDetector.Detect(times, positions, clip.length, ground + 0.3f, -1f);
                    data.duration = clip.length;
                    if (n < 0f)
                    {
                        data.contactTime = fallback;
                        data.detected = false;
                        report.Add($"{role.File}: no strike found ({method}, foot moved {MaxDisplacement(positions):F2} m), " +
                                   $"default contact {fallback:F3} kept");
                    }
                    else
                    {
                        data.contactTime = n;
                        data.detected = true;
                        report.Add($"{role.File}: contact at {n:F3} ({n * clip.length:F2} s of {clip.length:F2} s; default {fallback:F3})");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
            EditorUtility.SetDirty(profiles);
            return report;
        }
    }
}
