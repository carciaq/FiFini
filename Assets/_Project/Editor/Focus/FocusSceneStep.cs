using Fifini.Core.Focus;
using Fifini.Core.Settings;
using Fifini.Runtime;
using Fifini.Runtime.Focus;
using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.EditorTools.Focus
{
    /// <summary>
    /// C3 · 950: focus modes. Creates one low-priority Cinemachine camera per focus (Flag, Net, Player, Ball, Grass)
    /// with a CinemachineFollow + CinemachineRotationComposer aimed at its own aim transform, adds them to B4's
    /// <see cref="CameraRig"/> as "Focus · &lt;name&gt;", and adds the <see cref="FocusDirector"/> (reacts to
    /// SimSettings.Focus) and the <see cref="FocusInfoCard"/> (info card on B6's UI document).
    /// </summary>
    public sealed class FocusSceneStep : ISceneBuildStep
    {
        public int Order => 950;
        public string Name => "C3 Focus modes (cameras, director, info card)";

        static readonly FocusTarget[] Targets =
            { FocusTarget.Flag, FocusTarget.Net, FocusTarget.Player, FocusTarget.Ball, FocusTarget.Grass };

        public void Build(SceneBuildContext ctx)
        {
            var rig = ctx.Cameras != null ? ctx.Cameras.GetComponentInChildren<CameraRig>(true) : null;
            if (rig == null)
                Debug.LogWarning("[FiFini] C3: no CameraRig found (B4 step 150); focus cameras are created but cannot be switched.");

            var directorGo = ctx.Create("Focus Director", ctx.Simulation);
            var director = directorGo.AddComponent<FocusDirector>();

            var camerasRoot = ctx.Create("Focus Cameras", ctx.Cameras).transform;
            foreach (var target in Targets)
            {
                var profile = FocusProfiles.Get(target);
                var shot = InitialShot(target);

                var aim = new GameObject("Focus Aim · " + target);
                aim.transform.SetParent(camerasRoot, false);
                aim.transform.position = ToUnity(shot.LookAt);

                var camGo = new GameObject("CM " + profile.CameraName);
                camGo.transform.SetParent(camerasRoot, false);
                camGo.transform.position = ToUnity(shot.Camera);
                camGo.transform.rotation = Quaternion.LookRotation(ToUnity(shot.LookAt - shot.Camera), Vector3.up);

                var cam = camGo.AddComponent<CinemachineCamera>();
                var lens = cam.Lens;
                lens.FieldOfView = profile.FieldOfView;
                lens.NearClipPlane = 0.05f;
                lens.FarClipPlane = 1000f;
                cam.Lens = lens;
                cam.Follow = aim.transform;
                cam.LookAt = aim.transform;
                cam.Priority = 0;   // low: the CameraRig raises it when the focus is active

                var follow = camGo.AddComponent<CinemachineFollow>();
                follow.FollowOffset = ToUnity(shot.Offset);

                var composer = camGo.AddComponent<CinemachineRotationComposer>();
                composer.Damping = new Vector2(0.3f, 0.3f);

                if (rig != null) rig.Add(profile.CameraName, cam);
                director.AddSlot(target, cam, aim.transform);
            }

            // No fixed kicker here: SceneKeys.Kicker may be C2's capsule placeholder, which C2 deactivates when C1's
            // player arrives. The director asks C2's SetPieceDirector at runtime and skips inactive kickers.

            var cardGo = ctx.Create("Focus Info Card", ctx.UI);
            var card = cardGo.AddComponent<FocusInfoCard>();
            if (ctx.TryGet(SceneKeys.UIRoot, out var uiRoot) && uiRoot != null)
                card.Document = uiRoot.GetComponent<UIDocument>();
            else
                Debug.LogWarning("[FiFini] C3: no UI document registered (B6 step 600); the info card looks for one at runtime.");
        }

        /// <summary>Edit-time placement (the director moves the cameras at runtime).</summary>
        static FocusShot InitialShot(FocusTarget target)
        {
            var spot = Fifini.Core.SetPieces.PitchGeometry.PenaltySpot + new NVector3(0f, 0.11f, 0f);
            switch (target)
            {
                case FocusTarget.Flag:
                    return FocusFraming.FlagOrbit(Fifini.Core.SetPieces.PitchGeometry.CornerPositiveX +
                                                  new NVector3(0f, 1.3f, 0f), FocusFraming.OrbitAngle(0f, 0f, 200f));
                case FocusTarget.Net:
                    return FocusFraming.NetBulge(spot);
                case FocusTarget.Player:
                    return FocusFraming.PlayerMid(new NVector3(0f, 0f, 11.6f), new NVector3(0f, 0f, -1f));
                case FocusTarget.Ball:
                    return FocusFraming.BallChase(spot, NVector3.Zero, new NVector3(0f, 0f, -1f));
                default:
                    return FocusFraming.GrassLow(spot, new NVector3(1f, 0f, 0.6f));
            }
        }

        static Vector3 ToUnity(NVector3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
