using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>How one shot of a level attempt is shown in the HUD's per-shot ticks.</summary>
    public enum HudShotMark
    {
        /// <summary>Not played yet.</summary>
        Pending,
        /// <summary>A goal that counts for the target.</summary>
        Goal,
        /// <summary>A goal outside the target zone: it scores, but does not count for the target.</summary>
        GoalOutsideZone,
        /// <summary>Saved, post, wide, over or blocked.</summary>
        Miss,
    }

    /// <summary>
    /// G3a: the words and numbers the game HUD shows, generated from level data and shot results. Pure functions (no
    /// engine, no state) so they are tested headless. Text is plain ASCII on purpose: the default runtime font may not
    /// have arrows, hearts or a typographic minus.
    /// <para>Screen sides ("left", "right") are as seen by the shooter: a camera behind the ball looking at the goal
    /// (<see cref="ShotContext.BehindBall"/>). For a penalty that camera looks along −Z, so the +X post is on the
    /// <b>left</b>. From a corner the two posts line up along the view, so zones are named "near post" / "far post".</para>
    /// </summary>
    public static class GameHudText
    {
        /// <summary>Beyond this angle between the shooting direction and the goal axis (+Z), sides are named near/far post.</summary>
        public const float NearFarPostAngleDegrees = 60f;

        /// <summary>Wind below this speed (m/s) is shown as calm.</summary>
        public const float CalmWindSpeed = 0.25f;

        /// <summary>Big banner word for a shot outcome.</summary>
        public static string OutcomeBanner(ShotOutcome outcome)
        {
            switch (outcome)
            {
                case ShotOutcome.Goal: return "GOAL";
                case ShotOutcome.Saved: return "SAVED";
                case ShotOutcome.Post: return "POST";
                case ShotOutcome.Wide: return "WIDE";
                case ShotOutcome.Over: return "OVER";
                case ShotOutcome.Blocked: return "BLOCKED";
                default: return "MISS";
            }
        }

        /// <summary>"Level 3 / 14".</summary>
        public static string LevelHeader(int levelNumber, int levelCount) => $"Level {levelNumber} / {levelCount}";

        /// <summary>"Shot 2 / 3".</summary>
        public static string ShotCounter(int shotNumber, int shotsAllowed) => $"Shot {shotNumber} / {shotsAllowed}";

        /// <summary>"Target 1/2".</summary>
        public static string TargetProgress(int targetGoals, int goalsNeeded) => $"Target {targetGoals}/{goalsNeeded}";

        /// <summary>"1 goal", "2 goals", "0 goals".</summary>
        public static string Count(int n, string singular, string plural = null) =>
            $"{n} {(n == 1 ? singular : plural ?? singular + "s")}";

        /// <summary>
        /// 1-based shot number to show for the current phase: the shot being played in Aim / RunUp / Flight, the shot
        /// just played afterwards. Clamped to 1..<paramref name="shotsAllowed"/>.
        /// </summary>
        public static int DisplayShotNumber(GamePhase phase, int shotsTaken, int shotsAllowed)
        {
            int n = phase == GamePhase.Aim || phase == GamePhase.RunUp || phase == GamePhase.Flight ? shotsTaken + 1 : shotsTaken;
            return System.Math.Max(1, System.Math.Min(n, System.Math.Max(1, shotsAllowed)));
        }

        /// <summary>Tick for one reported shot of <paramref name="level"/>.</summary>
        public static HudShotMark MarkFor(LevelDefinition level, ShotResult result)
        {
            if (!result.IsGoal) return HudShotMark.Miss;
            return GameSession.CountsForTarget(level, result) ? HudShotMark.Goal : HudShotMark.GoalOutsideZone;
        }

        /// <summary>"penalty", "free kick", "corner".</summary>
        public static string SetPieceName(SetPieceType type)
        {
            switch (type)
            {
                case SetPieceType.FreeKick: return "free kick";
                case SetPieceType.Corner: return "corner";
                default: return "penalty";
            }
        }

        /// <summary>
        /// The level target as a sentence: "Score the penalty", "Score 2 of 3", "Score all 3",
        /// "Score 1 of 3 in the top-left corner".
        /// </summary>
        public static string TargetText(LevelDefinition level)
        {
            if (level == null) return "";
            int shots = System.Math.Max(1, level.ShotsAllowed);
            int goals = level.Target != null ? level.Target.GoalsNeeded : 1;
            string text;
            if (shots == 1) text = $"Score the {SetPieceName(level.Type)}";
            else if (goals >= shots) text = $"Score all {shots}";
            else text = $"Score {goals} of {shots}";

            GoalZone zone = level.Target?.Zone;
            if (zone != null && !IsWholeGoal(zone)) text += " in " + ZonePhrase(zone, level.BallPosition);
            return text;
        }

        /// <summary>True when the zone covers (almost) the whole goal mouth, i.e. it adds nothing to the target.</summary>
        public static bool IsWholeGoal(GoalZone zone) =>
            zone == null || (zone.UMin <= 0.02f && zone.UMax >= 0.98f && zone.VMin <= 0.02f && zone.VMax >= 0.98f);

        /// <summary>
        /// Where in the goal a zone is, seen by the shooter at <paramref name="ballPosition"/>: "the top-left corner",
        /// "the bottom-right corner", "the left half of the goal", "the top half of the goal",
        /// "the top corner at the near post", "the near-post half of the goal", …
        /// </summary>
        public static string ZonePhrase(GoalZone zone, Vector3 ballPosition)
        {
            if (zone == null || IsWholeGoal(zone)) return "the goal";

            const float eps = 0.02f;
            int side = 0;                                  // +1 = +X half, −1 = −X half, 0 = across the middle
            if (zone.UMin >= 0.5f - eps) side = 1;
            else if (zone.UMax <= 0.5f + eps) side = -1;
            bool narrow = zone.UMax - zone.UMin <= 0.4f + eps;

            string vertical = null;
            if (zone.VMin >= 0.45f) vertical = "top";
            else if (zone.VMax <= 0.55f) vertical = "bottom";
            bool upper = vertical == null && zone.VMin >= 0.3f - eps;   // a raised band, e.g. "above knee height"

            if (side == 0)
            {
                if (vertical != null) return $"the {vertical} half of the goal";
                if (upper) return "the upper part of the goal";
                return "the middle of the goal";
            }

            bool nearFar = UsesNearFarPost(ballPosition);
            string horizontal = SideWord(side, ballPosition);   // "left" / "right" / "near-post" / "far-post"

            if (upper)
                return $"the upper {horizontal} part of the goal";

            if (vertical != null && narrow)
                return nearFar ? $"the {vertical} corner at the {horizontal.Replace("-post", " post")}"
                               : $"the {vertical}-{horizontal} corner";
            if (vertical != null)
                return $"the {vertical} {horizontal} quarter of the goal";
            if (narrow)
                return $"the {horizontal} side of the goal";
            return $"the {horizontal} half of the goal";
        }

        /// <summary>True when the shooter stands so far to the side (corners) that left/right would be ambiguous.</summary>
        public static bool UsesNearFarPost(Vector3 ballPosition)
        {
            float angle = (float)(System.Math.Atan2(System.Math.Abs(ballPosition.X), System.Math.Max(1e-3f, ballPosition.Z)) * 180.0 / System.Math.PI);
            return angle > NearFarPostAngleDegrees;
        }

        /// <summary>Word for the goal half on the <paramref name="side"/> (+1 = +X, −1 = −X) seen from the ball.</summary>
        public static string SideWord(int side, Vector3 ballPosition)
        {
            if (UsesNearFarPost(ballPosition))
                return System.Math.Sign(ballPosition.X) == System.Math.Sign(side) ? "near-post" : "far-post";
            Vector3 right = ShotContext.BehindBall(ballPosition).ScreenRight;
            float screenX = side * right.X;                // where +X / −X lands on screen
            return screenX >= 0f ? "right" : "left";
        }

        /// <summary>
        /// Wind arrow angle on screen, degrees clockwise from "up" (= toward the goal) for a camera behind the ball
        /// looking at the goal. 0 = blowing toward the goal, 90 = to the right, ±180 = into the shooter's face.
        /// <paramref name="windDirectionDegrees"/>: 0° = +Z, 90° = +X, the direction the wind blows toward.
        /// </summary>
        public static float WindScreenAngleDegrees(float windDirectionDegrees, Vector3 ballPosition)
        {
            double rad = windDirectionDegrees * System.Math.PI / 180.0;
            var wind = new Vector3((float)System.Math.Sin(rad), 0f, (float)System.Math.Cos(rad));
            ShotContext ctx = ShotContext.BehindBall(ballPosition);
            float x = Vector3.Dot(wind, ctx.ScreenRight);
            float y = Vector3.Dot(wind, ctx.AimForward);
            return (float)(System.Math.Atan2(x, y) * 180.0 / System.Math.PI);
        }

        /// <inheritdoc cref="WindScreenAngleDegrees(float, Vector3)"/>
        public static float WindScreenAngleDegrees(LevelDefinition level) =>
            level == null ? 0f : WindScreenAngleDegrees(level.WindDirectionDegrees, level.BallPosition);

        /// <summary>"toward the goal", "into your face", "left to right", "right to left" for a screen angle.</summary>
        public static string WindWords(float screenAngleDegrees)
        {
            float a = NormalizeDegrees(screenAngleDegrees);
            float abs = System.Math.Abs(a);
            if (abs <= 30f) return "toward the goal";
            if (abs >= 150f) return "into your face";
            return a > 0f ? "left to right" : "right to left";
        }

        /// <summary>"Calm" or "3.5 m/s".</summary>
        public static string WindSpeedText(float speed) =>
            !(speed >= CalmWindSpeed) ? "Calm" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} m/s", speed);

        /// <summary>"Wind 3.5 m/s, left to right" or "No wind".</summary>
        public static string WindSummary(LevelDefinition level)
        {
            if (level == null || !(level.WindSpeed >= CalmWindSpeed)) return "No wind";
            return $"Wind {WindSpeedText(level.WindSpeed)}, {WindWords(WindScreenAngleDegrees(level))}";
        }

        /// <summary>"No wall" or "Wall of 4".</summary>
        public static string WallText(int wallPlayers) => wallPlayers <= 0 ? "No wall" : $"Wall of {wallPlayers}";

        /// <summary>Angle in (−180, 180].</summary>
        public static float NormalizeDegrees(float degrees)
        {
            if (!float.IsFinite(degrees)) return 0f;
            float a = (float)System.Math.IEEERemainder(degrees, 360.0);
            if (a <= -180f) a += 360f;
            return a;
        }
    }
}
