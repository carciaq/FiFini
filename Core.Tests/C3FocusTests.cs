using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Focus;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Xunit;

namespace Fifini.Core.Tests
{
    public class C3FocusProfileTests
    {
        [Fact]
        public void EveryFocusTargetHasAProfile()
        {
            foreach (FocusTarget t in Enum.GetValues(typeof(FocusTarget)))
                Assert.Equal(t, FocusProfiles.Get(t).Target);
            Assert.Equal(Enum.GetValues(typeof(FocusTarget)).Length, FocusProfiles.Count);
        }

        [Fact]
        public void FullViewHasNoCameraNoOverlaysNoSlowMotion()
        {
            var full = FocusProfiles.Get(FocusTarget.Full);
            Assert.False(full.HasCamera);
            Assert.Equal(DebugOverlays.None, full.Overlays);
            Assert.Equal(1f, full.TimeScale);
            Assert.Null(FocusCards.Get(FocusTarget.Full));
        }

        [Fact]
        public void FocusModesHaveUniqueCamerasOverlaysAndCards()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FocusTarget t in Enum.GetValues(typeof(FocusTarget)))
            {
                if (t == FocusTarget.Full) continue;
                var p = FocusProfiles.Get(t);
                Assert.True(p.HasCamera);
                Assert.StartsWith(FocusProfiles.CameraPrefix, p.CameraName);
                Assert.True(names.Add(p.CameraName));
                Assert.NotEqual(DebugOverlays.None, p.Overlays);
                Assert.InRange(p.TimeScale, 0.1f, 1f);
                Assert.InRange(p.FieldOfView, 10f, 90f);

                var card = FocusCards.Get(t);
                Assert.NotNull(card);
                Assert.Equal(t, card.Target);
                Assert.False(string.IsNullOrWhiteSpace(card.Title));
                Assert.False(string.IsNullOrWhiteSpace(card.Section));
                Assert.NotEmpty(card.Equations);
            }
        }

        [Fact]
        public void CameraNamesMapBackToTheirFocus()
        {
            foreach (FocusTarget t in Enum.GetValues(typeof(FocusTarget)))
            {
                if (t == FocusTarget.Full) continue;
                string name = FocusProfiles.Get(t).CameraName;
                Assert.True(FocusProfiles.TryGetByCameraName(name.ToUpperInvariant(), out var back));
                Assert.Equal(t, back);
            }
            Assert.False(FocusProfiles.IsFocusCamera("Broadcast"));
            Assert.False(FocusProfiles.IsFocusCamera(null));
        }

        [Fact]
        public void BallFocusShowsForcesAndTrajectory()
        {
            var o = FocusProfiles.Get(FocusTarget.Ball).Overlays;
            Assert.True((o & DebugOverlays.BallForces) != 0);
            Assert.True((o & DebugOverlays.Trajectory) != 0);
        }
    }

    public class C3FocusOverlayStateTests
    {
        const DebugOverlays User = DebugOverlays.Wireframe | DebugOverlays.Springs;
        const DebugOverlays FlagSet = DebugOverlays.Springs | DebugOverlays.PinnedParticles | DebugOverlays.WindVectors;

        [Fact]
        public void EnterAddsFocusOverlaysAndLeaveRestoresUserChoice()
        {
            var st = new FocusOverlayState();
            var on = st.Enter(User, FlagSet);
            Assert.Equal(User | FlagSet, on);
            Assert.Equal(User, st.Leave(on));
            Assert.False(st.Active);
        }

        [Fact]
        public void UserToggleDuringFocusIsKeptAfterLeaving()
        {
            var st = new FocusOverlayState();
            var on = st.Enter(User, FlagSet);
            on |= DebugOverlays.BallForces;          // user switches on another overlay
            on &= ~DebugOverlays.Wireframe;          // and switches off one of their own
            on = st.Sync(on);
            Assert.Equal(DebugOverlays.Springs | DebugOverlays.BallForces, st.Leave(on));
        }

        [Fact]
        public void FocusOverlaySwitchedOffByUserStaysOffAndIsNotRestored()
        {
            var st = new FocusOverlayState();
            var on = st.Enter(DebugOverlays.None, FlagSet);
            on &= ~DebugOverlays.WindVectors;
            on = st.Sync(on);
            Assert.Equal(DebugOverlays.Springs | DebugOverlays.PinnedParticles, on);
            Assert.Equal(DebugOverlays.None, st.Leave(on));
        }

        [Fact]
        public void UserOverlayThatIsAlsoAFocusOverlaySurvivesLeave()
        {
            var st = new FocusOverlayState();
            var on = st.Enter(DebugOverlays.Springs, FlagSet);
            Assert.Equal(DebugOverlays.Springs, st.Leave(on));
        }

        [Fact]
        public void SwitchingBetweenFocusesDoesNotLeakOverlays()
        {
            var st = new FocusOverlayState();
            var on = st.Enter(User, FlagSet);
            on = st.Enter(on, DebugOverlays.BallForces | DebugOverlays.Trajectory);
            Assert.Equal(User | DebugOverlays.BallForces | DebugOverlays.Trajectory, on);
            Assert.Equal(User, st.Leave(on));
        }

        [Fact]
        public void LeaveWithoutEnterReturnsCurrent()
        {
            var st = new FocusOverlayState();
            Assert.Equal(User, st.Leave(User));
            Assert.Equal(User, st.Sync(User));
        }
    }

    public class C3FocusTimeScaleTests
    {
        [Fact]
        public void CloseUpSlowsDownAndRestores()
        {
            var st = new FocusTimeScaleState();
            Assert.Equal(0.5f, st.Enter(1f, 0.5f));
            Assert.Equal(1f, st.Leave(0.5f));
        }

        [Fact]
        public void NoSlowMotionFocusLeavesTimeScaleAlone()
        {
            var st = new FocusTimeScaleState();
            Assert.Equal(0.8f, st.Enter(0.8f, 1f));
            Assert.Equal(0.8f, st.Leave(0.8f));
        }

        [Fact]
        public void AlreadySlowerUserValueIsKept()
        {
            var st = new FocusTimeScaleState();
            Assert.Equal(0.2f, st.Enter(0.2f, 0.5f));
            Assert.Equal(0.2f, st.Leave(0.2f));
        }

        [Fact]
        public void UserChangeDuringFocusWinsOnLeave()
        {
            var st = new FocusTimeScaleState();
            st.Enter(1f, 0.4f);
            Assert.Equal(0.7f, st.Leave(0.7f));
        }

        [Fact]
        public void SwitchingFocusesRestoresTheOriginalValue()
        {
            var st = new FocusTimeScaleState();
            float ts = st.Enter(1f, 0.4f);   // Net
            ts = st.Enter(ts, 0.5f);         // Ball
            Assert.Equal(0.5f, ts);
            ts = st.Enter(ts, 1f);           // Flag: no slow motion
            Assert.Equal(1f, ts);
            Assert.Equal(1f, st.Leave(ts));
        }
    }

    public class C3FocusFramingTests
    {
        const float Eps = 1e-4f;

        [Fact]
        public void FlagOrbitKeepsRadiusAndLooksAtFlag()
        {
            var centre = new Vector3(34f, 1.3f, 0f);
            for (int i = 0; i < 12; i++)
            {
                var shot = FocusFraming.FlagOrbit(centre, i * 0.5f, 2.6f, 0.5f);
                var flat = new Vector3(shot.Camera.X - centre.X, 0f, shot.Camera.Z - centre.Z);
                Assert.InRange(flat.Length(), 2.6f - Eps, 2.6f + Eps);
                Assert.Equal(centre, shot.LookAt);
                Assert.True(shot.Camera.Y >= 0.3f);
            }
        }

        [Fact]
        public void OrbitAngleWraps()
        {
            Assert.InRange(FocusFraming.OrbitAngle(30f, 12f), 0f, 2f * MathF.PI);
            Assert.InRange(FocusFraming.OrbitAngle(-5f, 90f), 0f, 2f * MathF.PI);
            Assert.Equal(FocusFraming.OrbitAngle(0f, 0f, 90f), MathF.PI / 2f, 4);
        }

        [Fact]
        public void NetCameraIsBehindTheNetLookingIntoThePitch()
        {
            var shot = FocusFraming.NetBulge(new Vector3(20f, 0.11f, 11f));
            Assert.True(shot.Camera.Z < -PitchGeometry.GoalDepthBottom);
            Assert.True(shot.LookAt.Z > shot.Camera.Z);
            Assert.True(MathF.Abs(shot.LookAt.X) < PitchGeometry.GoalWidth / 2f);   // far-off ball: aim stays in the goal
            Assert.InRange(shot.LookAt.Y, 0f, PitchGeometry.GoalHeight);
        }

        [Fact]
        public void BallChaseSitsBehindTheBallAndLooksAhead()
        {
            var ball = new Vector3(0f, 1f, 10f);
            var v = new Vector3(0f, 2f, -25f);
            var shot = FocusFraming.BallChase(ball, v, new Vector3(0f, 0f, -1f), 0.25f, 4f, 4.5f, 1.4f);
            Assert.True(shot.Camera.Z > ball.Z);                      // behind (ball moves toward −Z)
            Assert.True(shot.LookAt.Z < ball.Z);                      // aims ahead
            Assert.True((shot.LookAt - ball).Length() <= 4f + Eps);   // look-ahead capped
            Assert.Equal(ball.Y + 1.4f, shot.Camera.Y, 4);
        }

        [Fact]
        public void ChaseDirectionIgnoresSlowBallAndTurnsTowardMotion()
        {
            var prev = new Vector3(0f, 0f, -1f);
            Assert.Equal(prev, FocusFraming.ChaseDirection(prev, new Vector3(0.2f, 0f, 0f), 0.5f));
            var d = FocusFraming.ChaseDirection(prev, new Vector3(10f, 5f, 0f), 1f);
            Assert.Equal(1f, d.X, 4);
            Assert.Equal(0f, d.Y, 4);
            var half = FocusFraming.ChaseDirection(prev, new Vector3(10f, 0f, 0f), 0.5f);
            Assert.Equal(1f, half.Length(), 4);
            Assert.True(half.X > 0f && half.Z < 0f);
            var reversed = FocusFraming.ChaseDirection(prev, new Vector3(0f, 0f, 10f), 0.5f);
            Assert.Equal(1f, reversed.Length(), 4);
            Assert.False(float.IsNaN(reversed.X));
        }

        [Fact]
        public void PlayerMidShotIsInFrontAtChestHeight()
        {
            var feet = new Vector3(0f, 0f, 12f);
            var forward = new Vector3(0f, 0f, -1f);
            var shot = FocusFraming.PlayerMid(feet, forward, 4f, 35f, 1.45f, 1.15f);
            var flat = new Vector3(shot.Camera.X - feet.X, 0f, shot.Camera.Z - feet.Z);
            Assert.Equal(4f, flat.Length(), 3);
            Assert.True(Vector3.Dot(flat, forward) > 0f);   // in front of the player
            Assert.Equal(1.45f, shot.Camera.Y, 4);
            Assert.Equal(1.15f, shot.LookAt.Y, 4);
        }

        [Fact]
        public void GrassCameraIsLowAndLooksAtTheGround()
        {
            var shot = FocusFraming.GrassLow(new Vector3(3f, 0.8f, 6f), new Vector3(1f, 0f, 0f), 2.2f, 0.18f);
            Assert.Equal(0.18f, shot.Camera.Y, 4);
            Assert.InRange(shot.LookAt.Y, 0f, 0.1f);
            Assert.Equal(3f, shot.LookAt.X, 4);
            Assert.Equal(2.2f, new Vector3(shot.Camera.X - 3f, 0f, shot.Camera.Z - 6f).Length(), 4);
        }

        [Fact]
        public void LandingPointIsFirstGroundContactAfterFlight()
        {
            var path = new List<Vector3>
            {
                new Vector3(0f, 0.11f, 11f), new Vector3(0f, 1f, 9f), new Vector3(0f, 0.5f, 7f),
                new Vector3(0f, 0.12f, 6f), new Vector3(0f, 0.11f, 5f),
            };
            Assert.Equal(new Vector3(0f, 0.12f, 6f), FocusFraming.LandingPoint(path, 0f, 0.11f, Vector3.Zero));
            var fallback = new Vector3(1f, 2f, 3f);
            Assert.Equal(fallback, FocusFraming.LandingPoint(new List<Vector3>(), 0f, 0.11f, fallback));
            var neverDown = new List<Vector3> { new Vector3(0f, 2f, 0f), new Vector3(0f, 3f, 1f) };
            Assert.Equal(neverDown[1], FocusFraming.LandingPoint(neverDown, 0f, 0.11f, fallback));
        }

        [Fact]
        public void OffsetIsCameraMinusLook()
        {
            var shot = new FocusShot(new Vector3(1f, 2f, 3f), new Vector3(0.5f, 0f, 1f));
            Assert.Equal(new Vector3(0.5f, 2f, 2f), shot.Offset);
        }
    }
}
