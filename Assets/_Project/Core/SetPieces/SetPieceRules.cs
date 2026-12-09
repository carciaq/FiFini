using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Math;

namespace Fifini.Core.SetPieces
{
    /// <summary>
    /// Where a set piece may be taken (IFAB Laws 13, 14, 17) on the modelled part of the pitch, and how a clicked
    /// point is brought into the legal zone. All positions are on the ground (Y = 0).
    /// <list type="bullet">
    /// <item>Corner: inside the quarter circle of radius <see cref="PitchGeometry.CornerArcRadius"/> at the chosen corner.</item>
    /// <item>Penalty: the penalty spot, nothing else.</item>
    /// <item>Free kick: anywhere on the modelled pitch. Inside the penalty area it is indirect
    /// (<see cref="IsIndirect"/>): a direct free kick to the attacking side there would be a penalty.</item>
    /// </list>
    /// Owned by workstream C2.
    /// </summary>
    public static class SetPieceRules
    {
        /// <summary>How far a penalty may be from the spot and still count as "on the spot", m.</summary>
        public const float PenaltyTolerance = 0.05f;

        /// <summary>Free kicks are kept this far inside the touch line and the goal line, m (the ball must be on the pitch).</summary>
        public const float FreeKickEdgeMargin = 0.11f;

        /// <summary>The corner on the requested side (ground level).</summary>
        public static Vector3 CornerSpot(CornerSide side) =>
            side == CornerSide.PositiveX ? PitchGeometry.CornerPositiveX : PitchGeometry.CornerNegativeX;

        /// <summary>The corner side nearest to a point (by its X sign).</summary>
        public static CornerSide NearestCorner(Vector3 p) => p.X >= 0f ? CornerSide.PositiveX : CornerSide.NegativeX;

        /// <summary>True if a free kick at <paramref name="p"/> is indirect (it lies inside the penalty area).</summary>
        public static bool IsIndirect(SetPieceType type, Vector3 p) =>
            type == SetPieceType.FreeKick && PitchGeometry.InsidePenaltyArea(p);

        /// <summary>True if a ball at <paramref name="p"/> (its ground projection) is a legal kick position.</summary>
        public static bool IsLegal(SetPieceType type, CornerSide side, Vector3 p)
        {
            var g = new Vector3(p.X, 0f, p.Z);
            switch (type)
            {
                case SetPieceType.Penalty:
                    return Vector3.Distance(g, PitchGeometry.PenaltySpot) <= PenaltyTolerance;
                case SetPieceType.Corner:
                {
                    Vector3 c = CornerSpot(side);
                    if (Vector3.Distance(g, c) > PitchGeometry.CornerArcRadius + 1e-4f) return false;
                    return g.Z >= -1e-4f && MathF.Abs(g.X) <= PitchGeometry.PitchWidth / 2f + 1e-4f;
                }
                default:
                    return PitchGeometry.OnPitch(g);
            }
        }

        /// <summary>
        /// Brings a clicked point into the legal zone: corner → nearest point of the corner quarter circle,
        /// penalty → the spot, free kick → nearest point of the modelled pitch (kept <see cref="FreeKickEdgeMargin"/>
        /// inside the lines). Result is on the ground.
        /// </summary>
        public static Vector3 Clamp(SetPieceType type, CornerSide side, Vector3 p)
        {
            var g = new Vector3(p.X, 0f, p.Z);
            switch (type)
            {
                case SetPieceType.Penalty:
                    return PitchGeometry.PenaltySpot;
                case SetPieceType.Corner:
                {
                    Vector3 c = CornerSpot(side);
                    float inward = side == CornerSide.PositiveX ? -1f : 1f;   // toward the centre of the pitch
                    // Local coordinates: a = distance in from the touch line, b = distance out from the goal line.
                    float a = MathF.Max(0f, (g.X - c.X) * inward);
                    float b = MathF.Max(0f, g.Z - c.Z);
                    var local = new Vector2(a, b);
                    float r = PitchGeometry.CornerArcRadius;
                    if (local.Length() > r) local = Vector2.Normalize(local) * r;
                    return new Vector3(c.X + local.X * inward, 0f, c.Z + local.Y);
                }
                default:
                {
                    float m = FreeKickEdgeMargin;
                    float halfW = PitchGeometry.PitchWidth / 2f - m;
                    return new Vector3(System.Math.Clamp(g.X, -halfW, halfW), 0f,
                                       System.Math.Clamp(g.Z, m, PitchGeometry.ModelledLength - m));
                }
            }
        }

        /// <summary>
        /// Closed outline of the legal zone, for highlighting: the corner quarter circle (with its two straight
        /// edges), a small circle around the penalty spot, or the modelled pitch rectangle for free kicks.
        /// </summary>
        public static List<Vector3> LegalZoneOutline(SetPieceType type, CornerSide side, int segments = 24)
        {
            segments = System.Math.Max(4, segments);
            var pts = new List<Vector3>(segments + 3);
            switch (type)
            {
                case SetPieceType.Penalty:
                {
                    float r = 0.3f;
                    for (int i = 0; i <= segments; i++)
                    {
                        float a = i * 2f * MathF.PI / segments;
                        pts.Add(PitchGeometry.PenaltySpot + new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r));
                    }
                    break;
                }
                case SetPieceType.Corner:
                {
                    Vector3 c = CornerSpot(side);
                    float inward = side == CornerSide.PositiveX ? -1f : 1f;
                    float r = PitchGeometry.CornerArcRadius;
                    pts.Add(c);
                    for (int i = 0; i <= segments; i++)
                    {
                        float a = i * 0.5f * MathF.PI / segments;
                        pts.Add(c + new Vector3(MathF.Cos(a) * r * inward, 0f, MathF.Sin(a) * r));
                    }
                    pts.Add(c);
                    break;
                }
                default:
                    pts.AddRange(Rectangle(PitchGeometry.PitchWidth / 2f, 0f, PitchGeometry.ModelledLength));
                    break;
            }
            return pts;
        }

        /// <summary>Closed outline of the penalty area (where free kicks are indirect).</summary>
        public static List<Vector3> PenaltyAreaOutline() =>
            Rectangle(PitchGeometry.PenaltyAreaWidth / 2f, 0f, PitchGeometry.PenaltyAreaDepth);

        static List<Vector3> Rectangle(float halfWidth, float z0, float z1) => new List<Vector3>
        {
            new Vector3(-halfWidth, 0f, z0), new Vector3(halfWidth, 0f, z0),
            new Vector3(halfWidth, 0f, z1), new Vector3(-halfWidth, 0f, z1),
            new Vector3(-halfWidth, 0f, z0),
        };

        /// <summary>Default kick position for a set-piece type (corner: inside the arc, 0.3 m from the flag).</summary>
        public static Vector3 DefaultKickPosition(SetPieceType type, CornerSide side)
        {
            switch (type)
            {
                case SetPieceType.Penalty: return PitchGeometry.PenaltySpot;
                case SetPieceType.Corner:
                {
                    Vector3 c = CornerSpot(side);
                    float inward = side == CornerSide.PositiveX ? -1f : 1f;
                    return c + new Vector3(0.25f * inward, 0f, 0.25f);
                }
                default: return new Vector3(-4f, 0f, 22f);
            }
        }

        // ---------------------------------------------------------------------------------------------------
        // Wall

        /// <summary>
        /// Positions (ground level) of the wall players for a free kick at <paramref name="ball"/>:
        /// <paramref name="distance"/> from the ball on the line from the ball to the goal centre, side by side,
        /// <paramref name="spacing"/> apart (centre to centre), perpendicular to that line. If the ball is closer to
        /// the goal than the distance, the wall stands just in front of the goal line (Law 13). Index 0 is on the −lateral side.
        /// </summary>
        public static List<Vector3> WallPositions(Vector3 ball, int players, float spacing = 0.5f,
                                                  float distance = PitchGeometry.WallDistance,
                                                  Vector3 goalCentre = default)
        {
            var result = new List<Vector3>();
            if (players <= 0) return result;
            Vector3 g = new Vector3(ball.X, 0f, ball.Z);
            Vector3 toGoal = new Vector3(goalCentre.X, 0f, goalCentre.Z) - g;
            float len = toGoal.Length();
            Vector3 dir = len > VectorUtil.Epsilon ? toGoal / len : -Vector3.UnitZ;
            // Too close to the goal: stand on the line (keep the wall in front of it, between the ball and the goal).
            float d = MathF.Min(distance, MathF.Max(0f, len - 0.3f));
            Vector3 centre = g + dir * d;
            Vector3 lateral = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, dir));
            for (int i = 0; i < players; i++)
            {
                float offset = (i - (players - 1) * 0.5f) * spacing;
                result.Add(centre + lateral * offset);
            }
            return result;
        }
    }
}
