using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Focus
{
    /// <summary>A camera placement: where the camera sits and the point it aims at (world space, metres).</summary>
    public struct FocusShot
    {
        public Vector3 Camera;
        public Vector3 LookAt;

        public FocusShot(Vector3 camera, Vector3 lookAt)
        {
            Camera = camera;
            LookAt = lookAt;
        }

        /// <summary>Camera position relative to the look point (the CinemachineFollow offset).</summary>
        public Vector3 Offset => Camera - LookAt;
    }

    /// <summary>
    /// Framing math for the focus cameras, engine-independent so it can be tested. Axes: Y up, origin = centre of
    /// the goal line, +Z into the pitch, +X toward the corner flag.
    /// </summary>
    public static class FocusFraming
    {
        /// <summary>Flag: slow orbit around the flag cloth at <paramref name="radius"/> m, slightly above it.</summary>
        public static FocusShot FlagOrbit(Vector3 flagCentre, float angleRadians, float radius = 2.6f, float height = 0.5f)
        {
            var cam = flagCentre + new Vector3(MathF.Cos(angleRadians) * radius, height, MathF.Sin(angleRadians) * radius);
            if (cam.Y < 0.3f) cam.Y = 0.3f;
            return new FocusShot(cam, flagCentre);
        }

        /// <summary>
        /// Net: behind the goal (outside the net, at −Z), looking into the pitch at the back of the net where the ball
        /// bulges it. The aim slides sideways with the ball's X so an off-centre shot stays in frame.
        /// </summary>
        public static FocusShot NetBulge(Vector3 ball, float behindDistance = 2.4f, float cameraHeight = 1.5f)
        {
            float halfWidth = PitchGeometry.GoalWidth * 0.5f - 0.4f;
            float x = Clamp(ball.X, -halfWidth, halfWidth);
            float backZ = -0.5f * (PitchGeometry.GoalDepthTop + PitchGeometry.GoalDepthBottom);   // mid-depth of the net
            var look = new Vector3(x, PitchGeometry.GoalHeight * 0.45f, backZ * 0.6f);
            var cam = new Vector3(x * 0.6f, cameraHeight, -PitchGeometry.GoalDepthBottom - behindDistance);
            return new FocusShot(cam, look);
        }

        /// <summary>
        /// Blends the chase direction (horizontal, unit length) toward the ball's horizontal velocity. Below
        /// <paramref name="minSpeed"/> the previous direction is kept, so a ball at rest doesn't spin the camera.
        /// </summary>
        public static Vector3 ChaseDirection(Vector3 previous, Vector3 velocity, float blend, float minSpeed = 1f)
        {
            var prev = Horizontal(previous);
            if (prev.LengthSquared() < 1e-6f) prev = new Vector3(0f, 0f, -1f);   // default: toward the goal
            prev = Vector3.Normalize(prev);
            var h = Horizontal(velocity);
            if (h.Length() < minSpeed) return prev;
            var target = Vector3.Normalize(h);
            var mixed = Vector3.Lerp(prev, target, Clamp(blend, 0f, 1f));
            // Opposite directions cancel out: snap to the target instead of dividing by ~0.
            return mixed.LengthSquared() < 1e-4f ? target : Vector3.Normalize(mixed);
        }

        /// <summary>
        /// Ball: chase camera behind the ball (against <paramref name="chaseDirection"/>), aiming ahead of it by
        /// velocity × <paramref name="lookAheadSeconds"/>, capped at <paramref name="maxLookAhead"/> metres.
        /// </summary>
        public static FocusShot BallChase(Vector3 ball, Vector3 velocity, Vector3 chaseDirection,
            float lookAheadSeconds = 0.25f, float maxLookAhead = 4f, float distance = 4.5f, float height = 1.4f)
        {
            var ahead = velocity * lookAheadSeconds;
            float len = ahead.Length();
            if (len > maxLookAhead) ahead *= maxLookAhead / len;
            var look = ball + ahead;
            var dir = Horizontal(chaseDirection);
            dir = dir.LengthSquared() < 1e-6f ? new Vector3(0f, 0f, -1f) : Vector3.Normalize(dir);
            var cam = ball - dir * distance + new Vector3(0f, height, 0f);
            if (cam.Y < 0.4f) cam.Y = 0.4f;
            return new FocusShot(cam, look);
        }

        /// <summary>
        /// Player: mid shot (waist up) of a character standing at <paramref name="feet"/> facing
        /// <paramref name="forward"/>, from the front, turned <paramref name="sideAngleDegrees"/> to one side.
        /// </summary>
        public static FocusShot PlayerMid(Vector3 feet, Vector3 forward, float distance = 4f,
            float sideAngleDegrees = 35f, float cameraHeight = 1.45f, float aimHeight = 1.15f)
        {
            var f = Horizontal(forward);
            f = f.LengthSquared() < 1e-6f ? new Vector3(0f, 0f, -1f) : Vector3.Normalize(f);
            float a = sideAngleDegrees * MathF.PI / 180f;
            // Rotate forward around +Y by a.
            var dir = new Vector3(f.X * MathF.Cos(a) + f.Z * MathF.Sin(a), 0f, -f.X * MathF.Sin(a) + f.Z * MathF.Cos(a));
            var cam = feet + dir * distance + new Vector3(0f, cameraHeight, 0f);
            var look = feet + new Vector3(0f, aimHeight, 0f);
            return new FocusShot(cam, look);
        }

        /// <summary>
        /// Grass: very low camera (blade height) a couple of metres from <paramref name="landing"/>, looking across
        /// the turf at it. <paramref name="sideDirection"/> chooses the side the camera stands on.
        /// </summary>
        public static FocusShot GrassLow(Vector3 landing, Vector3 sideDirection, float distance = 2.2f,
            float cameraHeight = 0.18f)
        {
            var ground = new Vector3(landing.X, 0f, landing.Z);
            var s = Horizontal(sideDirection);
            s = s.LengthSquared() < 1e-6f ? Vector3.Normalize(new Vector3(1f, 0f, 1f)) : Vector3.Normalize(s);
            var cam = ground + s * distance + new Vector3(0f, cameraHeight, 0f);
            var look = ground + new Vector3(0f, 0.04f, 0f);
            return new FocusShot(cam, look);
        }

        /// <summary>
        /// Landing point of a predicted path (e.g. <c>BallSimulator.Predict</c>): the first point at or below
        /// <paramref name="groundY"/> + <paramref name="radius"/> after the path has been above it; the last point
        /// if it never comes down; <paramref name="fallback"/> for an empty path.
        /// </summary>
        public static Vector3 LandingPoint(IReadOnlyList<Vector3> path, float groundY, float radius, Vector3 fallback)
        {
            if (path == null || path.Count == 0) return fallback;
            float contact = groundY + radius + 0.02f;
            bool airborne = false;
            for (int i = 0; i < path.Count; i++)
            {
                if (path[i].Y > contact) airborne = true;
                else if (airborne) return path[i];
            }
            return path[path.Count - 1];
        }

        /// <summary>Orbit angle (radians) after <paramref name="seconds"/> at <paramref name="degreesPerSecond"/>, wrapped to [0, 2π).</summary>
        public static float OrbitAngle(float seconds, float degreesPerSecond, float startDegrees = 0f)
        {
            float deg = (startDegrees + seconds * degreesPerSecond) % 360f;
            if (deg < 0f) deg += 360f;
            return deg * MathF.PI / 180f;
        }

        static Vector3 Horizontal(Vector3 v) => new Vector3(v.X, 0f, v.Z);

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
