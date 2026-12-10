using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>G2b: <see cref="GameSession"/> run rules and state machine.</summary>
    public class GameRulesSessionTests
    {
        static readonly Vector2 Centre = new Vector2(0.5f, 0.5f);
        static readonly Vector2 TopRight = new Vector2(0.9f, 0.9f);

        static LevelDefinition Level(string id, int shots, int goals, GoalZone zone = null) => new LevelDefinition
        {
            Id = id, ShotsAllowed = shots, Target = new LevelTarget { GoalsNeeded = goals, Zone = zone },
        };

        /// <summary>Plays one shot from Aim: RunUp → Flight → ReportShot → Result.</summary>
        static void Shoot(GameSession s, ShotResult r)
        {
            Assert.Equal(GamePhase.Aim, s.Phase);
            s.SetShotPhase(GamePhase.RunUp);
            s.SetShotPhase(GamePhase.Flight);
            s.ReportShot(r);
            Assert.Equal(GamePhase.Result, s.Phase);
        }

        static ShotResult Goal() => ShotResult.Goal(Centre);
        static ShotResult Saved() => ShotResult.Miss(ShotOutcome.Saved);

        static GameSession Started(params LevelDefinition[] levels)
        {
            var s = new GameSession(levels);
            s.StartRun();
            s.BeginShots();
            return s;
        }

        [Fact]
        public void NewSessionIsInMenuWithFreshRunValues()
        {
            var s = new GameSession();
            Assert.Equal(GamePhase.Menu, s.Phase);
            Assert.Equal(GameRules.StartingLives, s.Lives);
            Assert.Equal(0, s.Goals);
            Assert.Equal(0, s.LevelIndex);
            Assert.Equal(LevelCatalog.Count, s.Levels.Count);
        }

        [Fact]
        public void InvalidLevelListsAreRejected()
        {
            Assert.Throws<System.ArgumentNullException>(() => new GameSession(null));
            Assert.Throws<System.ArgumentException>(() => new GameSession(new LevelDefinition[0]));
            Assert.Throws<System.ArgumentException>(() => new GameSession(new[] { Level("", 1, 1) }));
            Assert.Throws<System.ArgumentException>(() => new GameSession(new[] { Level("a", 1, 2) }));
        }

        [Fact]
        public void PhaseTransitionsOfAShotAndALevel()
        {
            var s = new GameSession(new[] { Level("a", 2, 1), Level("b", 1, 1) });
            var log = new List<(GamePhase, GamePhase)>();
            s.PhaseChanged += (a, b) => log.Add((a, b));

            s.StartRun();
            s.BeginShots();
            s.SetShotPhase(GamePhase.RunUp);
            s.SetShotPhase(GamePhase.Flight);
            s.ReportShot(Saved());
            s.Continue();                 // target still reachable → next shot
            s.SetShotPhase(GamePhase.RunUp);
            s.SetShotPhase(GamePhase.Flight);
            s.ReportShot(Goal());
            s.Continue();                 // → LevelComplete
            s.Continue();                 // → LevelIntro of level 2

            Assert.Equal(new[]
            {
                (GamePhase.Menu, GamePhase.LevelIntro), (GamePhase.LevelIntro, GamePhase.Aim),
                (GamePhase.Aim, GamePhase.RunUp), (GamePhase.RunUp, GamePhase.Flight), (GamePhase.Flight, GamePhase.Result),
                (GamePhase.Result, GamePhase.Aim),
                (GamePhase.Aim, GamePhase.RunUp), (GamePhase.RunUp, GamePhase.Flight), (GamePhase.Flight, GamePhase.Result),
                (GamePhase.Result, GamePhase.LevelComplete), (GamePhase.LevelComplete, GamePhase.LevelIntro),
            }, log);
            Assert.Equal(1, s.LevelIndex);
        }

        [Fact]
        public void CallsOutOfPhaseAreIgnored()
        {
            var s = new GameSession(new[] { Level("a", 2, 1) });
            int changes = 0, shots = 0;
            s.PhaseChanged += (a, b) => changes++;
            s.ShotResolved += r => shots++;

            s.BeginShots();                        // Menu: ignored
            s.ReportShot(Goal());                  // Menu: ignored
            s.Continue();                          // Menu: ignored
            Assert.Equal(GamePhase.Menu, s.Phase);
            Assert.Equal(0, s.Goals);

            s.StartRun();
            s.SetShotPhase(GamePhase.Flight);      // LevelIntro: ignored
            s.ReportShot(Goal());                  // LevelIntro: ignored
            s.Continue();                          // LevelIntro: ignored
            Assert.Equal(GamePhase.LevelIntro, s.Phase);

            s.BeginShots();
            s.SetShotPhase(GamePhase.GameOver);    // not a shot phase: ignored
            s.SetShotPhase(GamePhase.Result);      // ignored
            Assert.Equal(GamePhase.Aim, s.Phase);
            s.ReportShot(Saved());
            s.ReportShot(Goal());                  // Result: ignored (no double report)
            s.SetShotPhase(GamePhase.RunUp);       // Result: ignored
            Assert.Equal(GamePhase.Result, s.Phase);
            Assert.Equal(0, s.Goals);
            Assert.Equal(1, s.ShotsTaken);
            Assert.Equal(1, shots);
            Assert.Equal(3, changes);              // LevelIntro, Aim, Result (reported straight from Aim)
        }

        [Fact]
        public void ShotCanBeReportedStraightFromAim()
        {
            var s = Started(Level("a", 1, 1));
            s.ReportShot(Goal());
            Assert.Equal(GamePhase.Result, s.Phase);
            Assert.Equal(1, s.Goals);
        }

        [Fact]
        public void ShotIndexAndShotsLeftFollowTheAttempt()
        {
            var s = Started(Level("a", 3, 2));
            Assert.Equal(0, s.ShotIndex);
            Assert.Equal(3, s.ShotsLeft);
            Shoot(s, Goal());
            Assert.Equal(0, s.ShotIndex);          // Result still refers to the shot just played
            Assert.Equal(2, s.ShotsLeft);
            s.Continue();
            Assert.Equal(1, s.ShotIndex);
            Shoot(s, Saved());
            Assert.Equal(1, s.ShotsLeft);
            Assert.False(s.IsTargetLost);
            s.Continue();
            Assert.Equal(2, s.ShotIndex);
            Assert.Equal(GamePhase.Aim, s.Phase);
        }

        [Fact]
        public void ReachedTargetStillPlaysEveryShotAndExtraGoalsScore()
        {
            var s = Started(Level("a", 3, 1), Level("b", 1, 1));
            int completed = -1;
            s.LevelCompleted += i => completed = i;
            Shoot(s, Goal());
            Assert.True(s.IsTargetReached);
            Assert.Equal(2, s.ShotsLeft);
            s.Continue();
            Assert.Equal(GamePhase.Aim, s.Phase);  // remaining shots are played
            Assert.Equal(-1, completed);
            Shoot(s, Goal()); s.Continue();
            Shoot(s, Saved());
            Assert.Equal(2, s.Goals);              // the extra goal counts for the score
            s.Continue();
            Assert.Equal(GamePhase.LevelComplete, s.Phase);
            Assert.Equal(0, completed);
            Assert.Equal(GameRules.StartingLives, s.Lives);
        }

        [Fact]
        public void FailedTargetCostsALifeAndRestartsTheLevel()
        {
            var s = Started(Level("a", 1, 1), Level("b", 1, 1));
            int failedLevel = -1, livesLeft = -1;
            s.LevelFailed += (i, l) => { failedLevel = i; livesLeft = l; };

            Shoot(s, Saved());
            Assert.True(s.IsTargetLost);
            Assert.Equal(GameRules.StartingLives, s.Lives);  // life is taken when the failure is shown
            s.Continue();
            Assert.Equal(GamePhase.LevelFailed, s.Phase);
            Assert.Equal(GameRules.StartingLives - 1, s.Lives);
            Assert.Equal(0, failedLevel);
            Assert.Equal(GameRules.StartingLives - 1, livesLeft);

            s.Continue();
            Assert.Equal(GamePhase.LevelIntro, s.Phase);
            Assert.Equal(0, s.LevelIndex);
            Assert.Equal(2, s.Attempt);
            Assert.Equal(0, s.ShotIndex);
            Assert.Equal(1, s.ShotsLeft);
            Assert.Equal(0, s.TargetGoals);
            Assert.Equal(0, s.LevelGoals);
        }

        [Fact]
        public void LostTargetStillPlaysEveryShotAndThenFails()
        {
            // 2 of 3: after two misses the target is lost, but the 3rd shot is still played and its goal scores.
            var s = Started(Level("a", 3, 2));
            Shoot(s, Saved());
            Assert.False(s.IsTargetLost);
            s.Continue();
            Shoot(s, ShotResult.Miss(ShotOutcome.Wide));
            Assert.True(s.IsTargetLost);
            Assert.Equal(1, s.ShotsLeft);
            s.Continue();
            Assert.Equal(GamePhase.Aim, s.Phase);
            Assert.Equal(GameRules.StartingLives, s.Lives);
            Shoot(s, Goal());
            Assert.Equal(1, s.Goals);
            s.Continue();
            Assert.Equal(GamePhase.LevelFailed, s.Phase);
            Assert.Equal(GameRules.StartingLives - 1, s.Lives);
        }

        [Fact]
        public void RestartedLevelKeepsTheRunScore()
        {
            // 2 of 3: goal, miss, miss → failed, but the goal stays in the score.
            var s = Started(Level("a", 3, 2));
            Shoot(s, Goal()); s.Continue();
            Shoot(s, Saved()); s.Continue();
            Shoot(s, Saved()); s.Continue();
            Assert.Equal(GamePhase.LevelFailed, s.Phase);
            Assert.Equal(1, s.Goals);
            s.Continue();
            Assert.Equal(1, s.Goals);
            Assert.Equal(0, s.TargetGoals);
            s.BeginShots();
            Shoot(s, Goal());
            Assert.Equal(2, s.Goals);
            Assert.Equal(1, s.TargetGoals);
        }

        [Fact]
        public void GameOverAtZeroLivesThenNewRunStartsFresh()
        {
            var s = Started(Level("a", 1, 1), Level("b", 1, 1));
            int gameOverGoals = -1, lastLivesLeft = -1;
            s.GameOver += g => gameOverGoals = g;
            s.LevelFailed += (i, l) => lastLivesLeft = l;

            // Pass level 1 (one goal), then fail level 2 three times.
            Shoot(s, Goal()); s.Continue(); s.Continue();
            Assert.Equal(1, s.LevelIndex);
            for (int life = GameRules.StartingLives; life > 0; life--)
            {
                s.BeginShots();
                Shoot(s, Saved());
                s.Continue();
                Assert.Equal(GamePhase.LevelFailed, s.Phase);
                Assert.Equal(life - 1, s.Lives);
                s.Continue();
            }
            Assert.Equal(0, lastLivesLeft);
            Assert.Equal(GamePhase.GameOver, s.Phase);
            Assert.Equal(1, gameOverGoals);
            Assert.False(s.RunCompleted);

            s.StartRun();
            Assert.Equal(GamePhase.LevelIntro, s.Phase);
            Assert.Equal(0, s.LevelIndex);
            Assert.Equal(GameRules.StartingLives, s.Lives);
            Assert.Equal(0, s.Goals);
            Assert.Equal(1, s.Attempt);
            Assert.Equal(0, s.ShotsTaken);
        }

        [Fact]
        public void ContinueFromGameOverGoesToMenu()
        {
            var s = Started(Level("a", 1, 1));
            Shoot(s, Goal()); s.Continue(); s.Continue();
            Assert.Equal(GamePhase.GameOver, s.Phase);
            s.Continue();
            Assert.Equal(GamePhase.Menu, s.Phase);
        }

        [Fact]
        public void CompletingTheLastLevelEndsTheRunInGameOverWithRunCompleted()
        {
            var s = Started(Level("a", 1, 1), Level("b", 2, 1));
            int gameOverGoals = -1;
            s.GameOver += g => gameOverGoals = g;
            Shoot(s, Goal()); s.Continue(); s.Continue();
            s.BeginShots();
            Shoot(s, Saved()); s.Continue();
            Shoot(s, Goal()); s.Continue();
            Assert.Equal(GamePhase.LevelComplete, s.Phase);
            s.Continue();
            Assert.Equal(GamePhase.GameOver, s.Phase);
            Assert.True(s.RunCompleted);
            Assert.Equal(2, gameOverGoals);
            Assert.Equal(GameRules.StartingLives, s.Lives);
        }

        [Fact]
        public void LevelProgressionWalksTheWholeCatalog()
        {
            var s = new GameSession();
            var completed = new List<int>();
            s.LevelCompleted += completed.Add;
            s.StartRun();
            for (int i = 0; i < s.Levels.Count; i++)
            {
                Assert.Equal(GamePhase.LevelIntro, s.Phase);
                Assert.Equal(i, s.LevelIndex);
                Assert.Same(s.Levels[i], s.CurrentLevel);
                s.BeginShots();
                GoalZone zone = s.CurrentLevel.Target.Zone;
                Vector2 uv = zone == null ? Centre : new Vector2((zone.UMin + zone.UMax) / 2f, (zone.VMin + zone.VMax) / 2f);
                for (int g = 0; g < s.CurrentLevel.ShotsAllowed; g++)
                {
                    if (g > 0) s.Continue();
                    Shoot(s, ShotResult.Goal(uv));
                }
                s.Continue();
                Assert.Equal(GamePhase.LevelComplete, s.Phase);
                s.Continue();
            }
            Assert.Equal(GamePhase.GameOver, s.Phase);
            Assert.True(s.RunCompleted);
            Assert.Equal(s.Levels.Count, completed.Count);
        }

        [Fact]
        public void EveryGoalCountsForTheScoreButOnlyZoneGoalsForTheTarget()
        {
            var zone = new GoalZone(0.75f, 1f, 0.6f, 1f);
            var s = Started(Level("a", 3, 2, zone));
            var resolved = new List<ShotResult>();
            s.ShotResolved += resolved.Add;

            Shoot(s, ShotResult.Goal(Centre));     // outside the zone
            Assert.Equal(1, s.Goals);
            Assert.Equal(1, s.LevelGoals);
            Assert.Equal(0, s.TargetGoals);
            Assert.False(s.IsTargetLost);          // 2 needed, 2 left
            s.Continue();

            Shoot(s, ShotResult.Goal(TopRight));   // inside
            Assert.Equal(2, s.Goals);
            Assert.Equal(1, s.TargetGoals);
            s.Continue();

            Shoot(s, ShotResult.Goal(new Vector2(0.1f, 0.9f)));   // top left: outside
            Assert.Equal(3, s.Goals);
            Assert.Equal(1, s.TargetGoals);
            Assert.True(s.IsTargetLost);
            s.Continue();
            Assert.Equal(GamePhase.LevelFailed, s.Phase);
            Assert.Equal(3, s.Goals);              // goals of a failed level stay in the score
            Assert.Equal(3, resolved.Count);
        }

        [Fact]
        public void ZoneGoalBecomesLostWhenOutsideGoalsUseUpTheShots()
        {
            var zone = new GoalZone(0f, 0.3f, 0.55f, 1f);
            var s = Started(Level("a", 1, 1, zone));
            Shoot(s, ShotResult.Goal(TopRight));
            Assert.Equal(1, s.Goals);
            Assert.True(s.IsTargetLost);
            s.Continue();
            Assert.Equal(GamePhase.LevelFailed, s.Phase);
        }

        [Fact]
        public void CountsForTargetHelper()
        {
            var open = Level("a", 1, 1);
            var zoned = Level("b", 1, 1, new GoalZone(0.75f, 1f, 0.6f, 1f));
            Assert.True(GameSession.CountsForTarget(open, ShotResult.Goal(Centre)));
            Assert.False(GameSession.CountsForTarget(open, ShotResult.Miss(ShotOutcome.Post)));
            Assert.True(GameSession.CountsForTarget(zoned, ShotResult.Goal(TopRight)));
            Assert.False(GameSession.CountsForTarget(zoned, ShotResult.Goal(Centre)));
            Assert.False(GameSession.CountsForTarget(zoned, ShotResult.Miss(ShotOutcome.Saved)));
        }

        [Fact]
        public void ReturnToMenuDiscardsTheRun()
        {
            var s = Started(Level("a", 3, 2), Level("b", 1, 1));
            Shoot(s, Goal());
            s.ReturnToMenu();
            Assert.Equal(GamePhase.Menu, s.Phase);
            Assert.Equal(0, s.Goals);
            Assert.Equal(GameRules.StartingLives, s.Lives);
            Assert.Equal(0, s.LevelIndex);
            Assert.Equal(0, s.ShotsTaken);
        }

        [Fact]
        public void SameInputsGiveTheSameRun()
        {
            ShotResult[] script =
            {
                Goal(), Saved(), Saved(), Goal(), ShotResult.Miss(ShotOutcome.Over), Goal(), Goal(), Saved(),
            };
            string Run()
            {
                var s = new GameSession();
                var log = new System.Text.StringBuilder();
                s.PhaseChanged += (a, b) => log.Append(b).Append(',');
                s.StartRun();
                foreach (ShotResult r in script)
                {
                    if (s.Phase == GamePhase.LevelIntro) s.BeginShots();
                    s.ReportShot(r);
                    while (s.Phase != GamePhase.Aim && s.Phase != GamePhase.LevelIntro && s.Phase != GamePhase.GameOver)
                        s.Continue();
                }
                return log + $"|{s.Goals}|{s.Lives}|{s.LevelIndex}";
            }
            Assert.Equal(Run(), Run());
        }
    }
}
