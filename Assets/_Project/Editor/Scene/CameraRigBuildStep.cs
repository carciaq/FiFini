using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEngine;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// B4 · 150: Cinemachine 3 camera rig. Adds a CinemachineBrain to the main camera and four CinemachineCameras:
    /// 1 Broadcast (gantry in the main stand, pans and zooms softly after the ball), 2 Pitch-side (low, on the +X
    /// touchline), 3 Free orbit (mouse), 4 Behind goal (elevated, for penalties / free kicks). A
    /// <see cref="CameraRig"/> switches them (keys 1–4, C cycles); a <see cref="CameraFocusPoint"/> gives the
    /// tracking cameras a smoothed target that follows the GameObject named "Ball" when one exists.
    /// </summary>
    public sealed class CameraRigBuildStep : ISceneBuildStep
    {
        public int Order => 150;
        public string Name => "B4 Cameras (Cinemachine rig)";

        public void Build(SceneBuildContext ctx)
        {
            if (ctx.TryGet(SceneKeys.MainCamera, out var camGo) && camGo != null)
            {
                var brain = camGo.GetComponent<CinemachineBrain>();
                if (brain == null) brain = camGo.AddComponent<CinemachineBrain>();
                brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, 1.2f);
            }
            else
            {
                Debug.LogWarning("[FiFini] No main camera registered; the Cinemachine rig has no brain.");
            }

            var focusGo = ctx.Create("Camera Focus", ctx.Cameras);
            focusGo.transform.localPosition = StadiumLayout.DefaultFocus;
            var focus = focusGo.AddComponent<CameraFocusPoint>();
            focus.RestPosition = StadiumLayout.DefaultFocus;

            var rigGo = ctx.Create("Camera Rig", ctx.Cameras);
            var rig = rigGo.AddComponent<CameraRig>();

            float hw = StadiumLayout.HalfWidth;

            // 1 · Broadcast: gantry hanging under the main-stand roof, ~55 m from the box, long lens.
            var broadcast = CreateCamera(rigGo.transform, "CM Broadcast",
                new Vector3(-(hw + StadiumLayout.StandSetbackSide + 11f), 17f, 28f), focus.transform, 26f);
            AddComposer(broadcast, new Vector2(1.6f, 1.0f));
            var zoom = broadcast.gameObject.AddComponent<CinemachineFollowZoom>();
            zoom.Width = 34f;
            zoom.Damping = 2.5f;
            zoom.FovRange = new Vector2(12f, 32f);
            rig.Add("Broadcast", broadcast);

            // 2 · Pitch-side: photographer position inside the +X advertising boards.
            var side = CreateCamera(rigGo.transform, "CM Pitch-side",
                new Vector3(hw + StadiumLayout.BoardOffsetSide - 1.6f, 1.5f, 21f), focus.transform, 42f);
            AddComposer(side, new Vector2(0.9f, 0.6f));
            rig.Add("Pitch-side", side);

            // 3 · Free orbit: transform driven by FreeOrbitCamera (no Cinemachine body/aim components).
            var orbit = CreateCamera(rigGo.transform, "CM Free Orbit", new Vector3(14f, 10f, 34f), null, 45f);
            var orbitCtl = orbit.gameObject.AddComponent<FreeOrbitCamera>();
            orbitCtl.SetState(StadiumLayout.DefaultFocus, -150f, 22f, 30f);
            rig.Add("Free orbit", orbit);

            // 4 · Behind goal: elevated in the end stand, looking down the pitch over the goal.
            var behind = CreateCamera(rigGo.transform, "CM Behind Goal",
                new Vector3(0f, 11f, -(StadiumLayout.StandSetbackEnd + 12f)), focus.transform, 34f);
            AddComposer(behind, new Vector2(1.2f, 0.8f));
            rig.Add("Behind goal", behind);

            // 5 · Free fly: fly anywhere (right mouse = look, W/A/S/D/Q/E = move), driven by FreeFlyCamera.
            var flyStart = new Vector3(18f, 3f, 30f);
            var fly = CreateCamera(rigGo.transform, "CM Free Fly", flyStart, null, 55f);
            fly.gameObject.AddComponent<FreeFlyCamera>()
               .StartFrom(flyStart, Quaternion.LookRotation(StadiumLayout.DefaultFocus - flyStart, Vector3.up));
            rig.Add("Free fly", fly);

            rig.Activate(0);
        }

        static CinemachineCamera CreateCamera(Transform parent, string name, Vector3 position, Transform lookAt, float fov)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            Vector3 target = lookAt != null ? lookAt.position : StadiumLayout.DefaultFocus;
            go.transform.rotation = Quaternion.LookRotation(target - position, Vector3.up);

            var cam = go.AddComponent<CinemachineCamera>();
            var lens = cam.Lens;
            lens.FieldOfView = fov;
            lens.NearClipPlane = 0.1f;
            lens.FarClipPlane = 1000f;
            cam.Lens = lens;
            if (lookAt != null) cam.LookAt = lookAt;
            cam.Priority = 0;
            return cam;
        }

        static void AddComposer(CinemachineCamera cam, Vector2 damping)
        {
            var composer = cam.gameObject.AddComponent<CinemachineRotationComposer>();
            composer.Damping = damping;
        }
    }
}
