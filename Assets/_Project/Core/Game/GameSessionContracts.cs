using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>Fixed rules of a run (decided in docs/GAME_PLAN.md § 0).</summary>
    public static class GameRules
    {
        /// <summary>Lives at the start of a run. Failing a level target costs one; 0 = game over.</summary>
        public const int StartingLives = 3;
    }

    /// <summary>What happened to one shot, reported by the runtime director to <see cref="IGameSession.ReportShot"/>.</summary>
    public struct ShotResult
    {
        public ShotOutcome Outcome;

        /// <summary>Where the ball crossed the goal line, normalized like <see cref="PitchGeometry.GoalMouthPoint"/>
        /// (u 0..1 from −X post to +X post, v 0..1 from ground to crossbar). Only meaningful for a goal.</summary>
        public Vector2 GoalMouthUv;

        public bool IsGoal => Outcome == ShotOutcome.Goal;

        public static ShotResult Goal(Vector2 goalMouthUv) => new ShotResult { Outcome = ShotOutcome.Goal, GoalMouthUv = goalMouthUv };

        public static ShotResult Miss(ShotOutcome outcome) => new ShotResult { Outcome = outcome };
    }

    /// <summary>
    /// The rules of a run: levels, lives, goals. Pure logic, implemented by G2b (<c>GameSession</c>), driven by the
    /// runtime <c>IGameDirector</c> (G2c) and read by the HUD (G3a) and cameras (G2d).
    /// <para>Score = <see cref="Goals"/>: every goal counts, whether or not it meets the level target.</para>
    /// <para>Flow: <see cref="StartRun"/> → LevelIntro → <see cref="BeginShots"/> → Aim → (director:
    /// <see cref="SetShotPhase"/> RunUp, Flight) → <see cref="ReportShot"/> → Result → <see cref="Continue"/> →
    /// next shot (Aim), or LevelComplete / LevelFailed → <see cref="Continue"/> → next LevelIntro, or GameOver.</para>
    /// </summary>
    public interface IGameSession
    {
        IReadOnlyList<LevelDefinition> Levels { get; }
        GamePhase Phase { get; }

        int Lives { get; }
        /// <summary>Total goals in this run (the score).</summary>
        int Goals { get; }

        int LevelIndex { get; }
        LevelDefinition CurrentLevel { get; }
        /// <summary>0-based index of the current shot in the level attempt.</summary>
        int ShotIndex { get; }
        int ShotsLeft { get; }
        /// <summary>Goals in this level attempt that count for its target (inside the zone, if it has one).</summary>
        int TargetGoals { get; }

        /// <summary>New run: <see cref="GameRules.StartingLives"/> lives, 0 goals, level 0, phase LevelIntro.</summary>
        void StartRun();

        /// <summary>LevelIntro → Aim (first shot of the attempt).</summary>
        void BeginShots();

        /// <summary>The director reports RunUp / Flight while a shot is played. Other phases are ignored.</summary>
        void SetShotPhase(GamePhase phase);

        /// <summary>Flight (or RunUp) → Result. Counts the goal, the target progress and the shots left.</summary>
        void ReportShot(ShotResult result);

        /// <summary>Leaves Result / LevelComplete / LevelFailed to the next phase (see the class remarks).</summary>
        void Continue();

        /// <summary>Back to Menu, run discarded (nothing is saved).</summary>
        void ReturnToMenu();

        event Action<GamePhase, GamePhase> PhaseChanged;
        event Action<ShotResult> ShotResolved;
        /// <summary>Level index completed.</summary>
        event Action<int> LevelCompleted;
        /// <summary>Level index failed, lives left.</summary>
        event Action<int, int> LevelFailed;
        /// <summary>Total goals of the run.</summary>
        event Action<int> GameOver;
    }
}
