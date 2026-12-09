using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>C2 (set pieces): legal zones, wall, shot planning.</summary>
    public class C2RulesTests
    {
        [Fact]
        public void PenaltyIsAlwaysOnTheSpot()
        {
            var p = SetPieceRules.Clamp(SetPieceType.Penalty, CornerSide.PositiveX, new Vector3(5f, 0f, 20f));
            Assert.Equal(PitchGeometry.PenaltySpot, p);
            Assert.True(SetPieceRules.IsLegal(SetPieceType.Penalty, CornerSide.PositiveX, PitchGeometry.PenaltySpot));
            Assert.False(SetPieceRules.IsLegal(SetPieceType.Penalty, CornerSide.PositiveX, new Vector3(0f, 0f, 12f)));
        }

        [Theory]
        [InlineData(CornerSide.PositiveX)]
        [InlineData(CornerSide.NegativeX)]
        public void CornerClampStaysInsideTheArc(CornerSide side)
        {
            Vector3 corner = SetPieceRules.CornerSpot(side);
            float inward = side == CornerSide.PositiveX ? -1f : 1f;
            var far = new Vector3(corner.X + 5f * inward, 3f, 4f);
            var c = SetPieceRules.Clamp(SetPieceType.Corner, side, far);
            Assert.Equal(0f, c.Y);
            Assert.InRange(Vector3.Distance(c, corner), 0.999f, 1.001f);
            Assert.True(SetPieceRules.IsLegal(SetPieceType.Corner, side, c));

            // Outside the pitch (behind the goal line / beyond the touch line) is pulled back onto it.
            var outside = SetPieceRules.Clamp(SetPieceType.Corner, side, corner + new Vector3(-inward * 2f, 0f, -2f));
            Assert.True(SetPieceRules.IsLegal(SetPieceType.Corner, side, outside));

            // A point already inside the arc does not move.
            var inside = corner + new Vector3(0.3f * inward, 0f, 0.4f);
            Assert.True(Vector3.Distance(inside, SetPieceRules.Clamp(SetPieceType.Corner, side, inside)) < 1e-5f);
            Assert.False(SetPieceRules.IsLegal(SetPieceType.Corner, side, corner + new Vector3(2f * inward, 0f, 0f)));
        }

        [Fact]
        public void FreeKickInsideTheBoxIsIndirect()
        {
            var inBox = new Vector3(3f, 0f, 10f);
            var outside = new Vector3(3f, 0f, 22f);
            Assert.True(SetPieceRules.IsLegal(SetPieceType.FreeKick, CornerSide.PositiveX, inBox));
            Assert.True(SetPieceRules.IsIndirect(SetPieceType.FreeKick, inBox));
            Assert.False(SetPieceRules.IsIndirect(SetPieceType.FreeKick, outside));
            Assert.False(SetPieceRules.IsIndirect(SetPieceType.Penalty, PitchGeometry.PenaltySpot));

            var clamped = SetPieceRules.Clamp(SetPieceType.FreeKick, CornerSide.PositiveX, new Vector3(60f, 2f, 80f));
            Assert.True(PitchGeometry.OnPitch(clamped));
            Assert.Equal(0f, clamped.Y);
        }

        [Fact]
        public void LegalZoneOutlinesAreClosed()
        {
            foreach (SetPieceType t in Enum.GetValues(typeof(SetPieceType)))
            {
                var o = SetPieceRules.LegalZoneOutline(t, CornerSide.NegativeX);
                Assert.True(o.Count >= 4);
                Assert.True(Vector3.Distance(o[0], o[o.Count - 1]) < 1e-4f);
            }
        }

        [Fact]
        public void WallStandsNineFifteenAwayOnTheLineToGoal()
        {
            var ball = new Vector3(-6f, 0f, 22f);
            var wall = SetPieceRules.WallPositions(ball, 4, 0.5f);
            Assert.Equal(4, wall.Count);
            Vector3 centre = (wall[0] + wall[3]) / 2f;
            Assert.InRange(Vector3.Distance(ball, centre), 9.14f, 9.16f);

            // Centre lies on the ball → goal-centre line.
            Vector3 toGoal = Vector3.Normalize(-ball);
            Vector3 toCentre = Vector3.Normalize(centre - ball);
            Assert.True(Vector3.Dot(toGoal, toCentre) > 0.9999f);

            // Side by side, 0.5 m apart, perpendicular to that line.
            for (int i = 1; i < wall.Count; i++)
            {
                Vector3 step = wall[i] - wall[i - 1];
                Assert.InRange(step.Length(), 0.499f, 0.501f);
                Assert.True(MathF.Abs(Vector3.Dot(Vector3.Normalize(step), toGoal)) < 1e-4f);
                Assert.Equal(0f, wall[i].Y);
            }
        }

        [Fact]
        public void WallCloseToGoalStaysInFrontOfTheLine()
        {
            var wall = SetPieceRules.WallPositions(new Vector3(0f, 0f, 6f), 3);
            Assert.All(wall, p => Assert.InRange(p.Z, 0.1f, 6f));
            Assert.Empty(SetPieceRules.WallPositions(new Vector3(0f, 0f, 20f), 0));
        }

        [Fact]
        public void FreeKickWallCapsulesFollowLayoutAndObstacles()
        {
            var ball = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            int baseline = ball.Obstacles.Count;
            var wall = new FreeKickWall();
            wall.Layout(new Vector3(0f, 0f, 20f), 5);
            wall.Attach(ball);
            Assert.Equal(5, wall.Count);
            Assert.Equal(baseline + 5, ball.Obstacles.Count);
            var cap = wall.Shapes[2];
            Assert.InRange(cap.B.Y + cap.Radius, wall.PlayerHeight - 1e-4f, wall.PlayerHeight + 1e-4f);
            Assert.InRange(cap.A.Z, 10.8f, 10.9f);

            wall.Layout(new Vector3(0f, 0f, 20f), 3);
            Assert.Equal(baseline + 3, ball.Obstacles.Count);

            wall.SetJumpHeight(0.4f, 2f);
            Assert.InRange(wall.Shapes[0].A.Y, wall.PlayerRadius + 0.399f, wall.PlayerRadius + 0.401f);
            Assert.Equal(2f, wall.Shapes[0].VelocityA.Y);

            wall.Detach();
            Assert.Equal(baseline, ball.Obstacles.Count);

            var (h0, _) = FreeKickWall.JumpProfile(0f);
            var (hMid, vMid) = FreeKickWall.JumpProfile(0.3f, 0.45f, 0.6f);
            Assert.Equal(0f, h0);
            Assert.InRange(hMid, 0.449f, 0.451f);
            Assert.InRange(vMid, -1e-4f, 1e-4f);
        }

        [Fact]
        public void GoalTargetSnapsToThreeByThreeGrid()
        {
            var s = ShotPlanner.SnapToGrid(new Vector2(0.05f, 0.95f));
            Assert.InRange(s.X, 1f / 6f - 1e-5f, 1f / 6f + 1e-5f);
            Assert.InRange(s.Y, 5f / 6f - 1e-5f, 5f / 6f + 1e-5f);
            var c = ShotPlanner.SnapToGrid(new Vector2(0.5f, 0.4f));
            Assert.InRange(c.X, 0.4999f, 0.5001f);
            Assert.InRange(c.Y, 0.4999f, 0.5001f);
            var edge = ShotPlanner.SnapToGrid(new Vector2(1f, 0f));
            Assert.InRange(edge.X, 5f / 6f - 1e-5f, 5f / 6f + 1e-5f);
        }

        [Fact]
        public void GoalTargetFromPointInvertsGoalMouthPoint()
        {
            var p = PitchGeometry.GoalMouthPoint(0.2f, 0.7f);
            Assert.True(ShotPlanner.GoalTargetFromPoint(p, out var uv));
            Assert.InRange(uv.X, 0.199f, 0.201f);
            Assert.InRange(uv.Y, 0.699f, 0.701f);
            Assert.False(ShotPlanner.GoalTargetFromPoint(new Vector3(9f, 1f, 0f), out _));
        }

        [Fact]
        public void ControlsMapOntoConfig()
        {
            var cfg = new SetPieceConfig();
            ShotPlanner.ApplyControls(cfg, 1f, -0.5f, ShotStyle.Driven);
            Assert.Equal(ShotPlanner.DrivenMaxSpeed, cfg.Speed);
            Assert.Equal(-0.5f * ShotPlanner.MaxSideSpin, cfg.SideSpin);
            Assert.True(cfg.TopSpin > 0f);
            Assert.InRange(ShotPlanner.PowerOf(cfg), 0.999f, 1.001f);

            ShotPlanner.ApplyControls(cfg, 0f, 0f, ShotStyle.Chipped);
            Assert.Equal(ShotStyle.Chipped, cfg.Style);
            Assert.Equal(ShotPlanner.ChipMinSpeed, cfg.Speed);
            Assert.True(cfg.TopSpin < 0f);
            Assert.True(ShotPlanner.ElevationRange(ShotStyle.Chipped).min > ShotPlanner.ElevationRange(ShotStyle.Driven).min);
        }

        [Fact]
        public void RequestStartsAtBallCentreAndAimsAtTheGoalPlane()
        {
            var cfg = new SetPieceConfig { Type = SetPieceType.FreeKick, KickPosition = new Vector3(4f, 0f, 22f) };
            var r = ShotPlanner.BuildRequest(cfg, 0.11f, 3f);
            Assert.Equal(new Vector3(4f, 0.11f, 22f), r.Start);
            Assert.Equal(0f, r.Target.Z);
            Assert.Equal(-Vector3.UnitZ, r.PlaneNormal);
            Assert.Equal(3f, r.StartTime);

            var corner = new SetPieceConfig
            {
                Type = SetPieceType.Corner, KickPosition = SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.PositiveX),
                UseCrossTarget = true, CrossTarget = new Vector3(1f, 1.8f, 6f),
            };
            var rc = ShotPlanner.BuildRequest(corner, 0.11f);
            Assert.Equal(corner.CrossTarget, rc.Target);
            Assert.Equal(Vector3.Zero, rc.PlaneNormal);
        }
    }

    /// <summary>C2: the set-piece state machine.</summary>
    public class C2SequenceTests
    {
        const float Dt = 1f / 120f;

        static List<SequencePhase> Record(SetPieceSequence s)
        {
            var list = new List<SequencePhase>();
            s.PhaseChanged += (from, to, t) => list.Add(to);
            return list;
        }

        static void Run(SetPieceSequence s, ref float t, float seconds)
        {
            int n = (int)MathF.Ceiling(seconds / Dt);
            for (int i = 0; i < n; i++) { t += Dt; s.Step(Dt, t); }
        }

        [Fact]
        public void InstantKickerRunsThroughEveryPhaseInOrder()
        {
            var s = new SetPieceSequence();
            var phases = Record(s);
            int contacts = 0;
            s.RunUpStarted += t => s.NotifyContact();          // kicker with no animation
            s.ContactReached += (t, forced) => { contacts++; Assert.False(forced); };
            float time = 0f;

            Assert.True(s.RequestKick(time));
            Assert.Equal(SequencePhase.Contact, s.Phase);
            Assert.Equal(1, contacts);

            Run(s, ref time, Dt);
            Assert.Equal(SequencePhase.Flight, s.Phase);
            Assert.True(s.ReportOutcome(ShotOutcome.Goal, time));
            Assert.Equal(SequencePhase.Result, s.Phase);
            Run(s, ref time, s.ResultDuration + Dt);
            Assert.Equal(SequencePhase.Replay, s.Phase);
            s.Reset(time);

            Assert.Equal(new[]
            {
                SequencePhase.Aim, SequencePhase.RunUp, SequencePhase.Contact, SequencePhase.Flight,
                SequencePhase.Result, SequencePhase.Replay, SequencePhase.Setup,
            }, phases);
            Assert.Equal(ShotOutcome.None, s.Outcome);
        }

        [Fact]
        public void AnimatedKickerContactHappensWhenItSays()
        {
            var s = new SetPieceSequence();
            float time = 0f;
            s.BeginAim(time);
            Assert.Equal(SequencePhase.Aim, s.Phase);
            s.RequestKick(time);
            Assert.Equal(SequencePhase.RunUp, s.Phase);
            Run(s, ref time, 1.2f);
            Assert.Equal(SequencePhase.RunUp, s.Phase);
            Assert.True(s.NotifyContact());
            Assert.InRange(s.ContactTime, 1.19f, 1.21f);
            Assert.Equal(SequencePhase.Contact, s.Phase);
        }

        [Fact]
        public void RunUpTimeoutForcesContact()
        {
            var s = new SetPieceSequence { RunUpTimeout = 0.5f };
            bool forced = false;
            s.ContactReached += (t, f) => forced = f;
            float time = 0f;
            s.RequestKick(time);
            Run(s, ref time, 0.6f);
            Assert.True(forced);
            Assert.Equal(SequencePhase.Flight, s.Phase);
        }

        [Fact]
        public void FlightTimeoutUsesTheTimeoutOutcome()
        {
            var s = new SetPieceSequence { MaxFlightTime = 1f, TimeoutOutcome = () => ShotOutcome.Post };
            ShotOutcome got = ShotOutcome.None;
            s.ResultReached += (o, t) => got = o;
            s.RunUpStarted += t => s.NotifyContact();
            float time = 0f;
            s.RequestKick(time);
            Run(s, ref time, 1.2f);
            Assert.Equal(ShotOutcome.Post, got);
            Assert.Equal(SequencePhase.Result, s.Phase);
        }

        [Fact]
        public void CommandsOutOfPhaseAreIgnored()
        {
            var s = new SetPieceSequence();
            Assert.False(s.NotifyContact(0f));
            Assert.False(s.ReportOutcome(ShotOutcome.Goal, 0f));
            s.RequestKick(0f);
            Assert.False(s.RequestKick(0.1f));
            Assert.False(s.BeginAim(0.1f));
            Assert.False(s.ReportOutcome(ShotOutcome.None, 0.1f));
            Assert.True(s.Busy);
        }
    }

    /// <summary>C2: goalkeeper decisions and shot outcomes with the real ball simulator.</summary>
    public class C2KeeperAndOutcomeTests
    {
        const float Dt = 1f / 120f;

        static ShotSolution Solve(ShotRequest r, ShotStyle style = ShotStyle.Driven)
        {
            var solver = new ShootingShotSolver { TimeStep = Dt };
            var (min, max) = ShotPlanner.ElevationRange(style);
            solver.MinElevation = min;
            solver.MaxElevation = max;
            return solver.Solve(r, new BallParams(), new PhysicsEnvironment());
        }

        static BallState Launched(ShotRequest r, ShotSolution s) =>
            new BallState(r.Start) { Velocity = s.Velocity, AngularVelocity = s.AngularVelocity };

        static ShotRequest Penalty(float u, float v, float speed = 25f)
        {
            var cfg = new SetPieceConfig { Type = SetPieceType.Penalty, GoalTarget = new Vector2(u, v), Speed = speed };
            return ShotPlanner.BuildRequest(cfg, new BallParams().Radius);
        }

        [Fact]
        public void PredictedCrossingMatchesTheTarget()
        {
            var r = Penalty(0.15f, 0.6f);
            var sol = Solve(r);
            var c = GoalkeeperBrain.PredictCrossing(Launched(r, sol), new BallParams(), new PhysicsEnvironment(), 0f, 0f, Dt);
            Assert.True(c.Crosses);
            Assert.True(c.OnTarget);
            Assert.True(Vector3.Distance(c.Point, r.Target) < 0.1f, $"crossing {c.Point} target {r.Target}");
            Assert.InRange(c.Time, 0.3f, 0.7f);
        }

        [Fact]
        public void BallMovingAwayNeverCrosses()
        {
            var s = new BallState(new Vector3(0f, 0.11f, 11f)) { Velocity = new Vector3(0f, 2f, 10f) };
            Assert.False(GoalkeeperBrain.PredictCrossing(s, new BallParams(), new PhysicsEnvironment(), 0f, 0.3f).Crosses);
        }

        [Theory]
        [InlineData(0.05f, 0.3f, KeeperAction.DiveLeft)]
        [InlineData(0.95f, 0.3f, KeeperAction.DiveRight)]
        [InlineData(0.5f, 0.2f, KeeperAction.Stay)]
        [InlineData(0.5f, 0.95f, KeeperAction.Jump)]
        public void KeeperPicksTheDiveSide(float u, float v, KeeperAction expected)
        {
            var r = Penalty(u, v);
            var d = new GoalkeeperBrain().Decide(Launched(r, Solve(r)), new BallParams(), new PhysicsEnvironment(), 0f,
                                                 0.5f, 0.2f, 1, Dt);
            Assert.Equal(expected, d.Action);
            Assert.Equal(0.2f, d.StartDelay);
        }

        [Fact]
        public void SkillZeroNeverSavesSkillOneSavesReachableBalls()
        {
            // Slow ball near the keeper: reachable.
            var r = Penalty(0.35f, 0.25f, 15f);
            var launch = Launched(r, Solve(r));
            var brain = new GoalkeeperBrain();
            var never = brain.Decide(launch, new BallParams(), new PhysicsEnvironment(), 0f, 0f, 0.2f, 7, Dt);
            var always = brain.Decide(launch, new BallParams(), new PhysicsEnvironment(), 0f, 1f, 0.2f, 7, Dt);
            Assert.True(always.Reachable);
            Assert.False(never.WillSave);
            Assert.True(always.WillSave);
        }

        [Fact]
        public void TopCornerAtPaceIsOutOfReach()
        {
            var r = Penalty(0.97f, 0.95f, 28f);
            var d = new GoalkeeperBrain().Decide(Launched(r, Solve(r)), new BallParams(), new PhysicsEnvironment(), 0f,
                                                 1f, 0.3f, 3, Dt);
            Assert.False(d.Reachable);
            Assert.False(d.WillSave);
            Assert.True(d.Difficulty > 1f);
        }

        [Fact]
        public void DecisionIsDeterministicForASeed()
        {
            var r = Penalty(0.3f, 0.3f, 18f);
            var launch = Launched(r, Solve(r));
            var brain = new GoalkeeperBrain();
            for (int seed = 0; seed < 20; seed++)
            {
                var a = brain.Decide(launch, new BallParams(), new PhysicsEnvironment(), 0f, 0.5f, 0.25f, seed, Dt);
                var b = brain.Decide(launch, new BallParams(), new PhysicsEnvironment(), 0f, 0.5f, 0.25f, seed, Dt);
                Assert.Equal(a.WillSave, b.WillSave);
                Assert.Equal(a.Action, b.Action);
                Assert.Equal(a.Intercept, b.Intercept);
            }
            // Mid skill on a reachable ball: some seeds save, some don't.
            var saves = Enumerable.Range(0, 200).Count(seed =>
                brain.Decide(launch, new BallParams(), new PhysicsEnvironment(), 0f, 0.5f, 0.25f, seed, Dt).WillSave);
            Assert.InRange(saves, 20, 180);
        }

        [Fact]
        public void ParryOnlyWhenTheBallComesWhereTheKeeperWent()
        {
            var r = Penalty(0.35f, 0.25f, 15f);
            var brain = new GoalkeeperBrain();
            var d = brain.Decide(Launched(r, Solve(r)), new BallParams(), new PhysicsEnvironment(), 0f, 1f, 0.2f, 7, Dt);
            Assert.True(d.WillSave);
            Vector3 c = d.Crossing.Point;
            Assert.True(brain.CanParry(d, c));
            Assert.True(brain.CanParry(d, c + new Vector3(0.3f, 0.2f, 0.1f)));
            Assert.False(brain.CanParry(d, c + new Vector3(1.2f, 0f, 0f)));    // deflected on the way
            Assert.False(brain.CanParry(d, c + new Vector3(0f, 0.8f, 0f)));

            var noSave = d;
            noSave.WillSave = false;
            Assert.False(brain.CanParry(noSave, c));
        }

        [Fact]
        public void ParryPushesTheBallBackOut()
        {
            var v = GoalkeeperBrain.ParryVelocity(new Vector3(-3f, 1f, -24f), new Vector3(-2f, 1f, 0.3f));
            Assert.True(v.Z > 0f);
            Assert.True(v.X < 0f);
            Assert.True(v.Length() < 24f);
        }

        // ---------- outcomes with the full simulator ----------

        static ShotOutcome Play(ShotRequest r, ShotSolution sol, FreeKickWall wall = null, Action<ShotOutcomeTracker> afterKick = null)
        {
            var ball = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            var frame = GoalFrame.Create();
            frame.AddTo(ball);
            if (wall != null) wall.Attach(ball);
            var tracker = new ShotOutcomeTracker();
            tracker.Begin(frame.Shapes, wall?.Shapes, ball.Params.Radius);
            ball.Bounced += (p, n, s) => tracker.OnBounce(p, n);
            ball.Place(r.Start);
            ball.Kick(sol.Velocity, sol.AngularVelocity);
            afterKick?.Invoke(tracker);
            for (int i = 0; i < 1200; i++)
            {
                Vector3 prev = ball.State.Position;
                ball.Step(Dt, i * Dt);
                var o = tracker.Update(prev, ball.State.Position, ball.State.Velocity, ball.OnGround);
                if (o != ShotOutcome.None) return o;
            }
            return tracker.Finish();
        }

        static ShotOutcome PlayAt(Vector3 start, Vector3 target, float speed = 25f, FreeKickWall wall = null)
        {
            var r = new ShotRequest { Start = start, Target = target, Speed = speed, PlaneNormal = -Vector3.UnitZ };
            return Play(r, Solve(r), wall);
        }

        static readonly Vector3 Spot = new Vector3(0f, 0.11f, 11f);

        [Fact]
        public void ShotIntoTheCornerIsAGoal()
        {
            var r = Penalty(0.85f, 0.3f);
            Assert.Equal(ShotOutcome.Goal, Play(r, Solve(r)));
        }

        [Fact]
        public void ShotBesideThePostIsWide() =>
            Assert.Equal(ShotOutcome.Wide, PlayAt(Spot, new Vector3(5.5f, 0.8f, 0f)));

        [Fact]
        public void ShotAboveTheBarIsOver() =>
            Assert.Equal(ShotOutcome.Over, PlayAt(Spot, new Vector3(1f, 3.6f, 0f)));

        [Fact]
        public void ShotOffThePostAndOutIsPost()
        {
            // Aim at the outer half of the right post: the ball glances off and goes wide.
            float postX = PitchGeometry.GoalWidth / 2f + PitchGeometry.PostDiameter / 2f;
            Assert.Equal(ShotOutcome.Post, PlayAt(Spot, new Vector3(postX + 0.08f, 1.2f, 0f)));
        }

        [Fact]
        public void LowShotIntoTheWallIsBlocked()
        {
            var kick = new Vector3(0f, 0f, 22f);
            var wall = new FreeKickWall();
            wall.Layout(kick, 4);
            var outcome = PlayAt(kick + new Vector3(0f, 0.11f, 0f), new Vector3(0f, 0.5f, 0f), 25f, wall);
            Assert.Equal(ShotOutcome.Blocked, outcome);
        }

        [Fact]
        public void SaveReportedByTheKeeperWins()
        {
            var r = Penalty(0.5f, 0.3f);
            Assert.Equal(ShotOutcome.Saved, Play(r, Solve(r), null, t => t.NotifySave()));
        }

        [Fact]
        public void BallThatStopsShortIsWide()
        {
            var t = new ShotOutcomeTracker();
            t.Begin(GoalFrame.Create().Shapes, null, 0.11f);
            var o = t.Update(new Vector3(0f, 0.11f, 5f), new Vector3(0f, 0.11f, 5f), Vector3.Zero, true);
            Assert.Equal(ShotOutcome.Wide, o);
        }
    }
}
