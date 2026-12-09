using System;
using System.Numerics;

namespace Fifini.Core.Player
{
    /// <summary>
    /// Analytic two-bone IK (hip → knee → ankle) in world space. Keeps both bone lengths, puts the end on the target
    /// when it is reachable (otherwise as close as possible along the same line), and bends the middle joint toward a
    /// hint point (the knee keeps pointing forward). Returns positions only; the caller turns each bone with a
    /// from-to rotation, which works for any engine's bone axes.
    /// </summary>
    public static class TwoBoneIkSolver
    {
        /// <summary>
        /// Solves for new middle (<paramref name="newMid"/>) and end (<paramref name="newEnd"/>) positions.
        /// <paramref name="root"/>, <paramref name="mid"/>, <paramref name="end"/> are the current joint positions.
        /// Returns true if the target was reached (within 1 mm).
        /// </summary>
        public static bool Solve(Vector3 root, Vector3 mid, Vector3 end, Vector3 target, Vector3 hint,
                                 out Vector3 newMid, out Vector3 newEnd)
        {
            float l1 = Vector3.Distance(root, mid);
            float l2 = Vector3.Distance(mid, end);
            Vector3 toTarget = target - root;
            float dist = toTarget.Length();
            if (l1 < 1e-6f || l2 < 1e-6f)
            {
                newMid = mid;
                newEnd = end;
                return false;
            }

            Vector3 dir = dist > 1e-6f ? toTarget / dist : Vector3.Normalize(end - root + new Vector3(0f, -1e-6f, 0f));
            float minReach = MathF.Abs(l1 - l2) + 1e-4f;
            float maxReach = l1 + l2 - 1e-4f;
            float d = System.Math.Clamp(dist, minReach, maxReach);

            // Bend direction: the hint (or the current middle joint) with the component along dir removed.
            Vector3 pole = PerpendicularPart(hint - root, dir);
            if (pole.LengthSquared() < 1e-8f) pole = PerpendicularPart(mid - root, dir);
            if (pole.LengthSquared() < 1e-8f) pole = PerpendicularPart(Vector3.UnitZ, dir);
            if (pole.LengthSquared() < 1e-8f) pole = PerpendicularPart(Vector3.UnitX, dir);
            pole = Vector3.Normalize(pole);

            // Law of cosines: distance of the middle joint along dir, and its offset toward the pole.
            float x = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
            float h = MathF.Sqrt(MathF.Max(0f, l1 * l1 - x * x));
            newMid = root + dir * x + pole * h;
            newEnd = root + dir * d;
            return Vector3.Distance(newEnd, target) < 1e-3f;
        }

        static Vector3 PerpendicularPart(Vector3 v, Vector3 unitAxis) => v - unitAxis * Vector3.Dot(v, unitAxis);
    }
}
