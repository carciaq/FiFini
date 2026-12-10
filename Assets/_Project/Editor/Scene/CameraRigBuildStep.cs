using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Fifini.Runtime.Game;
using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEngine;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// B4 · 150 (G2d): the game's Cinemachine 3 camera rig. Adds a CinemachineBrain to the main camera (which stays
    /// <c>Camera.main</c>: the swipe input aims with it) and four CinemachineCameras without procedural components —
    /// Overview, Aim, Flight, Goal — under a <see cref="CameraRig"/>. A <see cref="GameCameraDirector"/> on the rig
    /// places them every frame / phase from <see cref="GameCameraFraming"/> and switches them with per-transition
    /// blends. Initial poses here only make the scene look right before Play.
    /// </summary>
    public sealed class CameraRigBuildStep : ISceneBuildStep
    {
        public int Order => 150;
        public string Name => "B4 Cameras (game camera rig)";

        public void Build(SceneBuildContext ctx)
        {
            CinemachineBrain brain = null;
            if (ctx.TryGet(SceneKeys.MainCamera, out var camGo) && camGo != null)
            {
                brain = camGo.GetComponent<CinemachineBrain>();
                if (brain == null) brain = camGo.AddComponent<CinemachineBrain>();
                brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, 0.45f);
            }
            else
            {
                Debug.LogWarning("[FiFini] No main camera registered; the Cinemachine rig has no brain.");
            }

            var rigGo = ctx.Create("Camera Rig", ctx.Cameras);
            var rig = rigGo.AddComponent<CameraRig>();
            if (brain != null) rig.Brain = brain;

            var settings = new GameCameraSettings();
            var bounds = GameCameraBounds.ForStadium(StadiumLayout.BoardOffsetSide - 0.6f, StadiumLayout.BoardOffsetEnd - 0.6f,
                30f, StadiumLayout.PitchLength);

            // Index 0 = start camera.
            AddCamera(rig, CameraRig.Overview, GameCameraFraming.OverviewPose(0f, settings, bounds));
            AddCamera(rig, CameraRig.Aim, GameCameraFraming.AimPose(PitchGeometry.PenaltySpot, settings, bounds));
            NVector3 flightBall = new NVector3(0f, 1f, 6f);
            AddCamera(rig, CameraRig.Flight, GameCameraFraming.FlightPose(flightBall,
                GameCameraFraming.AimAxis(PitchGeometry.PenaltySpot), settings, bounds));
            AddCamera(rig, CameraRig.Goal, GameCameraFraming.GoalPose(new NVector2(0.8f, 0.7f), settings, bounds));

            rigGo.AddComponent<GameCameraDirector>();
            rig.Activate(0);
        }

        static void AddCamera(CameraRig rig, string cameraName, GameCameraPose pose)
        {
            var go = new GameObject("CM " + cameraName);
            go.transform.SetParent(rig.transform, false);
            var position = new Vector3(pose.Position.X, pose.Position.Y, pose.Position.Z);
            var forward = new Vector3(pose.Forward.X, pose.Forward.Y, pose.Forward.Z);
            go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, Vector3.up));

            var cam = go.AddComponent<CinemachineCamera>();
            var lens = cam.Lens;
            lens.FieldOfView = pose.VerticalFov;
            lens.NearClipPlane = 0.1f;
            lens.FarClipPlane = 1000f;
            cam.Lens = lens;
            cam.Priority = 0;
            rig.Add(cameraName, cam);
        }
    }
}
