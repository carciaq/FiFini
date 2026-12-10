using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Fifini.Core.Game
{
    /// <summary>
    /// The rules of a run (G2b): levels, lives, goals. Pure, deterministic logic; no clock, no randomness.
    /// <para><b>Score</b> = <see cref="Goals"/>: every goal counts, inside or outside the target zone, in completed
    /// and in failed level attempts. Nothing is saved.</para>
    /// <para><b>Target</b>: <see cref="LevelTarget.GoalsNeeded"/> goals within <see cref="LevelDefinition.ShotsAllowed"/>
    /// shots; with a <see cref="LevelTarget.Zone"/> only goals whose <see cref="ShotResult.GoalMouthUv"/> lies inside
    /// it count (see <see cref="CountsForTarget"/>). <b>Every shot of the level is played</b>, so a strong player
    /// keeps scoring after the target is reached and a weak attempt still scores after it is lost: the attempt is
    /// decided after its last shot — <b>complete</b> if the target was reached, <b>failed</b> otherwise.
    /// <see cref="IsTargetReached"/> / <see cref="IsTargetLost"/> tell the HUD early how the attempt will end.</para>
    /// <para><b>State machine</b> (<see cref="GamePhase"/>):
    /// <code>
    /// Menu --StartRun--> LevelIntro --BeginShots--> Aim --SetShotPhase--> RunUp --> Flight --ReportShot--> Result
    /// Result --Continue--> Aim (shots left) | LevelComplete (last shot, target reached) | LevelFailed (last shot, not reached)
    /// LevelComplete --Continue--> LevelIntro (next level) | GameOver (last level done: RunCompleted = true)
    /// LevelFailed   --Continue--> LevelIntro (same level, attempt reset) | GameOver (0 lives)
    /// GameOver      --Continue--> Menu;  StartRun from any phase starts a fresh run (level 1, 3 lives, 0 goals)
    /// any phase     --ReturnToMenu--> Menu (run discarded)
    /// </code>
    /// The life is taken when the session enters <see cref="GamePhase.LevelFailed"/> (the <see cref="LevelFailed"/>
    /// event carries the lives left, possibly 0). Calls that do not fit the current phase are ignored.</para>
    /// </summary>
    public sealed class GameSession : IGameSession
    {
        readonly ReadOnlyCollection<LevelDefinition> levels;

        int shotsTaken;
        int levelGoals;

        /// <summary>A session over <see cref="LevelCatalog.CreateAll"/>.</summary>
        public GameSession() : this(LevelCatalog.CreateAll()) { }

        /// <summary>A session over the given levels (at least one; every level must pass
        /// <see cref="LevelDefinition.Validate"/>). The list is copied; the level objects are not.</summary>
        public GameSession(IReadOnlyList<LevelDefinition> levels)
        {
            if (levels == null) throw new ArgumentNullException(nameof(levels));
            if (levels.Count == 0) throw new ArgumentException("A run needs at least one level", nameof(levels));
            var copy = new LevelDefinition[levels.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                LevelDefinition level = levels[i];
                if (level == null) throw new ArgumentException($"Level {i} is null", nameof(levels));
                List<string> errors = level.Validate();
                if (errors.Count > 0)
                    throw new ArgumentException($"Level {i} ('{level.Id}') is invalid: {string.Join("; ", errors)}", nameof(levels));
                copy[i] = level;
            }
            this.levels = Array.AsReadOnly(copy);
            ResetRunState();
        }

        public IReadOnlyList<LevelDefinition> Levels => levels;
        public GamePhase Phase { get; private set; } = GamePhase.Menu;

        public int Lives { get; private set; }
        public int Goals { get; private set; }

        public int LevelIndex { get; private set; }
        public LevelDefinition CurrentLevel => levels[LevelIndex];
        /// <summary>1-based level number, for display.</summary>
        public int LevelNumber => LevelIndex + 1;
        public int ShotIndex { get; private set; }
        /// <summary>Shots already played (reported) in this level attempt.</summary>
        public int ShotsTaken => shotsTaken;
        public int ShotsLeft => System.Math.Max(0, CurrentLevel.ShotsAllowed - shotsTaken);
        public int TargetGoals { get; private set; }
        /// <summary>All goals in this level attempt, inside or outside the target zone.</summary>
        public int LevelGoals => levelGoals;
        /// <summary>Target goals still missing in this attempt.</summary>
        public int GoalsStillNeeded => System.Math.Max(0, CurrentLevel.Target.GoalsNeeded - TargetGoals);
        /// <summary>Attempt number of the current level in this run, 1 = first try.</summary>
        public int Attempt { get; private set; }

        /// <summary>The current attempt has reached its target (it completes after its last shot).</summary>
        public bool IsTargetReached => TargetGoals >= CurrentLevel.Target.GoalsNeeded;
        /// <summary>The current attempt can no longer reach its target (it fails after its last shot; the remaining
        /// shots are still played and their goals still count for the score).</summary>
        public bool IsTargetLost => !IsTargetReached && GoalsStillNeeded > ShotsLeft;

        /// <summary>True once the last level has been completed: the run ended in <see cref="GamePhase.GameOver"/> with lives left.</summary>
        public bool RunCompleted { get; private set; }
        /// <summary>Last shot reported in this attempt (default before the first one).</summary>
        public ShotResult LastShot { get; private set; }

        public event Action<GamePhase, GamePhase> PhaseChanged;
        public event Action<ShotResult> ShotResolved;
        public event Action<int> LevelCompleted;
        public event Action<int, int> LevelFailed;
        public event Action<int> GameOver;

        /// <summary>True if <paramref name="result"/> counts toward the target of <paramref name="level"/>:
        /// a goal, inside the target zone when the level has one.</summary>
        public static bool CountsForTarget(LevelDefinition level, ShotResult result)
        {
            if (!result.IsGoal) return false;
            GoalZone zone = level?.Target?.Zone;
            return zone == null || zone.Contains(result.GoalMouthUv);
        }

        public void StartRun()
        {
            ResetRunState();
            SetPhase(GamePhase.LevelIntro);
        }

        public void BeginShots()
        {
            if (Phase != GamePhase.LevelIntro) return;
            ShotIndex = shotsTaken;
            SetPhase(GamePhase.Aim);
        }

        public void SetShotPhase(GamePhase phase)
        {
            if (phase == GamePhase.RunUp && Phase == GamePhase.Aim)
                SetPhase(GamePhase.RunUp);
            else if (phase == GamePhase.Flight && (Phase == GamePhase.Aim || Phase == GamePhase.RunUp))
                SetPhase(GamePhase.Flight);
        }

        public void ReportShot(ShotResult result)
        {
            if (Phase != GamePhase.Aim && Phase != GamePhase.RunUp && Phase != GamePhase.Flight) return;
            if (shotsTaken >= CurrentLevel.ShotsAllowed) return;

            shotsTaken++;
            LastShot = result;
            if (result.IsGoal)
            {
                Goals++;
                levelGoals++;
                if (CountsForTarget(CurrentLevel, result)) TargetGoals++;
            }
            SetPhase(GamePhase.Result);
            ShotResolved?.Invoke(result);
        }

        public void Continue()
        {
            switch (Phase)
            {
                case GamePhase.Result:
                    if (ShotsLeft > 0)
                    {
                        ShotIndex = shotsTaken;
                        SetPhase(GamePhase.Aim);
                    }
                    else if (IsTargetReached)
                    {
                        SetPhase(GamePhase.LevelComplete);
                        LevelCompleted?.Invoke(LevelIndex);
                    }
                    else
                    {
                        Lives = System.Math.Max(0, Lives - 1);
                        SetPhase(GamePhase.LevelFailed);
                        LevelFailed?.Invoke(LevelIndex, Lives);
                    }
                    break;

                case GamePhase.LevelComplete:
                    if (LevelIndex + 1 < levels.Count)
                    {
                        LevelIndex++;
                        Attempt = 1;
                        ResetAttempt();
                        SetPhase(GamePhase.LevelIntro);
                    }
                    else
                    {
                        RunCompleted = true;
                        EnterGameOver();
                    }
                    break;

                case GamePhase.LevelFailed:
                    if (Lives > 0)
                    {
                        Attempt++;
                        ResetAttempt();
                        SetPhase(GamePhase.LevelIntro);
                    }
                    else EnterGameOver();
                    break;

                case GamePhase.GameOver:
                    SetPhase(GamePhase.Menu);
                    break;
            }
        }

        public void ReturnToMenu()
        {
            ResetRunState();
            SetPhase(GamePhase.Menu);
        }

        void EnterGameOver()
        {
            SetPhase(GamePhase.GameOver);
            GameOver?.Invoke(Goals);
        }

        void ResetRunState()
        {
            Lives = GameRules.StartingLives;
            Goals = 0;
            LevelIndex = 0;
            Attempt = 1;
            RunCompleted = false;
            ResetAttempt();
        }

        void ResetAttempt()
        {
            shotsTaken = 0;
            levelGoals = 0;
            ShotIndex = 0;
            TargetGoals = 0;
            LastShot = default;
        }

        void SetPhase(GamePhase next)
        {
            GamePhase previous = Phase;
            Phase = next;
            if (previous != next) PhaseChanged?.Invoke(previous, next);
        }
    }
}
